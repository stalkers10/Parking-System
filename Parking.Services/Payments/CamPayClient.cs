using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Parking.Services.Payments;

public sealed class CamPayOptions
{
    public bool Live { get; set; }
    public string AppUsername { get; set; } = "";
    public string AppPassword { get; set; } = "";
}

public sealed record CamPayTransaction(
    [property: JsonPropertyName("reference")] string Reference,
    [property: JsonPropertyName("external_reference")] string? ExternalReference,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("amount"), JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] decimal? Amount,
    [property: JsonPropertyName("currency")] string? Currency);

public interface ICamPayClient
{
    Task<string> CollectAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken);
    Task<string> WithdrawAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken);
    Task<CamPayTransaction> GetTransactionAsync(string reference, CancellationToken cancellationToken);
}

public sealed class CamPayClient(HttpClient http, CamPayOptions options) : ICamPayClient
{
    private sealed record TokenResponse(string Token);
    private sealed record CollectResponse(string Reference);

    private async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.AppUsername) || string.IsNullOrWhiteSpace(options.AppPassword))
            throw new InvalidOperationException("CamPay app credentials are not configured.");

        using var response = await http.PostAsJsonAsync("api/token/",
            new { username = options.AppUsername, password = options.AppPassword }, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken);
        return !string.IsNullOrWhiteSpace(result?.Token) ? result.Token
            : throw new HttpRequestException("CamPay returned no token.");
    }

    public async Task<string> CollectAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken)
    {
        var token = await GetTokenAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/collect/")
        {
            Content = JsonContent.Create(new
            {
                amount = amountXaf.ToString(System.Globalization.CultureInfo.InvariantCulture),
                currency = "XAF",
                from = phone,
                description = "Parking reservation",
                external_reference = externalReference
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Token", token);
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<CollectResponse>(cancellationToken);
        return !string.IsNullOrWhiteSpace(result?.Reference) ? result.Reference
            : throw new HttpRequestException("CamPay returned no transaction reference.");
    }

    public async Task<string> WithdrawAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken)
    {
        var token = await GetTokenAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/withdraw/")
        {
            Content = JsonContent.Create(new
            {
                amount = amountXaf.ToString(System.Globalization.CultureInfo.InvariantCulture),
                currency = "XAF",
                to = phone,
                description = "Parking refund",
                external_reference = externalReference
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Token", token);
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<CollectResponse>(cancellationToken);
        return !string.IsNullOrWhiteSpace(result?.Reference) ? result.Reference
            : throw new HttpRequestException("CamPay returned no withdrawal reference.");
    }

    public async Task<CamPayTransaction> GetTransactionAsync(string reference, CancellationToken cancellationToken)
    {
        var token = await GetTokenAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/transaction/{Uri.EscapeDataString(reference)}/");
        request.Headers.Authorization = new AuthenticationHeaderValue("Token", token);
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<CamPayTransaction>(cancellationToken)
            ?? throw new HttpRequestException("CamPay returned an empty transaction.");
    }
}
