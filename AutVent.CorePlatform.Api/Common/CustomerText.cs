using System.Text.RegularExpressions;

namespace AutVent.CorePlatform.Api.Common;

/// <summary>
/// Customers never see the name of AutVent's payment provider. Older saved notes may still name it,
/// so text from the database is cleaned before a workspace sees it. Bank names (e.g. "Paystack-Titan") are kept:
/// people need the real bank name to send a transfer.
/// </summary>
public static partial class CustomerText
{
    public static string? WithoutProvider(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf("paystack", StringComparison.OrdinalIgnoreCase) < 0) return text;
        var cleaned = OldTransferNote().Replace(text, "Bank transfer to your account number");
        cleaned = ProviderPhrase().Replace(cleaned, "");
        cleaned = ProviderWord().Replace(cleaned, "online");
        return MultiSpace().Replace(cleaned, " ").Trim();
    }

    [GeneratedRegex(@"Inbound transfer via Paystack virtual account", RegexOptions.IgnoreCase)]
    private static partial Regex OldTransferNote();

    [GeneratedRegex(@"\s*\b(via|through|by|from|on|with) (the )?Paystack( reference| virtual account| checkout)?\b(?!-)", RegexOptions.IgnoreCase)]
    private static partial Regex ProviderPhrase();

    [GeneratedRegex(@"\bPaystack\b(?!-)", RegexOptions.IgnoreCase)]
    private static partial Regex ProviderWord();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiSpace();
}
