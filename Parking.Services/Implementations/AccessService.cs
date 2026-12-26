using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Exceptions;
using Parking.Services.Extensions;
using Parking.Services.Interfaces;
using Parking.Services.Models;
using Parking.Services.Rules;

namespace Parking.Services.Implementations;

public sealed class AccessService(IDbContextFactory<ApplicationDbContext> factory, IPaymentService payments,
    INotificationService notifications, TimeProvider clock, ILogger<AccessService> logger) : IAccessService
{
    // Midnight in Cameroon, where today ends.
    private DateTime EndOfTodayUtc => clock.GetUtcNow().UtcDateTime.ToCameroonDateTime().Date.AddDays(1).FromCameroonToUtc();

    public async Task<EntryItem> ValidateEntryAsync(string codeOrPlate, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var reservation = await FindAsync(context, codeOrPlate, cancellationToken);
        var space = reservation.ParkingSpace;
        var now = clock.GetUtcNow().UtcDateTime;

        // BR-11
        var refusal = reservation.Status switch
        {
            ReservationStatus.Confirmed when now < reservation.StartUtc =>
                $"Too early. The reservation starts on {reservation.StartUtc.ToCameroonTime()}.",
            ReservationStatus.Confirmed when now >= reservation.EndUtc =>
                $"Too late. The reservation ended on {reservation.EndUtc.ToCameroonTime()}.",
            ReservationStatus.Confirmed when space.Status == ParkingSpaceStatus.Occupied =>
                $"Space {space.SpaceNumber} is still occupied by another vehicle.",
            ReservationStatus.Confirmed => null,
            ReservationStatus.PendingPayment => "The reservation is not paid yet.",
            ReservationStatus.InProgress => "This vehicle is already inside.",
            ReservationStatus.Completed => "This reservation has already been used.",
            ReservationStatus.Cancelled => "The reservation was cancelled.",
            _ => "The reservation has expired."
        };
        if (refusal is not null) throw new BusinessRuleException(refusal);

        reservation.Status = ReservationStatus.InProgress;
        space.Status = ParkingSpaceStatus.Occupied;
        context.AccessLogs.Add(new AccessLog { ReservationId = reservation.Id, EntryAtUtc = now });
        await SaveAsync(context, cancellationToken);
        return new EntryItem(reservation.Code, reservation.Vehicle.Plate, space.ParkingLevel.ParkingLot.Name,
            space.ParkingLevel.Name, space.SpaceNumber, now, reservation.EndUtc);
    }

    public async Task<ExitItem> ValidateExitAsync(string codeOrPlate, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var reservation = await FindAsync(context, codeOrPlate, cancellationToken);
        if (reservation.Status != ReservationStatus.InProgress)
            throw new BusinessRuleException(reservation.Status == ReservationStatus.Completed
                ? "This vehicle has already left." : "This vehicle has not entered with a reservation.");

        var log = await context.AccessLogs.SingleAsync(x => x.ReservationId == reservation.Id, cancellationToken);
        var firstCheck = log.ExitAtUtc is null;
        if (firstCheck)
        {
            log.ExitAtUtc = clock.GetUtcNow().UtcDateTime;
            log.ExtraFeeXaf = await OverstayFeeAsync(context, reservation, log.ExitAtUtc.Value, cancellationToken);
        }

        var payment = log.ExtraFeeXaf == 0 ? null : await RefreshFeeAsync(context, reservation, cancellationToken);
        var completed = log.ExtraFeeXaf == 0 || payment == PaymentStatus.Succeeded;
        var space = reservation.ParkingSpace;
        if (completed)
        {
            reservation.Status = ReservationStatus.Completed;
            if (space.Status == ParkingSpaceStatus.Occupied) space.Status = ParkingSpaceStatus.Available;
        }
        await SaveAsync(context, cancellationToken);

        if (firstCheck) await NotifyAsync(reservation, overstay: log.ExtraFeeXaf > 0, cancellationToken);
        return new ExitItem(reservation.Code, reservation.Vehicle.Plate, space.ParkingLevel.ParkingLot.Name,
            space.SpaceNumber, reservation.EndUtc, log.ExitAtUtc!.Value, log.ExtraFeeXaf, payment, completed);
    }

    public async Task<ExitItem> PayExitFeeAsync(string code, string phone, CancellationToken cancellationToken = default)
    {
        await using (var context = await factory.CreateDbContextAsync(cancellationToken))
        {
            var due = await context.AccessLogs.AsNoTracking()
                .Where(x => x.Reservation.Code == code && x.Reservation.Status == ReservationStatus.InProgress && x.ExtraFeeXaf > 0)
                .Select(x => new { x.Reservation.UserId, x.ExtraFeeXaf }).SingleOrDefaultAsync(cancellationToken)
                ?? throw new BusinessRuleException("There is no overstay fee to pay for this reservation.");
            // The driver owns the payment, so the driver gets the receipt.
            await payments.StartAsync(due.UserId, FeeReference(code), due.ExtraFeeXaf, phone, cancellationToken);
        }
        return await ValidateExitAsync(code, cancellationToken);
    }

    public async Task<PagedResult<AccessItem>> ListArrivalsAsync(string? search, int pageNumber, int pageSize,
        CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var (now, endOfToday) = (clock.GetUtcNow().UtcDateTime, EndOfTodayUtc);
        return await ToItems(context, Search(context.Reservations, search)
                .Where(x => x.Status == ReservationStatus.Confirmed && x.StartUtc < endOfToday && x.EndUtc > now)
                .OrderBy(x => x.StartUtc).ThenBy(x => x.Id))
            .ToPagedResultAsync(pageNumber, pageSize, cancellationToken);
    }

    public async Task<PagedResult<AccessItem>> ListInsideAsync(string? search, int pageNumber, int pageSize,
        CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        return await ToItems(context, Search(context.Reservations, search)
                .Where(x => x.Status == ReservationStatus.InProgress).OrderBy(x => x.EndUtc).ThenBy(x => x.Id))
            .ToPagedResultAsync(pageNumber, pageSize, cancellationToken);
    }

    public async Task<int> CountReservationsTodayAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var endOfToday = EndOfTodayUtc;
        var startOfToday = endOfToday.AddDays(-1);
        return await context.Reservations.CountAsync(x => x.StartUtc >= startOfToday && x.StartUtc < endOfToday
            && (x.Status == ReservationStatus.Confirmed || x.Status == ReservationStatus.InProgress
                || x.Status == ReservationStatus.Completed), cancellationToken);
    }

    // A code can have only one payment, and the booking already used it.
    private static string FeeReference(string code) => $"{code}-OVERSTAY";

    // BR-08
    private async Task<int> OverstayFeeAsync(ApplicationDbContext context, Reservation reservation, DateTime exitUtc,
        CancellationToken cancellationToken)
    {
        if (exitUtc <= reservation.EndUtc) return 0;
        var parkingLotId = reservation.ParkingSpace.ParkingLevel.ParkingLotId;
        var rule = (await context.PricingRulesAsync([parkingLotId], reservation.EndUtc, cancellationToken))
            .RuleFor(parkingLotId, reservation.ParkingSpace.Type);
        if (rule is not null) return checked((int)Pricing.CalculateOverstayFee(rule, reservation.EndUtc, exitUtc));
        // A manager who removed the price must not leave the vehicle locked in.
        logger.LogWarning("No price for the overstay of reservation {Code}, so no fee is charged", reservation.Code);
        return 0;
    }

    private async Task<PaymentStatus?> RefreshFeeAsync(ApplicationDbContext context, Reservation reservation,
        CancellationToken cancellationToken)
    {
        var reference = FeeReference(reservation.Code);
        var payment = context.Payments.AsNoTracking().Where(x => x.ReservationReference == reference);
        if (await payment.Select(x => (Guid?)x.Id).SingleOrDefaultAsync(cancellationToken) is not Guid id) return null;
        try
        {
            await payments.RefreshAsync(reservation.UserId, id, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The agent still sees the last known status, and the next check tries again.
            logger.LogWarning("Overstay payment of reservation {Code} could not be checked ({ErrorType}).",
                reservation.Code, ex.GetType().Name);
        }
        return await payment.Select(x => x.Status).SingleAsync(cancellationToken);
    }

    private async Task NotifyAsync(Reservation reservation, bool overstay, CancellationToken cancellationToken)
    {
        try
        {
            if (overstay) await notifications.NotifyOverstayAsync(reservation.UserId, reservation.Code, cancellationToken);
            // Without this, a driver who left early is still told that the end is near.
            else await notifications.CancelReservationReminderAsync(reservation.UserId, reservation.Code, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The exit is already saved: a notification problem must not look like a refused exit.
            logger.LogError(ex, "Exit notification for reservation {Code} failed", reservation.Code);
        }
    }

    private static IQueryable<Reservation> Search(IQueryable<Reservation> reservations, string? search)
    {
        var text = search?.Trim();
        if (string.IsNullOrEmpty(text)) return reservations;
        var key = ToKey(text);
        return reservations.Where(x => x.ParkingSpace.ParkingLevel.ParkingLot.Name.Contains(text)
            || (key != "" && (x.Code.Contains(key) || x.Vehicle.Plate.Contains(key))));
    }

    private static IQueryable<AccessItem> ToItems(ApplicationDbContext context, IQueryable<Reservation> reservations) =>
        reservations.AsNoTracking().Select(x => new AccessItem(x.Code, x.Vehicle.Plate,
            x.ParkingSpace.ParkingLevel.ParkingLot.Name, x.ParkingSpace.SpaceNumber, x.StartUtc, x.EndUtc,
            context.AccessLogs.Where(a => a.ReservationId == x.Id).Select(a => (DateTime?)a.EntryAtUtc).FirstOrDefault()));

    // Codes and plates are both stored in capitals without separators.
    private static string ToKey(string? text) =>
        string.Concat((text ?? "").Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();

    private static async Task<Reservation> FindAsync(ApplicationDbContext context, string codeOrPlate,
        CancellationToken cancellationToken)
    {
        var key = ToKey(codeOrPlate);
        if (key.Length == 0) throw new BusinessRuleException("Enter a reservation code or a licence plate.");
        return await context.Reservations.Include(x => x.Vehicle)
            .Include(x => x.ParkingSpace).ThenInclude(x => x.ParkingLevel).ThenInclude(x => x.ParkingLot)
            .Where(x => x.Code == key || x.Vehicle.Plate == key)
            .OrderBy(x => x.Code == key ? 0 : 1)
            // A vehicle has at most one active reservation (BR-04). Without one, the latest explains the refusal best.
            .ThenBy(x => x.Status == ReservationStatus.Confirmed || x.Status == ReservationStatus.InProgress ? 0 : 1)
            .ThenByDescending(x => x.StartUtc)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new BusinessRuleException("No reservation was found for this code or plate.");
    }

    private static async Task SaveAsync(ApplicationDbContext context, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // Another agent handled it, or the driver cancelled it, since it was read.
            throw new BusinessRuleException("The reservation has just changed. Check it again.", ex);
        }
    }
}
