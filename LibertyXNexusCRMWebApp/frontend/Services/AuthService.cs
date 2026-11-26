using System.Data;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;

namespace frontend.Services
{
    // Data transfer objects (DTOs) for API requests and responses
    /// <summary>
    /// Login data.
    /// </summary>
    public record LoginRequest(string Email, string Password, bool RememberMe = false);

    /// <summary>
    /// Register data.
    /// </summary>
    public record RegisterRequest(string InvitationToken, string FirstName, string LastName, string Email, string? Phone, string Password);

    /// <summary>
    /// What the API sends back after login.
    /// </summary>
    public record ApiAuthResponse(string AccessToken, string TokenType, DateTime ExpiresAtUtc, string Email, string Role);

    /// <summary>
    /// The logged in user's info.
    /// </summary>
    public record CurrentUserResponse(string? UserId, string? Email, string? AdvisorId, string? ClientId, string? FirstName, string? LastName, List<string> Roles);

    /// <summary>
    /// The result of logging in or registering.
    /// </summary>
    public record AuthResult(bool Success, string Message, string? Role, int? Id, string? FirstName, string? LastName, string? Email);

    /// <summary>
    /// Forgot password data.
    /// </summary>
    public record ForgotPasswordApiRequest(string Email);

    /// <summary>
    /// What the API sends back for forgot password.
    /// </summary>
    public record ForgotPasswordApiResponse(string Message);

    /// <summary>
    /// Reset password data.
    /// </summary>
    public record ResetPasswordApiRequest(string Email, string ResetToken, string NewPassword);

    /// <summary>
    /// The result of forgot password.
    /// </summary>
    public record ForgotPasswordResult(string? Message, string? Error);

    /// <summary>
    /// The result of a password reset.
    /// </summary>
    public record ResetPasswordResult(bool Success, string? Error);

    //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
    /// <summary>
    /// Service for handling authentication-related operations.
    /// </summary>
    public class AuthService
    {
        private const string NewClientDraftStorageKey = "nexus-new-client-draft";
        private readonly HttpClient _http;
        private readonly TokenStorageService _tokenStorage;
        private readonly CurrentUserService _currentUser;
        private readonly ProtectedLocalStorage _localStorage;


