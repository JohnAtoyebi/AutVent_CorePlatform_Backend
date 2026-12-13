using System.Net.Http.Headers;
using System.Text.Json;

namespace AutVent.CorePlatform.Api.Infrastructure.Payments;

public sealed class PaystackOptions
{
    public const string SectionName = "Paystack";

    /// <summary>Secret key (sk_test_… / sk_live_…). Set via user-secrets or the Paystack__SecretKey env var.</summary>
    public string SecretKey { get; init; } = string.Empty;

    public string BaseUrl { get; init; } = "https://api.paystack.co";
}

/// <summary>Paystack said no (status:false). Message is Paystack's own wording, safe to show an admin.</summary>
public sealed class PaystackApiException(string message, int statusCode) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed record PaystackBank(string Name, string Code);

/// <summary>A transfer as Paystack reports it. Status: success, pending, otp, failed, reversed, abandoned…</summary>
public sealed record PaystackTransfer(string Status, string? TransferCode, string? Reference, string? Reason);

/// <summary>
/// What Paystack says about a transaction, in the smallest unit (kobo). AmountMinor is what was charged;
/// when the customer bears Paystack's fee it is higher than RequestedAmountMinor, the price we asked for.
/// FeesMinor is Paystack's cut; for a transfer into a virtual account, ReceiverAccountNumber is that account.
/// </summary>
public sealed record PaystackTransaction(
    string Status, long AmountMinor, long? RequestedAmountMinor, string Currency, string? GatewayResponse, long? Id,
    long? FeesMinor = null, string? Channel = null, DateTime? PaidAtUtc = null,
    string? ReceiverAccountNumber = null, string? SenderName = null, string? SubaccountCode = null);

/// <summary>How a payment is split with a business's Paystack subaccount (AutShop).</summary>
/// <param name="SubaccountCode">ACCT_… of the business; it receives the payment minus the charge.</param>
/// <param name="TransactionChargeMinor">AutVent's flat cut in kobo (overrides the subaccount's percentage).</param>
/// <param name="Bearer">Who pays Paystack's fee: "account" (AutVent) or "subaccount" (the business).</param>
public sealed record PaystackSplit(string SubaccountCode, long TransactionChargeMinor, string Bearer);

public interface IPaystackClient
{
    bool IsConfigured { get; }

    /// <summary>GET /transaction/verify/{reference}. Null when Paystack has no such transaction.</summary>
    Task<PaystackTransaction?> VerifyTransactionAsync(string reference, CancellationToken cancellationToken = default);

    /// <summary>POST /transaction/initialize. Returns the checkout URL to send the payer to. Amount in kobo.</summary>
    Task<string> InitializeTransactionAsync(string email, long amountMinor, string reference, string callbackUrl, IDictionary<string, string>? metadata = null, CancellationToken cancellationToken = default);

    /// <summary>POST /transaction/initialize, split with a subaccount so the money settles to it directly.</summary>
    Task<string> InitializeSplitTransactionAsync(string email, long amountMinor, string reference, string callbackUrl, PaystackSplit split, IDictionary<string, string>? metadata = null, CancellationToken cancellationToken = default);

    /// <summary>POST /subaccount. Returns the subaccount code (ACCT_…).</summary>
    Task<string> CreateSubaccountAsync(string businessName, string bankCode, string accountNumber, decimal percentageCharge, string? contactEmail, CancellationToken cancellationToken = default);

    /// <summary>PUT /subaccount/{code}: new bank details or name for an existing subaccount.</summary>
    Task UpdateSubaccountAsync(string subaccountCode, string businessName, string bankCode, string accountNumber, decimal percentageCharge, string? contactEmail, CancellationToken cancellationToken = default);

    /// <summary>True for an sk_live_ key: transfers would move real money.</summary>
    bool IsLiveMode { get; }

    /// <summary>GET /bank: Nigerian banks that can receive transfers.</summary>
    Task<IReadOnlyList<PaystackBank>> ListBanksAsync(CancellationToken cancellationToken = default);

