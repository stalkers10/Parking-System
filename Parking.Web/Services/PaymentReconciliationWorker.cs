using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Interfaces;

namespace Parking.Web.Services;

public sealed class PaymentReconciliationWorker(
    IDbContextFactory<ApplicationDbContext> factory,
    IServiceScopeFactory scopes,
    ILogger<PaymentReconciliationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await CheckPendingAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning("Pending payment check failed ({ErrorType}).", ex.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task CheckPendingAsync(CancellationToken cancellationToken)
    {
        using (var scope = scopes.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IPaymentService>().FlagInterruptedAsync(cancellationToken);
            await scope.ServiceProvider.GetRequiredService<IRefundService>().FlagInterruptedAsync(cancellationToken);
        }

        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var pending = await context.Payments.AsNoTracking()
            .Where(x => x.Status == PaymentStatus.Pending && x.CamPayReference != null)
            .Select(x => new { x.Id, x.UserId }).ToListAsync(cancellationToken);

        foreach (var payment in pending)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IPaymentService>();
                await service.RefreshAsync(payment.UserId, payment.Id, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                logger.LogWarning("Payment {PaymentId} could not be checked ({ErrorType}).", payment.Id, ex.GetType().Name);
            }
        }

        var refunds = await context.Refunds.AsNoTracking()
            .Where(x => x.Status == RefundStatus.Processing && x.CamPayReference != null)
            .Select(x => x.Id).ToListAsync(cancellationToken);
        foreach (var refundId in refunds)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IRefundService>();
                await service.RefreshAsync(refundId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                logger.LogWarning("Refund {RefundId} could not be checked ({ErrorType}).", refundId, ex.GetType().Name);
            }
        }
    }
}