        /// <summary>
        /// Initializes a new instance of the <see cref="AuthService"/> class.
        /// </summary>
        /// <param name="http"></param>
        /// <param name="tokenStorage"></param>
        /// <param name="currentUser"></param>
        public AuthService(HttpClient http, TokenStorageService tokenStorage, CurrentUserService currentUser, ProtectedLocalStorage localStorage)
        {
            _http = http;
            _tokenStorage = tokenStorage;
            _currentUser = currentUser;
            _localStorage = localStorage;
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Attempts to log in a user with the provided email and password.
        /// </summary>
        /// <param name="email"></param>
        /// <param name="password"></param>
        /// <param name="rememberMe">"Keep me signed in" - keeps the login after the browser closes.</param>
        /// <returns></returns>
        public async Task<AuthResult> LoginAsync(string email, string password, bool rememberMe = false)
        {
            try
            {
                var response = await _http.PostAsJsonAsync("auth/login", new LoginRequest(email, password, rememberMe));

                if (!response.IsSuccessStatusCode)
                {
                    if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                    {
                        return new AuthResult(
                                false,
                                "Invalid email or password.",
                                null,
                                null,
                                null,
                                null,
                                null
                            );
                    }

                    var errorMessage = await ReadErrorMessageAsync(response);

                    return new AuthResult(
                            false,
                            errorMessage,
                            null,
                            null,
                            null,
                            null,
                            null
                        );
                }

                var authResponse = await response.Content.ReadFromJsonAsync<ApiAuthResponse>();

                if (authResponse is null || string.IsNullOrWhiteSpace(authResponse.AccessToken))
                {
                    return new AuthResult(
                            false,
                            "The server did not return a valid response.",
                            null,
                            null,
                            null,
                            null,
                            null
                        );
                }

                await _tokenStorage.SetTokenAsync(authResponse.AccessToken, authResponse.ExpiresAtUtc, rememberMe);

                var meResponse = await _http.GetAsync("auth/me");

                if (!meResponse.IsSuccessStatusCode)
                {
                    var status = (int)meResponse.StatusCode;

                    var errorBody =
                        await meResponse.Content.ReadAsStringAsync();

                    // Remove the token because authentication has
                    // not been successfully established.
                    await _tokenStorage.ClearTokenAsync();

                    return new AuthResult(
                        false,
                        $"Login succeeded, but /api/auth/me returned HTTP {status}. " +
                        $"Response: {errorBody}",
                        null,
                        null,
                        null,
                        null,
                        null);
                }


                // 6. Read current user information.
                var currentUser =
                    await meResponse.Content
                        .ReadFromJsonAsync<CurrentUserResponse>();

                if (currentUser is null)
                {
                    await _tokenStorage.ClearTokenAsync();

                    return new AuthResult(
                            false,
                            "Login succeded, but user information could not be retrieved.",
                            null,
                            null,
                            null,
                            null,
                            null
                        );
                }

                var role = currentUser.Roles.FirstOrDefault() ?? authResponse.Role;

                int? domainId = null;

                if (int.TryParse(currentUser.ClientId, out var clientId))
                {
                    domainId = clientId;
                }
                else if (int.TryParse(currentUser.AdvisorId, out var advisorId))
                {
                    domainId = advisorId;
                }

                return new AuthResult(
                            true,
                            "Login successful.",
                            role,
                            domainId,
                            currentUser.FirstName,
                            currentUser.LastName,
                            currentUser.Email ?? authResponse.Email
                    );
            }
            catch (HttpRequestException)
            {
                return new AuthResult(false, "Can't reach the server. Make sure the Backend project is running.", null, null, null, null, null);
            }
            catch (Exception ex)
            {
                return new AuthResult(false, $"Something went wrong: {ex.Message}", null, null, null, null, null);
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Attempts to register a new user with the provided information and invitation token.
        /// </summary>
        /// <param name="firstName"></param>
        /// <param name="lastName"></param>
        /// <param name="email"></param>
        /// <param name="phone"></param>
        /// <param name="identityNumber"></param>
        /// <param name="password"></param>
        /// <param name="token"></param>
        /// <returns></returns>
        public async Task<AuthResult> RegisterAsync(string firstName, string lastName, string email, string? phone, string? identityNumber, string password, string token)
        {
            try
            {
                var request = new RegisterRequest(
                    InvitationToken: token,
                    FirstName: firstName,
                    LastName: lastName,
                    Email: email,
                    Phone: phone,
                    Password: password
                    );

                var response = await _http.PostAsJsonAsync("auth/register", request);

                if (!response.IsSuccessStatusCode)
                {
                    var errorMessage = await ReadErrorMessageAsync(response);

                    return new AuthResult(
                            false,
                            errorMessage,
                            null,
                            null,
                            null,
                            null,
                            null
                        );
                }

                var authResponse = await response.Content.ReadFromJsonAsync<ApiAuthResponse>();

                if (authResponse is null || string.IsNullOrWhiteSpace(authResponse.AccessToken))
                {
                    return new AuthResult(
                            false,
                            "The server did not return a valid response.",
                            null,
                            null,
                            null,
                            null,
                            null
                        );
                }

                await _tokenStorage.SetTokenAsync(authResponse.AccessToken, authResponse.ExpiresAtUtc);

                var currentUser = await GetCurrentUserAsync();

                int? clientId = null;

                if (currentUser is not null && int.TryParse(currentUser.ClientId, out var parsedClientId))
                {
                    clientId = parsedClientId;
                }

                return new AuthResult(
                            true,
                            "Registration successful.",
                            authResponse.Role,
                            clientId,
                            firstName,
                            lastName,
                            authResponse.Email
                    );
            }
            catch (HttpRequestException)
            {
                return new AuthResult(false, "Can't reach the server. Make sure the Backend project is running.", null, null, null, null, null);
            }
            catch (Exception ex)
            {
                return new AuthResult(false, $"Something went wrong: {ex.Message}", null, null, null, null, null);
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Attempts to retrieve the current user's information from the server.
        /// </summary>
        /// <returns></returns>
        private async Task<CurrentUserResponse?> GetCurrentUserAsync()
        {
            try
            {
                return await _http.GetFromJsonAsync<CurrentUserResponse>("auth/me");
            }
            catch
            {
                return null;
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Attempts to initiate the forgot password process for the user with the provided email.
        /// </summary>
        /// <param name="email"></param>
        /// <returns></returns>
        public async Task<ForgotPasswordResult> ForgotPasswordAsync(string email)
        {
            try
            {
                var response = await _http.PostAsJsonAsync("auth/forgot-password", new ForgotPasswordApiRequest(email));

                if (!response.IsSuccessStatusCode)
                {
                    var errorMessage = await ReadErrorMessageAsync(response);
                    return new ForgotPasswordResult(null, errorMessage);
                }

                var result = await response.Content.ReadFromJsonAsync<ForgotPasswordApiResponse>();

                if (result is null)
                {
                    return new ForgotPasswordResult(null, "The server did not return a valid response.");
                }

                return new ForgotPasswordResult(result.Message, null);
            }
            catch (HttpRequestException)
            {
                return new ForgotPasswordResult(null, "Can't reach the server. Make sure the API project is running.");
            }
            catch (Exception ex)
            {
                return new ForgotPasswordResult(null, $"Something went wrong: {ex.Message}");
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Attempts to reset the password for the user with the provided email, reset token, and new password.
        /// </summary>
        /// <param name="email"></param>
        /// <param name="resetToken"></param>
        /// <param name="newPassword"></param>
        /// <returns></returns>
        public async Task<ResetPasswordResult> ResetPasswordAsync(string email, string resetToken, string newPassword)
        {
            try
            {
                var response = await _http.PostAsJsonAsync("auth/reset-password", new ResetPasswordApiRequest(email, resetToken, newPassword));

                if (!response.IsSuccessStatusCode)
                {
                    var errorMessage = await ReadErrorMessageAsync(response);
                    return new ResetPasswordResult(false, errorMessage);
                }

                return new ResetPasswordResult(true, null);
            }
            catch (HttpRequestException)
            {
                return new ResetPasswordResult(false, "Can't reach the server. Make sure the API project is running.");
            }
            catch (Exception ex)
            {
                return new ResetPasswordResult(false, $"Something went wrong: {ex.Message}");
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Logs out the current user by clearing the stored token and signing out the current user.
        /// </summary>
        /// <returns></returns>
        public async Task LogoutAsync()
        {
            try
            {
                using var response = await _http.PostAsync("auth/logout", null);
                if (response.StatusCode != System.Net.HttpStatusCode.Unauthorized)
                    response.EnsureSuccessStatusCode();
            }
            finally
            {
                await _tokenStorage.ClearTokenAsync();
                await _currentUser.SignOutAsync();

                try
                {
                    await _localStorage.DeleteAsync(NewClientDraftStorageKey);
                }
                catch
                {
                    // Browser storage may be unavailable after disconnect.
                }
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Reads the error message from the HTTP response. If the response contains a JSON error message, it returns that message. Otherwise, it returns a default error message based on the HTTP status code.
        /// </summary>
        /// <param name="response"></param>
        /// <returns></returns>
        private static async Task<string> ReadErrorMessageAsync(HttpResponseMessage response)
        {
            try
            {
                var error = await response.Content.ReadFromJsonAsync<ErrorResponse>();

                if (!string.IsNullOrWhiteSpace(error?.Message))
                {
                    return error.Message;
                }
            }
            catch
            {

            }

            return response.StatusCode switch
            {
                System.Net.HttpStatusCode.Unauthorized => "Invalid email or password.",
                System.Net.HttpStatusCode.Forbidden => "You do not have permission to perform this action.",
                System.Net.HttpStatusCode.BadRequest => "The server rejected the request.",
                _ => $"The server reported an error (status {(int)response.StatusCode}."
            };
        }

        //-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------//
        /// <summary>
        /// Represents the structure of an error response returned by the API. Contains a message describing the error.
        /// </summary>
        /// <param name="Message"></param>
        private record ErrorResponse(string? Message);
    }
}

//-----------------------------------------------------------------------------0o0o0o End of File 0o0o0o0o0o-------------------------------------------------------------------------------------------------//