    /// <summary>GET /bank/resolve: the account name the bank has for this number.</summary>
    Task<string> ResolveAccountNameAsync(string accountNumber, string bankCode, CancellationToken cancellationToken = default);

    /// <summary>POST /transferrecipient (nuban). Returns the recipient code.</summary>
    Task<string> CreateTransferRecipientAsync(string name, string accountNumber, string bankCode, CancellationToken cancellationToken = default);

    /// <summary>POST /transfer from the Paystack balance. Amount in kobo.</summary>
    Task<PaystackTransfer> InitiateTransferAsync(long amountMinor, string recipientCode, string reference, string reason, CancellationToken cancellationToken = default);

    /// <summary>POST /transfer/finalize_transfer with the OTP Paystack sent.</summary>
    Task<PaystackTransfer> FinalizeTransferAsync(string transferCode, string otp, CancellationToken cancellationToken = default);

    /// <summary>POST /transfer/resend_otp: Paystack sends the transfer's OTP to the account owner again.</summary>
    Task ResendTransferOtpAsync(string transferCode, CancellationToken cancellationToken = default);

    /// <summary>GET /transfer/verify/{reference}. Null when Paystack has no such transfer.</summary>
    Task<PaystackTransfer?> VerifyTransferAsync(string reference, CancellationToken cancellationToken = default);
}

