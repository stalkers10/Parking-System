using System.Security.Cryptography;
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

public sealed class ReservationService(IDbContextFactory<ApplicationDbContext> factory, IPaymentService payments,
    IRefundService refunds, INotificationService notifications, TimeProvider clock,
    ILogger<ReservationService> logger) : IReservationService
{
    // No 0/O, 1/I/L: an agent types this code at the gate.
    private const string CodeCharacters = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<ReservationItem> CreateAsync(string userId, CreateReservationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ReservationRules.EnsureValidSlot(request.StartUtc, request.EndUtc, Now);

        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(context, request.VehicleId, request.ParkingLotId, cancellationToken);

        // Everything below sees what earlier bookings saved, and no other booking can change it until we commit.
        var now = Now;
        var vehicle = await context.Vehicles.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == request.VehicleId && x.UserId == userId, cancellationToken)
            ?? throw new BusinessRuleException("Choose one of your vehicles.");
        if (!await context.IsOpenAsync(request.ParkingLotId, request.StartUtc, request.EndUtc, cancellationToken))
            throw new BusinessRuleException("The car park is not open for the whole stay.");
        if (await HasActiveReservationAsync(context, vehicle.Id, now, cancellationToken))
            throw new BusinessRuleException($"{vehicle.Plate} already has an active reservation.");

        var spaceId = await ChooseSpaceAsync(context, request, vehicle.Type, now, cancellationToken);
        var spaceType = await context.ParkingSpaces.Where(x => x.Id == spaceId).Select(x => x.Type).SingleAsync(cancellationToken);
        var price = (await context.PricingRulesAsync([request.ParkingLotId], request.StartUtc, cancellationToken))
            .PriceFor(request.ParkingLotId, spaceType, request.StartUtc, request.EndUtc)
            ?? throw new BusinessRuleException("This car park has no price for this space yet. Choose another one.");
        if (price > int.MaxValue) throw new BusinessRuleException("This stay is too long.");

        var reservation = new Reservation
        {
            Code = RandomNumberGenerator.GetString(CodeCharacters, 8), UserId = userId, VehicleId = vehicle.Id,
            ParkingSpaceId = spaceId,
            StartUtc = request.StartUtc, EndUtc = request.EndUtc, PriceXaf = (int)price,
            Status = ReservationStatus.PendingPayment, CreatedAtUtc = now, HoldUntilUtc = now + ReservationRules.PaymentHold
        };
        context.Reservations.Add(reservation);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await GetRequiredAsync(userId, reservation.Code, cancellationToken);
    }

    public async Task<ReservationItem> PayAsync(string userId, string code, string phone,
        CancellationToken cancellationToken = default)
    {
        var reservation = await GetRequiredAsync(userId, code, cancellationToken);
        if (reservation.Status != ReservationStatus.PendingPayment)
            throw new BusinessRuleException("This reservation is not waiting for a payment.");
        if (reservation.HoldUntilUtc <= Now)
            throw new BusinessRuleException("The time to pay is over and the space was released. Please book again.");

        // The payment provider is outside our database, so this cannot be part of the booking transaction.
        await payments.StartAsync(userId, code, reservation.PriceXaf, phone, cancellationToken);
        return await RefreshAsync(userId, code, cancellationToken);
    }

    public async Task<ReservationItem> RefreshAsync(string userId, string code, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var paymentId = await context.Payments.Where(x => x.ReservationReference == code && x.UserId == userId)
            .Select(x => (Guid?)x.Id).SingleOrDefaultAsync(cancellationToken);
        if (paymentId is Guid id)
        {
            var payment = await payments.RefreshAsync(userId, id, cancellationToken);
            if (payment.Status == PaymentStatus.Succeeded) await SettlePaidAsync(code, cancellationToken);
        }
        return await GetRequiredAsync(userId, code, cancellationToken);
    }

    public async Task<ReservationItem?> GetAsync(string userId, string code, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        return await ToItems(context, context.Reservations.Where(x => x.Code == code && x.UserId == userId))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<PagedResult<ReservationItem>> ListAsync(string userId, ReservationListRequest request,
        CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var query = context.Reservations.Where(x => x.UserId == userId);
        if (request.Status is ReservationStatus status) query = query.Where(x => x.Status == status);
        var text = request.Text?.Trim();
        if (!string.IsNullOrEmpty(text))
            query = query.Where(x => x.Code.Contains(text) || x.Vehicle.Plate.Contains(text)
                || x.ParkingSpace.ParkingLevel.ParkingLot.Name.Contains(text));

        var sorted = request.Sort switch
        {
            ReservationSort.EarliestArrival => query.OrderBy(x => x.StartUtc),
            ReservationSort.HighestPrice => query.OrderByDescending(x => x.PriceXaf).ThenByDescending(x => x.StartUtc),
            _ => query.OrderByDescending(x => x.StartUtc)
        };
        return await ToItems(context, sorted.ThenByDescending(x => x.Id))
            .ToPagedResultAsync(request.PageNumber, request.PageSize, cancellationToken);
    }

    public async Task<IReadOnlyList<ReservationItem>> ListAwaitingPaymentAsync(string userId,
        CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var now = Now;
        return await ToItems(context, context.Reservations
                .Where(x => x.UserId == userId && x.Status == ReservationStatus.PendingPayment && x.HoldUntilUtc > now)
                .OrderBy(x => x.HoldUntilUtc).ThenBy(x => x.Id))
            .ToListAsync(cancellationToken);
    }

    private static IQueryable<ReservationItem> ToItems(ApplicationDbContext context, IQueryable<Reservation> reservations) =>
        reservations.AsNoTracking().Select(x => new ReservationItem(x.Code, x.Status,
            x.ParkingSpace.ParkingLevel.ParkingLot.Name, x.ParkingSpace.ParkingLevel.ParkingLot.Address,
            x.ParkingSpace.ParkingLevel.Name, x.ParkingSpace.SpaceNumber, x.Vehicle.Plate, x.StartUtc, x.EndUtc,
            x.PriceXaf, x.HoldUntilUtc, context.Payments.Where(p => p.ReservationReference == x.Code)
                .Select(p => (PaymentStatus?)p.Status).FirstOrDefault()));

    public async Task SettleAllAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var paid = await context.Reservations.AsNoTracking()
            .Where(x => x.HoldUntilUtc != null && context.Payments.Any(
                p => p.ReservationReference == x.Code && p.Status == PaymentStatus.Succeeded))
            .Select(x => x.Code).ToListAsync(cancellationToken);
        foreach (var code in paid)
        {
            try
            {
                await SettlePaidAsync(code, cancellationToken);
            }
            // One reservation that fails must not stop the others. The next run tries it again.
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Paid reservation {Code} could not be settled", code);
            }
        }

        var now = Now;
        await context.Reservations
            .Where(x => x.Status == ReservationStatus.PendingPayment && x.HoldUntilUtc <= now
                && !context.Payments.Any(p => p.ReservationReference == x.Code && p.Status == PaymentStatus.Succeeded))
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, ReservationStatus.Expired), cancellationToken);
    }

    /// <summary>
    /// Makes other bookings of the same vehicle or car park wait until this transaction ends.
    /// Updating a row to its own value keeps it locked, which works on every database.
    /// Always vehicle first, then car park, so that two bookings can never wait for each other.
    /// </summary>
    private static async Task LockAsync(ApplicationDbContext context, int vehicleId, int parkingLotId,
        CancellationToken cancellationToken)
    {
        await context.Vehicles.Where(x => x.Id == vehicleId)
            .ExecuteUpdateAsync(x => x.SetProperty(v => v.Type, v => v.Type), cancellationToken);
        await context.ParkingLots.Where(x => x.Id == parkingLotId)
            .ExecuteUpdateAsync(x => x.SetProperty(l => l.IsActive, l => l.IsActive), cancellationToken);
    }

    // BR-04
    private static Task<bool> HasActiveReservationAsync(ApplicationDbContext context, int vehicleId, DateTime now,
        CancellationToken cancellationToken) =>
        context.Reservations.Where(ReservationRules.IsActive(now)).AnyAsync(x => x.VehicleId == vehicleId, cancellationToken);

    // BR-01 and BR-03
    private static async Task<int> ChooseSpaceAsync(ApplicationDbContext context, CreateReservationRequest request,
        VehicleType vehicleType, DateTime now, CancellationToken cancellationToken)
    {
        var free = context.FreeSpaces(request.StartUtc, request.EndUtc, vehicleType, now)
            .Where(x => x.ParkingLevel.ParkingLotId == request.ParkingLotId);
        if (request.ParkingSpaceId is not int wanted)
            return await free.BestFirst(vehicleType).Select(x => (int?)x.Id).FirstOrDefaultAsync(cancellationToken)
                ?? throw new BusinessRuleException("No space is free for this stay. Try other times or another car park.");

        if (await free.AnyAsync(x => x.Id == wanted, cancellationToken)) return wanted;
        var type = await context.ParkingSpaces
            .Where(x => x.Id == wanted && x.ParkingLevel.ParkingLotId == request.ParkingLotId)
            .Select(x => (ParkingSpaceType?)x.Type).SingleOrDefaultAsync(cancellationToken);
        throw new BusinessRuleException(type is ParkingSpaceType known
            && !ReservationRules.CompatibleSpaceTypes(vehicleType).Contains(known)
            ? "This space is not made for your vehicle type."
            : "This space is no longer free. Choose another one.");
    }

    // Safe to call many times: a reservation without HoldUntilUtc has already been handled.
    private async Task SettlePaidAsync(string code, CancellationToken cancellationToken)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var keys = await context.Reservations.Where(x => x.Code == code)
            .Select(x => new { x.VehicleId, x.ParkingSpace.ParkingLevel.ParkingLotId, x.ParkingSpace.Type })
            .SingleAsync(cancellationToken);

        Reservation reservation;
        await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken))
        {
            await LockAsync(context, keys.VehicleId, keys.ParkingLotId, cancellationToken);
            reservation = await context.Reservations.SingleAsync(x => x.Code == code, cancellationToken);
            if (reservation.HoldUntilUtc is null) return;

            if (reservation.Status != ReservationStatus.Cancelled)
            {
                var spaceId = await FindSpaceForPaidAsync(context, reservation, keys.ParkingLotId, keys.Type, cancellationToken);
                if (spaceId is int id)
                {
                    reservation.ParkingSpaceId = id;
                    reservation.Status = ReservationStatus.Confirmed;
                    reservation.HoldUntilUtc = null;
                    AddNotification(context, reservation, $"Reservation {code} is confirmed, from "
                        + $"{reservation.StartUtc.ToCameroonTime()} to {reservation.EndUtc.ToCameroonTime()}. Show this code at the entrance.");
                }
                else
                {
                    // HoldUntilUtc stays set until the refund is requested, so a crash in between is repaired later.
                    reservation.Status = ReservationStatus.Cancelled;
                    AddNotification(context, reservation, $"The payment for reservation {code} arrived after the space was "
                        + "released. The reservation is cancelled and a full refund has been requested.");
                }
                await context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
        }

        if (reservation.Status == ReservationStatus.Confirmed) await ScheduleReminderAsync(reservation, cancellationToken);
        else await RefundInFullAsync(context, reservation, cancellationToken);
    }

    private async Task<int?> FindSpaceForPaidAsync(ApplicationDbContext context, Reservation reservation, int parkingLotId,
        ParkingSpaceType type, CancellationToken cancellationToken)
    {
        var now = Now;
        // Paid in time: the hold kept the space.
        if (reservation.Status == ReservationStatus.PendingPayment && reservation.HoldUntilUtc > now)
            return reservation.ParkingSpaceId;

        // Paid late: the same rules as a new booking. Another space must have the same type, so the price stays right.
        if (reservation.StartUtc <= now
            || await HasActiveReservationAsync(context, reservation.VehicleId, now, cancellationToken)
            || !await context.IsOpenAsync(parkingLotId, reservation.StartUtc, reservation.EndUtc, cancellationToken))
            return null;
        var vehicleType = await context.Vehicles.Where(x => x.Id == reservation.VehicleId)
            .Select(x => x.Type).SingleAsync(cancellationToken);
        return await context.FreeSpaces(reservation.StartUtc, reservation.EndUtc, vehicleType, now)
            .Where(x => x.ParkingLevel.ParkingLotId == parkingLotId && x.Type == type)
            .OrderBy(x => x.Id == reservation.ParkingSpaceId ? 0 : 1).ThenBy(x => x.SpaceNumber).ThenBy(x => x.Id)
            .Select(x => (int?)x.Id).FirstOrDefaultAsync(cancellationToken);
    }

    private async Task RefundInFullAsync(ApplicationDbContext context, Reservation reservation, CancellationToken cancellationToken)
    {
        var paymentId = await context.Payments.Where(x => x.ReservationReference == reservation.Code)
            .Select(x => x.Id).SingleAsync(cancellationToken);
        // The driver did not cancel, so the late-cancellation reduction (BR-09) must not apply.
        // A start far in the future makes the refund policy return the whole amount.
        await refunds.RequestAsync(reservation.UserId, paymentId,
            DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc), cancellationToken);
        reservation.HoldUntilUtc = null;
        await context.SaveChangesAsync(cancellationToken);
    }

    private async Task ScheduleReminderAsync(Reservation reservation, CancellationToken cancellationToken)
    {
        try
        {
            await notifications.ScheduleReservationEndAsync(reservation.UserId, reservation.Code, reservation.EndUtc,
                cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The reservation is already confirmed: a missing reminder must not look like a failed booking.
            logger.LogError(ex, "End reminder for reservation {Code} could not be scheduled", reservation.Code);
        }
    }

    private void AddNotification(ApplicationDbContext context, Reservation reservation, string message) =>
        context.Notifications.Add(new Notification { UserId = reservation.UserId, Message = message, CreatedAtUtc = Now });

    private async Task<ReservationItem> GetRequiredAsync(string userId, string code, CancellationToken cancellationToken) =>
        await GetAsync(userId, code, cancellationToken) ?? throw new KeyNotFoundException("Reservation not found.");
}
