using System.Security.Cryptography;
using System.Text;

namespace AutVent.CorePlatform.Api.Common.Security;

/// <summary>
/// Salted PBKDF2-SHA256 password hashing.
///
/// Stored format: <c>pbkdf2-sha256$&lt;iterations&gt;$&lt;base64 salt&gt;$&lt;base64 hash&gt;</c>.
///
/// Hashes written before this format existed are bare base64 SHA-256 strings
/// (unsalted). <see cref="Verify"/> still accepts them so existing users can sign
/// in, and reports <c>needsRehash</c> so callers upgrade them on the spot.
/// </summary>
public static class PasswordHasher
{
    private const string Prefix = "pbkdf2-sha256";
    // OWASP 2023 recommendation for PBKDF2-HMAC-SHA256.
    private const int Iterations = 600_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    public static string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return $"{Prefix}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    /// <summary>Constant-time check of <paramref name="password"/> against a stored hash.</summary>
    public static bool Verify(string? storedHash, string? password) =>
        Verify(storedHash, password, out _);

    /// <summary>
    /// Constant-time check of <paramref name="password"/> against a stored hash.
    /// <paramref name="needsRehash"/> is true when the password matched but the stored
    /// hash is legacy or uses weaker parameters, so the caller should save <see cref="Hash"/>.
    /// </summary>
    public static bool Verify(string? storedHash, string? password, out bool needsRehash)
    {
        needsRehash = false;
        if (string.IsNullOrEmpty(storedHash) || password is null)
        {
            return false;
        }

        var parts = storedHash.Split('$');
        if (parts.Length == 4 && parts[0] == Prefix)
        {
            if (!int.TryParse(parts[1], out var iterations) || iterations <= 0)
            {
                return false;
            }

            byte[] salt;
            byte[] expected;
            try
            {
                salt = Convert.FromBase64String(parts[2]);
                expected = Convert.FromBase64String(parts[3]);
            }
            catch (FormatException)
            {
                return false;
            }

            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            var ok = CryptographicOperations.FixedTimeEquals(actual, expected);
            needsRehash = ok && (iterations < Iterations || expected.Length != HashSize || salt.Length != SaltSize);
            return ok;
        }

        // Legacy: unsalted base64(SHA-256(password)).
        byte[] legacyExpected;
        try
        {
            legacyExpected = Convert.FromBase64String(storedHash);
        }
        catch (FormatException)
        {
            return false;
        }

        var legacyActual = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        var legacyOk = legacyExpected.Length == legacyActual.Length
            && CryptographicOperations.FixedTimeEquals(legacyActual, legacyExpected);
        needsRehash = legacyOk;
        return legacyOk;
    }
}