public sealed class PaystackClient(IHttpClientFactory httpClientFactory, Microsoft.Extensions.Options.IOptions<PaystackOptions> options) : IPaystackClient
{
    private readonly PaystackOptions _options = options.Value;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.SecretKey);

    public async Task<PaystackTransaction?> VerifyTransactionAsync(string reference, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured) throw new InvalidOperationException("Paystack secret key is not configured.");

        var client = httpClientFactory.CreateClient(nameof(PaystackClient));
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"{_options.BaseUrl.TrimEnd('/')}/transaction/verify/{Uri.EscapeDataString(reference)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.SecretKey.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        var root = doc.RootElement;

        // Paystack answers 400 with status:false for unknown references.
        if (!response.IsSuccessStatusCode || !root.TryGetProperty("status", out var ok) || ok.ValueKind != JsonValueKind.True)
        {
            if ((int)response.StatusCode is 400 or 404) return null;
            throw new HttpRequestException($"Paystack verify failed with status {(int)response.StatusCode}.");
        }

        var data = root.GetProperty("data");
        return new PaystackTransaction(
            Status: data.TryGetProperty("status", out var s) ? s.GetString() ?? string.Empty : string.Empty,
            AmountMinor: data.TryGetProperty("amount", out var a) && a.TryGetInt64(out var amount) ? amount : 0,
            RequestedAmountMinor: data.TryGetProperty("requested_amount", out var ra) && ra.TryGetInt64(out var requested) ? requested : null,
            Currency: data.TryGetProperty("currency", out var c) ? c.GetString() ?? string.Empty : string.Empty,
            GatewayResponse: data.TryGetProperty("gateway_response", out var g) ? g.GetString() : null,
            Id: data.TryGetProperty("id", out var i) && i.TryGetInt64(out var id) ? id : null,
            FeesMinor: data.TryGetProperty("fees", out var f) && f.TryGetInt64(out var fees) ? fees : null,
            Channel: data.TryGetProperty("channel", out var ch) && ch.ValueKind == JsonValueKind.String ? ch.GetString() : null,
            PaidAtUtc: data.TryGetProperty("paid_at", out var pa) && pa.ValueKind == JsonValueKind.String && pa.TryGetDateTime(out var paidAt)
                ? paidAt.ToUniversalTime()
                : null,
            ReceiverAccountNumber: StringIn(data, "authorization", "receiver_bank_account_number"),
            SenderName: StringIn(data, "authorization", "sender_name"),
            SubaccountCode: StringIn(data, "subaccount", "subaccount_code"));
    }

    private static string? StringIn(JsonElement data, string parent, string name) =>
        data.TryGetProperty(parent, out var p) && p.ValueKind == JsonValueKind.Object &&
        p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    public async Task<string> InitializeTransactionAsync(
        string email, long amountMinor, string reference, string callbackUrl,
        IDictionary<string, string>? metadata = null, CancellationToken cancellationToken = default)
    {
        using var doc = await SendAsync(HttpMethod.Post, "/transaction/initialize", new
        {
            email,
            amount = amountMinor,
            currency = "NGN",
            reference,
            callback_url = callbackUrl,
            metadata = metadata ?? new Dictionary<string, string>()
        }, cancellationToken);
        var data = doc.RootElement.GetProperty("data");
        return data.TryGetProperty("authorization_url", out var url) ? url.GetString() ?? string.Empty : string.Empty;
    }

    public async Task<string> InitializeSplitTransactionAsync(
        string email, long amountMinor, string reference, string callbackUrl, PaystackSplit split,
        IDictionary<string, string>? metadata = null, CancellationToken cancellationToken = default)
    {
        using var doc = await SendAsync(HttpMethod.Post, "/transaction/initialize", new
        {
            email,
            amount = amountMinor,
            currency = "NGN",
            reference,
            callback_url = callbackUrl,
            subaccount = split.SubaccountCode,
            transaction_charge = split.TransactionChargeMinor,
            bearer = split.Bearer,
            metadata = metadata ?? new Dictionary<string, string>()
        }, cancellationToken);
        var data = doc.RootElement.GetProperty("data");
        return data.TryGetProperty("authorization_url", out var url) ? url.GetString() ?? string.Empty : string.Empty;
    }

    public async Task<string> CreateSubaccountAsync(
        string businessName, string bankCode, string accountNumber, decimal percentageCharge, string? contactEmail,
        CancellationToken cancellationToken = default)
    {
        using var doc = await SendAsync(HttpMethod.Post, "/subaccount", new
        {
            business_name = businessName,
            settlement_bank = bankCode,
            account_number = accountNumber,
            percentage_charge = percentageCharge,
            primary_contact_email = string.IsNullOrWhiteSpace(contactEmail) ? null : contactEmail,
        }, cancellationToken);
        return doc.RootElement.GetProperty("data").GetProperty("subaccount_code").GetString()
            ?? throw new PaystackApiException("Paystack didn't return a subaccount code.", 502);
    }

    public async Task UpdateSubaccountAsync(
        string subaccountCode, string businessName, string bankCode, string accountNumber, decimal percentageCharge, string? contactEmail,
        CancellationToken cancellationToken = default)
    {
        using var _ = await SendAsync(HttpMethod.Put, $"/subaccount/{Uri.EscapeDataString(subaccountCode)}", new
        {
            business_name = businessName,
            settlement_bank = bankCode,
            account_number = accountNumber,
            percentage_charge = percentageCharge,
            primary_contact_email = string.IsNullOrWhiteSpace(contactEmail) ? null : contactEmail,
        }, cancellationToken);
    }

    public bool IsLiveMode => _options.SecretKey.Trim().StartsWith("sk_live_", StringComparison.Ordinal);

    public async Task<IReadOnlyList<PaystackBank>> ListBanksAsync(CancellationToken cancellationToken = default)
    {
        using var doc = await SendAsync(HttpMethod.Get, "/bank?country=nigeria&perPage=200&use_cursor=false", null, cancellationToken);
        var banks = new List<PaystackBank>();
        foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
            var code = item.TryGetProperty("code", out var c) ? c.GetString() : null;
            var active = !item.TryGetProperty("active", out var a) || a.ValueKind != JsonValueKind.False;
            if (active && !string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(code))
                banks.Add(new PaystackBank(name.Trim(), code.Trim()));
        }
        return banks.OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<string> ResolveAccountNameAsync(string accountNumber, string bankCode, CancellationToken cancellationToken = default)
    {
        using var doc = await SendAsync(
            HttpMethod.Get,
            $"/bank/resolve?account_number={Uri.EscapeDataString(accountNumber)}&bank_code={Uri.EscapeDataString(bankCode)}",
            null,
            cancellationToken);
        return doc.RootElement.GetProperty("data").GetProperty("account_name").GetString() ?? string.Empty;
    }

    public async Task<string> CreateTransferRecipientAsync(string name, string accountNumber, string bankCode, CancellationToken cancellationToken = default)
    {
        using var doc = await SendAsync(HttpMethod.Post, "/transferrecipient", new
        {
            type = "nuban",
            name,
            account_number = accountNumber,
            bank_code = bankCode,
            currency = "NGN",
        }, cancellationToken);
        return doc.RootElement.GetProperty("data").GetProperty("recipient_code").GetString()
            ?? throw new PaystackApiException("Paystack didn't return a recipient code.", 502);
    }

    public async Task<PaystackTransfer> InitiateTransferAsync(long amountMinor, string recipientCode, string reference, string reason, CancellationToken cancellationToken = default)
    {
        using var doc = await SendAsync(HttpMethod.Post, "/transfer", new
        {
            source = "balance",
            amount = amountMinor,
            recipient = recipientCode,
            reference,
            reason,
        }, cancellationToken);
        return ReadTransfer(doc.RootElement.GetProperty("data"));
    }

    public async Task<PaystackTransfer> FinalizeTransferAsync(string transferCode, string otp, CancellationToken cancellationToken = default)
    {
        using var doc = await SendAsync(HttpMethod.Post, "/transfer/finalize_transfer", new
        {
            transfer_code = transferCode,
            otp,
        }, cancellationToken);
        return ReadTransfer(doc.RootElement.GetProperty("data"));
    }

    public async Task ResendTransferOtpAsync(string transferCode, CancellationToken cancellationToken = default)
    {
        using var _ = await SendAsync(HttpMethod.Post, "/transfer/resend_otp", new
        {
            transfer_code = transferCode,
            reason = "transfer",
        }, cancellationToken);
    }

    public async Task<PaystackTransfer?> VerifyTransferAsync(string reference, CancellationToken cancellationToken = default)
    {
        try
        {
            using var doc = await SendAsync(HttpMethod.Get, $"/transfer/verify/{Uri.EscapeDataString(reference)}", null, cancellationToken);
            return ReadTransfer(doc.RootElement.GetProperty("data"));
        }
        catch (PaystackApiException ex) when (ex.StatusCode is 400 or 404)
        {
            return null;
        }
    }

    private static PaystackTransfer ReadTransfer(JsonElement data) => new(
        Status: data.TryGetProperty("status", out var s) ? (s.GetString() ?? string.Empty).ToLowerInvariant() : string.Empty,
        TransferCode: data.TryGetProperty("transfer_code", out var tc) ? tc.GetString() : null,
        Reference: data.TryGetProperty("reference", out var r) ? r.GetString() : null,
        Reason: data.TryGetProperty("failures", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString()
            : data.TryGetProperty("gateway_response", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString()
            : null);

    /// <summary>Sends a request and returns the parsed body; throws PaystackApiException when Paystack says no.</summary>
    private async Task<JsonDocument> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        if (!IsConfigured) throw new InvalidOperationException("Paystack secret key is not configured.");

        var client = httpClientFactory.CreateClient(nameof(PaystackClient));
        using var request = new HttpRequestMessage(method, $"{_options.BaseUrl.TrimEnd('/')}{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.SecretKey.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
        }
        catch (JsonException)
        {
            throw new PaystackApiException($"Paystack answered {(int)response.StatusCode} with an unreadable body.", (int)response.StatusCode);
        }

        var root = doc.RootElement;
        var ok = root.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.True;
        if (!response.IsSuccessStatusCode || !ok)
        {
            var message = root.TryGetProperty("message", out var m) ? m.GetString() : null;
            doc.Dispose();
            throw new PaystackApiException(
                string.IsNullOrWhiteSpace(message) ? $"Paystack answered {(int)response.StatusCode}." : message!,
                (int)response.StatusCode);
        }

        return doc;
    }
}
