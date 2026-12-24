using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Extensions;
using Parking.Services.Interfaces;
using Parking.Services.Models;
using Parking.Services.Payments;

namespace Parking.Services.Implementations;

public sealed class RefundPolicy
{
    public int FullRefundMinutes { get; set; } = 120;
    public int LateRefundPercent { get; set; } = 50;

    public int Calculate(int paidXaf, DateTime startUtc, DateTime cancelledUtc)
    {
        if (FullRefundMinutes < 0 || LateRefundPercent is < 0 or > 100)
            throw new InvalidOperationException("Invalid refund policy.");
        if (paidXaf < 0) throw new ArgumentOutOfRangeException(nameof(paidXaf));
        if (cancelledUtc >= startUtc) return 0;
        if (startUtc - cancelledUtc >= TimeSpan.FromMinutes(FullRefundMinutes)) return paidXaf;
        return (int)((long)paidXaf * LateRefundPercent / 100);
    }
}

public sealed class RefundService(IDbContextFactory<ApplicationDbContext> factory, ICamPayClient camPay,
    TimeProvider clock, RefundPolicy policy) : IRefundService
{
    public async Task<RefundItem> RequestAsync(string userId, Guid paymentId, DateTime reservationStartUtc,
        CancellationToken cancellationToken = default)
    {
        if (reservationStartUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Reservation start must be UTC.", nameof(reservationStartUtc));

        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var payment = await context.Payments.SingleOrDefaultAsync(x => x.Id == paymentId && x.UserId == userId, cancellationToken)
            ?? throw new KeyNotFoundException("Payment not found.");
        if (payment.Status != PaymentStatus.Succeeded)
            throw new InvalidOperationException("Only successful payments can be refunded.");

        var existing = await context.Refunds.Include(x => x.Payment)
            .SingleOrDefaultAsync(x => x.PaymentId == paymentId, cancellationToken);
        if (existing is not null) return Map(existing);

        var now = clock.GetUtcNow().UtcDateTime;
        var amount = policy.Calculate(payment.AmountXaf, reservationStartUtc, now);
        var refund = new Refund
        {
            Id = Guid.NewGuid(), PaymentId = payment.Id, Payment = payment, AmountXaf = amount,
            RequestedAtUtc = now, Status = amount == 0 ? RefundStatus.NoRefund : RefundStatus.AwaitingApproval
        };
        context.Refunds.Add(refund);
        await context.SaveChangesAsync(cancellationToken);
        return Map(refund);
    }

    public async Task<PagedResult<RefundItem>> ListForAdminAsync(string adminUserId, int pageNumber, int pageSize,
        bool needsActionOnly = false, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        await AdministratorGuard.EnsureAsync(context, adminUserId, cancellationToken);
        return await (from refund in context.Refunds.AsNoTracking()
                      join user in context.Users on refund.Payment.UserId equals user.Id
                      where !needsActionOnly || refund.Status == RefundStatus.AwaitingApproval || refund.Status == RefundStatus.ReviewRequired
                      orderby refund.Status == RefundStatus.AwaitingApproval || refund.Status == RefundStatus.ReviewRequired ? 0 : 1,
                          refund.RequestedAtUtc descending, refund.Id
                      select new RefundItem(refund.Id, refund.Payment.ReservationReference,
                          refund.Payment.AmountXaf, refund.AmountXaf, refund.Status, refund.RequestedAtUtc,
                          user.FullName == "" ? user.Email : user.FullName + " (" + user.Email + ")", refund.Payment.PayerPhone))
            .ToPagedResultAsync(pageNumber, pageSize, cancellationToken);
    }

    public async Task ApproveAsync(string adminUserId, Guid refundId, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        await AdministratorGuard.EnsureAsync(context, adminUserId, cancellationToken);
        var refund = await context.Refunds.Include(x => x.Payment).SingleOrDefaultAsync(x => x.Id == refundId, cancellationToken)
            ?? throw new KeyNotFoundException("Refund not found.");
        if (refund.Status != RefundStatus.AwaitingApproval)
            throw new InvalidOperationException("This refund has already been reviewed.");
        var phone = refund.Payment.PayerPhone;
        if (string.IsNullOrWhiteSpace(phone))
            throw new InvalidOperationException("The original payer number is unavailable. Review this payment manually.");

        refund.Status = RefundStatus.Processing;
        refund.ReviewedByUserId = adminUserId;
        refund.ReviewedAtUtc = clock.GetUtcNow().UtcDateTime;
        await context.SaveChangesAsync(cancellationToken);

        try
        {
            refund.CamPayReference = await camPay.WithdrawAsync(refund.AmountXaf, phone, refund.Id.ToString(), cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // A lost response can leave the payout outcome unknown. Never send it again automatically.
            refund.Status = RefundStatus.ReviewRequired;
            await context.SaveChangesAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task RejectAsync(string adminUserId, Guid refundId, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        await AdministratorGuard.EnsureAsync(context, adminUserId, cancellationToken);
        var refund = await context.Refunds.Include(x => x.Payment).SingleOrDefaultAsync(x => x.Id == refundId, cancellationToken)
            ?? throw new KeyNotFoundException("Refund not found.");
        if (refund.Status != RefundStatus.AwaitingApproval)
            throw new InvalidOperationException("This refund has already been reviewed.");
        refund.Status = RefundStatus.Rejected;
        refund.ReviewedByUserId = adminUserId;
        refund.ReviewedAtUtc = clock.GetUtcNow().UtcDateTime;
        Notify(context, refund, "was not approved");
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task RefreshAsync(Guid refundId, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var refund = await context.Refunds.Include(x => x.Payment).SingleOrDefaultAsync(x => x.Id == refundId, cancellationToken)
            ?? throw new KeyNotFoundException("Refund not found.");
        if (refund.Status != RefundStatus.Processing || refund.CamPayReference is null) return;

        var transaction = await camPay.GetTransactionAsync(refund.CamPayReference, cancellationToken);
        if (transaction.Reference != refund.CamPayReference || transaction.ExternalReference != refund.Id.ToString()
            || transaction.Amount != refund.AmountXaf || !string.Equals(transaction.Currency, "XAF", StringComparison.OrdinalIgnoreCase))
        {
            refund.Status = RefundStatus.ReviewRequired;
            await context.SaveChangesAsync(cancellationToken);
            throw new InvalidOperationException("CamPay withdrawal details do not match.");
        }

        if (string.Equals(transaction.Status, "SUCCESSFUL", StringComparison.OrdinalIgnoreCase))
            MarkPaid(context, refund);
        else if (string.Equals(transaction.Status, "FAILED", StringComparison.OrdinalIgnoreCase))
            refund.Status = RefundStatus.ReviewRequired;
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task FlagInterruptedAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var limit = clock.GetUtcNow().UtcDateTime - CamPayOptions.InterruptedAfter;
        await context.Refunds
            .Where(x => x.Status == RefundStatus.Processing && x.CamPayReference == null && x.ReviewedAtUtc < limit)
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, RefundStatus.ReviewRequired), cancellationToken);
    }

    public async Task ResolveAsync(string adminUserId, Guid refundId, bool paid, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        await AdministratorGuard.EnsureAsync(context, adminUserId, cancellationToken);
        var refund = await context.Refunds.Include(x => x.Payment).SingleOrDefaultAsync(x => x.Id == refundId, cancellationToken)
            ?? throw new KeyNotFoundException("Refund not found.");
        if (refund.Status != RefundStatus.ReviewRequired)
            throw new InvalidOperationException("This refund does not need a manual review.");

        refund.ReviewedByUserId = adminUserId;
        refund.ReviewedAtUtc = clock.GetUtcNow().UtcDateTime;
        if (paid)
            MarkPaid(context, refund);
        else
        {
            // The money was not sent, so the request can be approved or rejected again.
            refund.Status = RefundStatus.AwaitingApproval;
            refund.CamPayReference = null;
        }
        await context.SaveChangesAsync(cancellationToken);
    }

    private void MarkPaid(ApplicationDbContext context, Refund refund)
    {
        refund.Status = RefundStatus.Paid;
        Notify(context, refund, "was paid");
    }

    private void Notify(ApplicationDbContext context, Refund refund, string outcome) =>
        context.Notifications.Add(new Notification
        {
            UserId = refund.Payment.UserId,
            Message = $"Your refund of {refund.AmountXaf} XAF for reservation {refund.Payment.ReservationReference} {outcome}.",
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        });

    private static RefundItem Map(Refund x) => new(x.Id, x.Payment.ReservationReference,
        x.Payment.AmountXaf, x.AmountXaf, x.Status, x.RequestedAtUtc);
}
