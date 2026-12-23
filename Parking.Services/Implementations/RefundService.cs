using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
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

    public async Task<IReadOnlyList<RefundItem>> ListForAdminAsync(string adminUserId, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        await RequireAdminAsync(context, adminUserId, cancellationToken);
        var refunds = await context.Refunds.AsNoTracking().Include(x => x.Payment)
            .OrderBy(x => x.Status == RefundStatus.AwaitingApproval ? 0 : 1)
            .ThenByDescending(x => x.RequestedAtUtc).ToListAsync(cancellationToken);
        return refunds.Select(Map).ToList();
    }

    public async Task ApproveAsync(string adminUserId, Guid refundId, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        await RequireAdminAsync(context, adminUserId, cancellationToken);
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
        await RequireAdminAsync(context, adminUserId, cancellationToken);
        var refund = await context.Refunds.SingleOrDefaultAsync(x => x.Id == refundId, cancellationToken)
            ?? throw new KeyNotFoundException("Refund not found.");
        if (refund.Status != RefundStatus.AwaitingApproval)
            throw new InvalidOperationException("This refund has already been reviewed.");
        refund.Status = RefundStatus.Rejected;
        refund.ReviewedByUserId = adminUserId;
        refund.ReviewedAtUtc = clock.GetUtcNow().UtcDateTime;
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
            throw new InvalidOperationException("CamPay withdrawal details do not match.");

        if (string.Equals(transaction.Status, "SUCCESSFUL", StringComparison.OrdinalIgnoreCase))
        {
            refund.Status = RefundStatus.Paid;
            context.Notifications.Add(new Notification
            {
                UserId = refund.Payment.UserId,
                Message = $"Your refund of {refund.AmountXaf} XAF for reservation {refund.Payment.ReservationReference} was paid.",
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime
            });
        }
        else if (string.Equals(transaction.Status, "FAILED", StringComparison.OrdinalIgnoreCase))
            refund.Status = RefundStatus.ReviewRequired;
        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task RequireAdminAsync(ApplicationDbContext context, string userId, CancellationToken cancellationToken)
    {
        var isAdmin = await (from userRole in context.UserRoles
                             join role in context.Roles on userRole.RoleId equals role.Id
                             where userRole.UserId == userId && role.NormalizedName == "ADMINISTRATOR"
                             select userRole).AnyAsync(cancellationToken);
        if (!isAdmin) throw new UnauthorizedAccessException("Administrator approval is required.");
    }

    private static RefundItem Map(Refund x) => new(x.Id, x.Payment.ReservationReference, x.Payment.UserId,
        x.Payment.AmountXaf, x.AmountXaf, x.Status, x.RequestedAtUtc, x.ReviewedByUserId);
}
