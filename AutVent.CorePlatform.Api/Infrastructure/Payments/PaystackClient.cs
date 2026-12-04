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

/// <summary>
/// What Paystack says about a transaction, in the smallest unit (kobo). AmountMinor is what was charged;
/// when the customer bears Paystack's fee it is higher than RequestedAmountMinor, the price we asked for.
/// </summary>
public sealed record PaystackTransaction(string Status, long AmountMinor, long? RequestedAmountMinor, string Currency, string? GatewayResponse, long? Id);

public interface IPaystackClient
{
    bool IsConfigured { get; }

    /// <summary>GET /transaction/verify/{reference}. Null when Paystack has no such transaction.</summary>
    Task<PaystackTransaction?> VerifyTransactionAsync(string reference, CancellationToken cancellationToken = default);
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
            Id: data.TryGetProperty("id", out var i) && i.TryGetInt64(out var id) ? id : null);
    }
}
