using System.Security.Cryptography;
using System.Text;

namespace AutVent.CorePlatform.Api.Common.Security;

/// <summary>
/// One-way hashes for secrets that must be verified later but never read back.
/// High-entropy tokens use SHA-256. Short OTPs use HMAC-SHA256 with the JWT key
/// so a database dump cannot be rainbow-tabled.
/// </summary>
public static class SecretHasher
{
    public static string Sha256(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToBase64String(bytes);
    }

    public static string Hmac(string value, string pepper)
    {
        if (string.IsNullOrWhiteSpace(pepper))
        {
            throw new InvalidOperationException("Secret pepper is not configured.");
        }

        var hash = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(pepper),
            Encoding.UTF8.GetBytes(value.Trim()));
        return Convert.ToBase64String(hash);
    }

    public static bool Equals(string stored, string candidate)
    {
        var left = Encoding.UTF8.GetBytes(stored);
        var right = Encoding.UTF8.GetBytes(candidate);
        if (left.Length != right.Length)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(left, right);
    }
}
