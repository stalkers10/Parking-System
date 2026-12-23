using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Interfaces;
using Parking.Services.Models;
using Parking.Services.Payments;

namespace Parking.Services.Implementations;

public sealed class PaymentService(IDbContextFactory<ApplicationDbContext> factory, ICamPayClient camPay, TimeProvider clock) : IPaymentService
{
    public async Task<PaymentItem> StartAsync(string userId, string reservationReference, int amountXaf, string phone,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reservationReference);
        if (reservationReference.Length > 100) throw new ArgumentException("Reservation reference is too long.");
        if (amountXaf <= 0) throw new ArgumentOutOfRangeException(nameof(amountXaf));
        if (phone is null || phone.Length != 12 || !phone.StartsWith("237", StringComparison.Ordinal)
            || phone[3] != '6' || !phone.All(char.IsAsciiDigit))
            throw new ArgumentException("Enter a Cameroon mobile number in the format 2376XXXXXXXX.", nameof(phone));

        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var existing = await context.Payments.Include(x => x.Receipt)
            .FirstOrDefaultAsync(x => x.ReservationReference == reservationReference, cancellationToken);
        if (existing is not null)
        {
            if (existing.UserId != userId || existing.AmountXaf != amountXaf)
                throw new InvalidOperationException("Payment details do not match the existing reservation.");
            return Map(existing);
        }

        var payment = new Payment
        {
            Id = Guid.NewGuid(), UserId = userId, ReservationReference = reservationReference,
            AmountXaf = amountXaf, PayerPhone = phone, Status = PaymentStatus.Pending, CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        };
        context.Payments.Add(payment);
        await context.SaveChangesAsync(cancellationToken);

        try
        {
            payment.CamPayReference = await camPay.CollectAsync(amountXaf, phone, payment.Id.ToString(), cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // A request may have reached CamPay even if the response was lost.
            // Keep the attempt for reconciliation instead of charging again.
            payment.Status = PaymentStatus.ReviewRequired;
            await context.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        return Map(payment);
    }

    public async Task<PaymentItem> RefreshAsync(string userId, Guid paymentId, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var payment = await context.Payments.Include(x => x.Receipt)
            .SingleOrDefaultAsync(x => x.Id == paymentId && x.UserId == userId, cancellationToken)
            ?? throw new KeyNotFoundException("Payment not found.");
        if (payment.Status != PaymentStatus.Pending || payment.CamPayReference is null) return Map(payment);

        var transaction = await camPay.GetTransactionAsync(payment.CamPayReference, cancellationToken);
        if (transaction.Reference != payment.CamPayReference || transaction.ExternalReference != payment.Id.ToString()
            || transaction.Amount != payment.AmountXaf || !string.Equals(transaction.Currency, "XAF", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("CamPay transaction details do not match this payment.");

        if (string.Equals(transaction.Status, "SUCCESSFUL", StringComparison.OrdinalIgnoreCase))
        {
            payment.Status = PaymentStatus.Succeeded;
            payment.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
            var receipt = new Receipt { Id = Guid.NewGuid(), PaymentId = payment.Id, IssuedAtUtc = payment.CompletedAtUtc.Value };
            context.Receipts.Add(receipt);
            context.Notifications.Add(new Notification
            {
                UserId = payment.UserId,
                Message = $"Payment received for reservation {payment.ReservationReference}. Your receipt is available.",
                CreatedAtUtc = payment.CompletedAtUtc.Value
            });
        }
        else if (string.Equals(transaction.Status, "FAILED", StringComparison.OrdinalIgnoreCase))
        {
            payment.Status = PaymentStatus.Failed;
            payment.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
        }
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return await GetAsync(userId, paymentId, cancellationToken) ?? throw new KeyNotFoundException("Payment not found.");
        }
        return Map(payment);
    }

    public async Task<IReadOnlyList<PaymentItem>> ListAsync(string userId, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        return await context.Payments.AsNoTracking().Include(x => x.Receipt).Where(x => x.UserId == userId)
            .OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id)
            .Select(x => new PaymentItem(x.Id, x.ReservationReference, x.AmountXaf, x.Status, x.CreatedAtUtc,
                x.Receipt == null ? null : x.Receipt.Id, x.Receipt == null ? null : x.Receipt.IssuedAtUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<PaymentItem?> GetAsync(string userId, Guid paymentId, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var payment = await context.Payments.AsNoTracking().Include(x => x.Receipt)
            .SingleOrDefaultAsync(x => x.Id == paymentId && x.UserId == userId, cancellationToken);
        return payment is null ? null : Map(payment);
    }

    private static PaymentItem Map(Payment x) => new(x.Id, x.ReservationReference, x.AmountXaf,
        x.Status, x.CreatedAtUtc, x.Receipt?.Id, x.Receipt?.IssuedAtUtc);
}
