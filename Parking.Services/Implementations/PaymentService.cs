using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Extensions;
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
        var existing = await FindAsync(context);
        if (existing is not null)
        {
            if (existing.Status != PaymentStatus.Failed) return Map(existing);
            // No money moved, so a new attempt with its own ID replaces the failed one.
            context.Payments.Remove(existing);
        }

        var payment = new Payment
        {
            Id = Guid.NewGuid(), UserId = userId, ReservationReference = reservationReference,
            AmountXaf = amountXaf, PayerPhone = phone, Status = PaymentStatus.Pending, CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        };
        context.Payments.Add(payment);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // A second click can start the same payment at the same moment. Return that attempt, never charge twice.
            await using var fresh = await factory.CreateDbContextAsync(cancellationToken);
            var other = await FindAsync(fresh);
            if (other is null || other.Id == existing?.Id) throw;
            return Map(other);
        }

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

        async Task<Payment?> FindAsync(ApplicationDbContext db)
        {
            var found = await db.Payments.Include(x => x.Receipt)
                .FirstOrDefaultAsync(x => x.ReservationReference == reservationReference, cancellationToken);
            if (found is not null && (found.UserId != userId || found.AmountXaf != amountXaf))
                throw new InvalidOperationException("Payment details do not match the existing reservation.");
            return found;
        }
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
        {
            payment.Status = PaymentStatus.ReviewRequired;
            await context.SaveChangesAsync(cancellationToken);
            throw new InvalidOperationException("CamPay transaction details do not match this payment.");
        }

        if (string.Equals(transaction.Status, "SUCCESSFUL", StringComparison.OrdinalIgnoreCase))
            Complete(context, payment, paid: true);
        else if (string.Equals(transaction.Status, "FAILED", StringComparison.OrdinalIgnoreCase))
            Complete(context, payment, paid: false);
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

    public async Task FlagInterruptedAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var limit = clock.GetUtcNow().UtcDateTime - CamPayOptions.InterruptedAfter;
        await context.Payments
            .Where(x => x.Status == PaymentStatus.Pending && x.CamPayReference == null && x.CreatedAtUtc < limit)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.Status, PaymentStatus.ReviewRequired), cancellationToken);
    }

    public async Task<PagedResult<PaymentReviewItem>> ListForReviewAsync(string adminUserId, int pageNumber, int pageSize,
        CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        await AdministratorGuard.EnsureAsync(context, adminUserId, cancellationToken);
        return await (from payment in context.Payments.AsNoTracking()
                      join user in context.Users on payment.UserId equals user.Id
                      where payment.Status == PaymentStatus.ReviewRequired
                      orderby payment.CreatedAtUtc, payment.Id
                      select new PaymentReviewItem(payment.Id, payment.ReservationReference,
                          user.FullName == "" ? user.Email : user.FullName + " (" + user.Email + ")",
                          payment.AmountXaf, payment.PayerPhone, payment.CreatedAtUtc))
            .ToPagedResultAsync(pageNumber, pageSize, cancellationToken);
    }

    public async Task ResolveAsync(string adminUserId, Guid paymentId, bool paid, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        await AdministratorGuard.EnsureAsync(context, adminUserId, cancellationToken);
        var payment = await context.Payments.SingleOrDefaultAsync(x => x.Id == paymentId, cancellationToken)
            ?? throw new KeyNotFoundException("Payment not found.");
        if (payment.Status != PaymentStatus.ReviewRequired)
            throw new InvalidOperationException("This payment has already been reviewed.");
        Complete(context, payment, paid);
        await context.SaveChangesAsync(cancellationToken);
    }

    private void Complete(ApplicationDbContext context, Payment payment, bool paid)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        payment.CompletedAtUtc = now;
        payment.Status = paid ? PaymentStatus.Succeeded : PaymentStatus.Failed;
        if (!paid) return;
        context.Receipts.Add(new Receipt { Id = Guid.NewGuid(), PaymentId = payment.Id, IssuedAtUtc = now });
        context.Notifications.Add(new Notification
        {
            UserId = payment.UserId,
            Message = $"Payment received for reservation {payment.ReservationReference}. Your receipt is available.",
            CreatedAtUtc = now
        });
    }

    public async Task<PagedResult<PaymentItem>> ListAsync(string userId, int pageNumber, int pageSize,
        CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        return await context.Payments.AsNoTracking().Include(x => x.Receipt).Where(x => x.UserId == userId)
            .OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id)
            .Select(x => new PaymentItem(x.Id, x.ReservationReference, x.AmountXaf, x.Status, x.CreatedAtUtc,
                x.Receipt == null ? null : x.Receipt.Id, x.Receipt == null ? null : x.Receipt.IssuedAtUtc,
                context.Refunds.Where(r => r.PaymentId == x.Id).Select(r => (RefundStatus?)r.Status).FirstOrDefault(),
                context.Refunds.Where(r => r.PaymentId == x.Id).Select(r => (int?)r.AmountXaf).FirstOrDefault()))
            .ToPagedResultAsync(pageNumber, pageSize, cancellationToken);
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
