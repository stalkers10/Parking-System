using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Parking.Services.Payments;

public sealed class CamPayOptions
{
    public bool Live { get; set; }
    public string AppUsername { get; set; } = "";
    public string AppPassword { get; set; } = "";

    // Longer than any CamPay call can last: a token request and a money request of 30 seconds each.
    public static readonly TimeSpan InterruptedAfter = TimeSpan.FromMinutes(5);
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
    private sealed record SubmitResponse(string Reference);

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

    public Task<string> CollectAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken) =>
        SubmitAsync("api/collect/", "from", "Parking reservation", amountXaf, phone, externalReference, cancellationToken);

    public Task<string> WithdrawAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken) =>
        SubmitAsync("api/withdraw/", "to", "Parking refund", amountXaf, phone, externalReference, cancellationToken);

    private async Task<string> SubmitAsync(string path, string phoneField, string description,
        int amountXaf, string phone, string externalReference, CancellationToken cancellationToken)
    {
        var token = await GetTokenAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new Dictionary<string, string>
            {
                ["amount"] = amountXaf.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["currency"] = "XAF",
                [phoneField] = phone,
                ["description"] = description,
                ["external_reference"] = externalReference
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Token", token);
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<SubmitResponse>(cancellationToken);
        return !string.IsNullOrWhiteSpace(result?.Reference) ? result.Reference
            : throw new HttpRequestException("CamPay returned no transaction reference.");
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
