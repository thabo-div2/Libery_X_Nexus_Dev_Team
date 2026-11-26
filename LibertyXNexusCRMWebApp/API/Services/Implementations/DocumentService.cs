using System.IO;
using API.DTOs.Documents;
using API.Repositories.Interfaces;
using API.Services.Interfaces;
using Shared.Models;
using Shared.Models.Enums;

namespace API.Services.Implementations
{
    /// <summary>
    /// Service for managing documents, including uploading, retrieving, and deleting documents associated with clients and policies.
    /// </summary>
    public class DocumentService : IDocumentService
    {
        private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
        {
           "application/pdf","image/png","image/jpeg","application/msword", "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
        };

        private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
           ".pdf", ".png", ".jpg", ".jpeg", ".doc", ".docx"
        };

        private static bool HasValidSignature(Stream stream, string extension)
        {
            Span<byte> h = stackalloc byte[8];
            var read = stream.Read(h);
            stream.Position = 0;

            return extension.ToLowerInvariant() switch
            {
                ".pdf" => read >= 4 && h[0] == 0x25 && h[1] == 0x50 && h[2] == 0x44 && h[3] == 0x46,
                ".png" => read >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47,
                ".jpg" or ".jpeg" => read >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF,
                ".docx" => read >= 4 && h[0] == 0x50 && h[1] == 0x4B,                                   // zip container
                ".doc" => read >= 4 && h[0] == 0xD0 && h[1] == 0xCF && h[2] == 0x11 && h[3] == 0xE0,
                _ => false
            };
        }

        private const long MaxFileSizeBytes = 25 * 1024 * 1024; // 25 MB

