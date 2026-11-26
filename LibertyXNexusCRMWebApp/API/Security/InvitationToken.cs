using System.Security.Cryptography;
using System.Text;

namespace API.Security;

internal static class InvitationToken
{
    private const string HashPrefix = "sha256:";

    public static string Hash(string token) =>
        HashPrefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static bool Matches(string stored, string token, string hash)
    {
        if (stored.StartsWith(HashPrefix, StringComparison.Ordinal))
            return string.Equals(stored, hash, StringComparison.Ordinal);

        // Existing unexpired email links retain their original token until redeemed.
        return string.Equals(stored, token, StringComparison.Ordinal);
    }
}
