using System.Globalization;

namespace Parking.Services.Payments;

// Used in Development when no CamPay keys are configured. No money moves and no network is needed.
public sealed class SimulatedCamPayClient : ICamPayClient
{
    // Paying with this number fails, so the refused-payment path can be shown.
    public const string RefusedPhone = "237699999999";

    public Task<string> CollectAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken) =>
        Submit(amountXaf, phone, externalReference);

    public Task<string> WithdrawAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken) =>
        Submit(amountXaf, phone, externalReference);

    // The reference carries the whole transaction, so nothing is lost when the app restarts.
    private static Task<string> Submit(int amountXaf, string phone, string externalReference) =>
        Task.FromResult(string.Create(CultureInfo.InvariantCulture,
            $"SIM|{externalReference}|{amountXaf}|{(phone == RefusedPhone ? "FAILED" : "SUCCESSFUL")}"));

    public Task<CamPayTransaction> GetTransactionAsync(string reference, CancellationToken cancellationToken)
    {
        var parts = reference.Split('|');
        if (parts.Length != 4 || parts[0] != "SIM")
            throw new InvalidOperationException("This transaction was not made by the payment simulator.");
        return Task.FromResult(new CamPayTransaction(reference, parts[1], parts[3],
            decimal.Parse(parts[2], CultureInfo.InvariantCulture), "XAF"));
    }
}