        private readonly IDocumentRepository _documentRepository;
        private readonly IClientRepository _clientRepository;
        private readonly IPolicyRepository _policyRepository;
        private readonly IBlobStorageService _blobStorageService;

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Initializes a new instance of the <see cref="DocumentService"/> class.
        /// </summary>
        /// <param name="documentRepository"></param>
        /// <param name="clientRepository"></param>
        /// <param name="policyRepository"></param>
        /// <param name="blobStorageService"></param>
        public DocumentService(IDocumentRepository documentRepository,IClientRepository clientRepository,IPolicyRepository policyRepository,IBlobStorageService blobStorageService)
        {
            _documentRepository = documentRepository;
            _clientRepository = clientRepository;
            _policyRepository = policyRepository;
            _blobStorageService = blobStorageService;
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Retrieves a document by its ID and maps it to a DocumentDto.
        /// </summary>
        /// <param name="documentId"></param>
        /// <returns></returns>
        public async Task<DocumentDto?> GetByIdAsync(int documentId) 
        {
            var document = await _documentRepository.GetByIdAsync(documentId);

            return document is null ? null : MapToDto(document);

            
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Retrieves all the documents.
        /// </summary>
        /// <param name="advisorId"></param>
        /// <returns></returns>
        public async Task<IEnumerable<DocumentDto>> GetAllDocumentsAsync(int advisorId)
        {
            var documents = await _documentRepository.GetByAdvisorIdAsync(advisorId);
            return documents.Select(MapToDto);

        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Retrieves all documents associated with a specific client and maps them to DocumentDto objects.
        /// </summary>
        /// <param name="clientId"></param>
        /// <returns></returns>
        public async Task<IEnumerable<DocumentDto>> GetForClientAsync(int clientId)
        {
            var documents = await _documentRepository.GetByClientIdAsync(clientId);
            return documents.Select(MapToDto);
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Retrieves all documents that are visible to a specific client and maps them to DocumentDto objects.
        /// </summary>
        /// <param name="clientId"></param>
        /// <returns></returns>
        public async Task<IEnumerable<DocumentDto>> GetVisibleToClientAsync(int clientId)
        {
            var documents = await _documentRepository.GetVisibleToClientAsync(clientId);
            return documents.Select(MapToDto);
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Retrieves all documents associated with a specific policy and maps them to DocumentDto objects.
        /// </summary>
        /// <param name="policyId"></param>
        /// <returns></returns>
        public async Task<IEnumerable<DocumentDto>> GetForPolicyAsync(int policyId)
        {
            var documents = await _documentRepository.GetByPolicyIdAsync(policyId);
            return documents.Select(MapToDto);
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Retrieves all documents of a specific type and maps them to DocumentDto objects.
        /// </summary>
        /// <param name="documentType"></param>
        /// <returns></returns>
        public async Task<IEnumerable<DocumentDto>> GetByTypeAsync(DocumentType documentType, int advisorId)
        {
            var documents = await _documentRepository.GetByTypeAsync(documentType, advisorId);
            return documents.Select(MapToDto);
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Uploads a document, validates the request, and stores it in blob storage. Returns a DocumentDto representing the uploaded document.
        /// </summary>
        /// <param name="request"></param>
        /// <returns></returns>
        /// <exception cref="ArgumentException"></exception>
        /// <exception cref="KeyNotFoundException"></exception>
        /// <exception cref="InvalidOperationException"></exception>
        public async Task<DocumentDto> UploadAsync(UploadDocumentRequest request)
        {
            if (request.File == null || request.File.Length == 0)
            {
                throw new ArgumentException("A non-empty file is required");
            }

            if (request.File.Length > MaxFileSizeBytes)
            {
                throw new ArgumentException($"File exceeds the maximum allowed size of {MaxFileSizeBytes / (1024 * 1024)} MB.");
            }

            if (!AllowedContentTypes.Contains(request.File.ContentType))
            {
                throw new ArgumentException($"File type '{request.File.ContentType}' is not permitted.");
            }

            var safeFileName = Path.GetFileName(request.File.FileName);
            var extension = Path.GetExtension(safeFileName);

            if (string.IsNullOrWhiteSpace(safeFileName) || !AllowedExtensions.Contains(extension))
            {
                throw new ArgumentException("File type is not permitted.");
            }

            var contentType = extension.ToLowerInvariant() switch
            {
                ".pdf" => "application/pdf",
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".doc" => "application/msword",
                ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                _ => throw new ArgumentException("File type is not permitted.")
            };

            await using (var check = request.File.OpenReadStream())
            {
                if (!check.CanSeek)
                {
                    throw new ArgumentException("The file could not be read.");
                }

                if (!HasValidSignature(check, extension))
                {
                    throw new ArgumentException("The file content does not match its file type.");
                }
            }

            var clientExists = await _clientRepository.ExistsAsync(request.ClientId);
            if (!clientExists)
            {
                throw new KeyNotFoundException($"Client {request.ClientId} was not found.");
            }

            if (!Enum.IsDefined(request.DocumentType))
                throw new ArgumentException("Choose a valid document type.");

            if (request.PolicyId is int policyId)
            {
                if (policyId <= 0) throw new ArgumentException("Choose a policy or General documents.");
                if (!await _policyRepository.ExistsAsync(policyId))
                    throw new KeyNotFoundException($"Policy {policyId} was not found.");
                if (!await _policyRepository.BelongsToClientAsync(policyId, request.ClientId))
                    throw new InvalidOperationException($"Policy {policyId} does not belong to client {request.ClientId}.");
            }

            await using var stream = request.File.OpenReadStream();
            var blobReference = await _blobStorageService.UploadAsync(stream, safeFileName, contentType);

            var document = new Document
            {
                ClientId = request.ClientId,
                PolicyId = request.PolicyId,
                FileName = safeFileName,
                BlobReference = blobReference,
                ContentType = contentType,
                FileSizeBytes = request.File.Length,
                DocumentType = request.DocumentType,
                VisibleToClient = request.VisibleToClient,
                UploadedBy = request.UploadedBy ?? string.Empty,
                UpdateAt = DateTime.UtcNow
            };

            var created = await _documentRepository.AddAsync(document);
            return MapToDto(created);
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Retrieves a download URI for a specific document, allowing access to the document stored in blob storage.
        /// </summary>
        /// <param name="documentId"></param>
        /// <returns></returns>
        /// <exception cref="KeyNotFoundException"></exception>
        public async Task<Uri> GetDownloadUriAsync(int documentId)
        {
            var document = await _documentRepository.GetByIdAsync(documentId) ?? throw new KeyNotFoundException($"Document {documentId} was not found");
            return await _blobStorageService.GetReadSasUriAsync(document.BlobReference, TimeSpan.FromMinutes(2));
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Sets the visibility of a specific document for clients and updates the document's metadata accordingly.
        /// </summary>
        /// <param name="documentId"></param>
        /// <param name="visibleToClient"></param>
        /// <returns></returns>
        /// <exception cref="KeyNotFoundException"></exception>
        public async Task<DocumentDto> SetVisibilityAsync(int documentId, bool visibleToClient)
        {
            var document = await _documentRepository.GetByIdAsync(documentId) ?? throw new KeyNotFoundException($"Document {documentId} was not found.");

            document.VisibleToClient = visibleToClient;
            document.UpdateAt = DateTime.UtcNow;

            await _documentRepository.UpdateAsync(document);
            return MapToDto(document);
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Sets whether a document is waiting for a signature, has been signed off, or doesn't need one.
        /// </summary>
        /// <param name="documentId"></param>
        /// <param name="status"></param>
        /// <returns></returns>
        /// <exception cref="KeyNotFoundException"></exception>
        public async Task<DocumentDto> SetSignatureStatusAsync(int documentId, SignatureStatus status)
        {
            var document = await _documentRepository.GetByIdAsync(documentId) ?? throw new KeyNotFoundException($"Document {documentId} was not found.");

            document.SignatureStatus = status;
            document.UpdateAt = DateTime.UtcNow;

            await _documentRepository.UpdateAsync(document);
            return MapToDto(document);
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Deletes a specific document, removing it from both the repository and blob storage. Returns true if the deletion was successful, or false if the document was not found.
        /// </summary>
        /// <param name="documentId"></param>
        /// <returns></returns>
        public async Task<bool> DeleteAsync(int documentId)
        {
            var document = await _documentRepository.GetByIdAsync(documentId);
            if (document is null) return false;

            // Retain the reference if storage is unavailable so deletion can be retried.
            await _blobStorageService.DeleteAsync(document.BlobReference);
            await _documentRepository.DeleteAsync(documentId);
            return true;
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Maps a Document entity to a DocumentDto, transforming the data for external use.
        /// </summary>
        /// <param name="document"></param>
        /// <returns></returns>
        private static DocumentDto MapToDto(Document document) => new()
        {
            DocumentId = document.DocumentId,
            ClientId = document.ClientId,
            // Client and Policy are only loaded by some queries, so these stay null everywhere else.
            ClientName = document.Client is null ? null : $"{document.Client.FirstName} {document.Client.LastName}".Trim(),
            PolicyId = document.PolicyId,
            PolicyName = document.PolicyId is null ? "General documents" : document.Policy?.PolicyName,
            FileName = document.FileName,
            ContentType = document.ContentType,
            FileSizeBytes = document.FileSizeBytes,
            DocumentType = document.DocumentType.ToString(),
            ReviewStatus = document.ReviewStatus.ToString(),
            ReviewNote = document.ReviewNote,
            VisibleToClient = document.VisibleToClient,
            SignatureStatus = document.SignatureStatus.ToString(),
            UploadedBy = document.UploadedBy,
            UpdateAt = document.UpdateAt
        };
    }
}

//-----------------------------------------------------------------------------0o0o0o End of File 0o0o0o0o0o-------------------------------------------------------------------------------------------------//
