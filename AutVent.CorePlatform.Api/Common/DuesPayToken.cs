using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AutVent.CorePlatform.Api.Common;

/// <summary>
/// The "due" part of a member's pay link in a dues reminder: names the member (on the people list),
/// signed so nobody can see or pay someone else's dues by changing the number. The page shows
/// everything they owe; whatever they pay clears their oldest dues first, whatever email they type.
/// </summary>
public static class DuesPayToken
{
    private const int SignatureLength = 22;

    public static string Create(long personId, string key) =>
        $"{personId.ToString(CultureInfo.InvariantCulture)}.{Sign(personId, key)}";

    /// <summary>The person id, or null when the token is missing, malformed or not ours.</summary>
    public static long? Read(string? token, string key)
    {
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(key)) return null;
        var parts = token.Trim().Split('.', 2);
        if (parts.Length != 2 || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            return null;

        var expected = Encoding.ASCII.GetBytes(Sign(id, key));
        var given = Encoding.ASCII.GetBytes(parts[1]);
        return given.Length == expected.Length && CryptographicOperations.FixedTimeEquals(given, expected) ? id : null;
    }

    private static string Sign(long personId, string key)
    {
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(key),
            Encoding.UTF8.GetBytes($"dues-member:{personId.ToString(CultureInfo.InvariantCulture)}"));
        return Convert.ToBase64String(hash).TrimEnd('=').Replace('+', '-').Replace('/', '_')[..SignatureLength];
    }
}
