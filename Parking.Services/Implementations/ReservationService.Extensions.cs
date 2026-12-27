using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Exceptions;
using Parking.Services.Extensions;
using Parking.Services.Models;
using Parking.Services.Rules;

namespace Parking.Services.Implementations;

// FR-12 and BR-10: a longer stay in the same space.
public sealed partial class ReservationService
{
    public async Task<ReservationItem> ExtendAsync(string userId, string code, DateTime newEndUtc,
        CancellationToken cancellationToken = default)
    {
        if (newEndUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("End must be UTC.", nameof(newEndUtc));
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var keys = await context.Reservations.Where(x => x.Code == code && x.UserId == userId)
            .Select(x => new { x.VehicleId, VehicleType = x.Vehicle.Type, SpaceType = x.ParkingSpace.Type, x.ParkingSpace.ParkingLevel.ParkingLotId })
            .SingleOrDefaultAsync(cancellationToken) ?? throw new KeyNotFoundException("Reservation not found.");

        Reservation reservation;
        ReservationExtension extension;
        await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken))
        {
            await LockAsync(context, keys.VehicleId, keys.ParkingLotId, cancellationToken);
            var now = Now;
            reservation = await context.Reservations.SingleAsync(x => x.Code == code, cancellationToken);
            if (reservation.Status is not (ReservationStatus.Confirmed or ReservationStatus.InProgress) || reservation.EndUtc <= now)
                throw new BusinessRuleException("This reservation can no longer be extended.");
            if (newEndUtc <= reservation.EndUtc)
                throw new BusinessRuleException("The new departure must be after the current one.");
            await ReplaceUnpaidAsync(context, reservation, cancellationToken);
            if (!await CanStayAsync(context, reservation, newEndUtc, keys.ParkingLotId, keys.VehicleType, now, cancellationToken))
                throw new BusinessRuleException("The space is not free, or the car park is closed, for the added time.");

            // The added time costs what the longer stay costs more, so a daily maximum (BR-07) also counts here.
            var rules = await context.PricingRulesAsync([keys.ParkingLotId], reservation.StartUtc, cancellationToken);
            var price = PriceUntil(newEndUtc) - PriceUntil(reservation.EndUtc)
                ?? throw new BusinessRuleException("This car park has no price for this space at the moment.");
            if (price + reservation.PriceXaf > int.MaxValue) throw new BusinessRuleException("This stay is too long.");
            var number = await context.ReservationExtensions.CountAsync(x => x.ReservationId == reservation.Id, cancellationToken) + 1;
            extension = new ReservationExtension
            {
                Reservation = reservation, Code = $"{code}-E{number}", OldEndUtc = reservation.EndUtc, NewEndUtc = newEndUtc,
                PriceXaf = (int)Math.Max(price, 0), CreatedAtUtc = now, HoldUntilUtc = now + ReservationRules.PaymentHold
            };
            context.ReservationExtensions.Add(extension);
            // The hour already paid can cover the added time. Then there is nothing to pay.
            if (extension.PriceXaf == 0) Apply(context, extension);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            long? PriceUntil(DateTime end) => rules.PriceFor(keys.ParkingLotId, keys.SpaceType, reservation.StartUtc, end);
        }

        if (extension.Status == ExtensionStatus.Applied) await MoveReminderAsync(reservation, cancellationToken);
        return await GetRequiredAsync(userId, code, cancellationToken);
    }

    public async Task<ReservationItem> PayExtensionAsync(string userId, string code, string phone,
        CancellationToken cancellationToken = default)
    {
        var extension = await BeginPaymentAsync(userId, code, cancellationToken);
        await payments.StartAsync(userId, extension.Code, extension.PriceXaf, phone, cancellationToken);
        return await RefreshAsync(userId, code, cancellationToken);
    }

    // Uses the same lock as ExtendAsync: a second click either replaces the extension before this, or not at all.
    private async Task<ReservationExtension> BeginPaymentAsync(string userId, string code, CancellationToken cancellationToken)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var keys = await context.Reservations.Where(x => x.Code == code && x.UserId == userId)
            .Select(x => new { x.VehicleId, x.ParkingSpace.ParkingLevel.ParkingLotId })
            .SingleOrDefaultAsync(cancellationToken) ?? throw new KeyNotFoundException("Reservation not found.");

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(context, keys.VehicleId, keys.ParkingLotId, cancellationToken);
        var now = Now;
        var extension = await context.ReservationExtensions
            .Where(x => x.Reservation.Code == code && x.Status == ExtensionStatus.Pending
                && (x.Reservation.Status == ReservationStatus.Confirmed || x.Reservation.Status == ReservationStatus.InProgress))
            .SingleOrDefaultAsync(cancellationToken) ?? throw new BusinessRuleException("There is no extension to pay.");
        if (extension.HoldUntilUtc <= now)
            throw new BusinessRuleException("The time to pay is over. Please choose your new departure again.");
        extension.PaymentStartedAtUtc = now;
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return extension;
    }

    // The driver may change their mind, but never while a payment could still take the money.
    private async Task ReplaceUnpaidAsync(ApplicationDbContext context, Reservation reservation, CancellationToken cancellationToken)
    {
        var pending = await context.ReservationExtensions
            .Where(x => x.ReservationId == reservation.Id && x.Status == ExtensionStatus.Pending)
            .ToListAsync(cancellationToken);
        foreach (var old in pending)
        {
            // A payment that has begun is safe to forget only once it has failed.
            if (old.PaymentStartedAtUtc is DateTime started && !await context.Payments.AnyAsync(x => x.ReservationReference == old.Code
                && x.Status == PaymentStatus.Failed && x.CompletedAtUtc >= started, cancellationToken) && !await IsAbandonedAsync(context, old, cancellationToken))
                throw new BusinessRuleException("The payment of your last extension is still being checked.");
            old.Status = ExtensionStatus.Expired;
        }
        // Saved now, inside the caller's transaction, so that the old hold does not block the new one.
        await context.SaveChangesAsync(cancellationToken);
    }

    // The application stopped before the payment was even created. Nothing was asked from the provider.
    private async Task<bool> IsAbandonedAsync(ApplicationDbContext context, ReservationExtension extension, CancellationToken cancellationToken) =>
        extension.HoldUntilUtc <= Now
        && !await context.Payments.AnyAsync(x => x.ReservationReference == extension.Code, cancellationToken);

    // BR-10: the same space, free for the added time, in a car park that is open for the whole stay.
    private static async Task<bool> CanStayAsync(ApplicationDbContext context, Reservation reservation, DateTime newEndUtc,
        int parkingLotId, VehicleType vehicleType, DateTime now, CancellationToken cancellationToken) =>
        await context.IsOpenAsync(parkingLotId, reservation.StartUtc, newEndUtc, cancellationToken)
        && await context.FreeSpaces(reservation.EndUtc, newEndUtc, vehicleType, now)
            .AnyAsync(x => x.Id == reservation.ParkingSpaceId, cancellationToken);

    private void Apply(ApplicationDbContext context, ReservationExtension extension)
    {
        var reservation = extension.Reservation;
        extension.Status = ExtensionStatus.Applied;
        reservation.EndUtc = extension.NewEndUtc;
        reservation.PriceXaf += extension.PriceXaf;
        AddNotification(context, reservation, $"Reservation {reservation.Code} now ends on {reservation.EndUtc.ToCameroonTime()}.");
    }

    private Task MoveReminderAsync(Reservation reservation, CancellationToken cancellationToken) =>
        TryAsync(() => notifications.ScheduleReservationEndAsync(reservation.UserId, reservation.Code, reservation.EndUtc,
            cancellationToken: cancellationToken), "End reminder could not be moved for", reservation.Code);

    private async Task SettleExtensionsAsync(ApplicationDbContext context, CancellationToken cancellationToken)
    {
        // Paid, but not applied or refunded yet.
        var paid = await context.ReservationExtensions
            .Where(x => x.Status != ExtensionStatus.Applied && context.Payments.Any(p => p.ReservationReference == x.Code
                && p.Status == PaymentStatus.Succeeded && !context.Refunds.Any(r => r.PaymentId == p.Id)))
            .Select(x => x.Code).ToListAsync(cancellationToken);
        foreach (var code in paid)
            await TryAsync(() => SettleExtensionAsync(code, cancellationToken), "Extension could not be settled for", code);

        // Unlike an unpaid reservation, an extension stays Pending while its payment is unclear, so nobody pays twice.
        var now = Now;
        await context.ReservationExtensions
            .Where(x => x.Status == ExtensionStatus.Pending && x.HoldUntilUtc <= now
                && !context.Payments.Any(p => p.ReservationReference == x.Code && p.Status != PaymentStatus.Failed))
            .ExecuteUpdateAsync(x => x.SetProperty(e => e.Status, ExtensionStatus.Expired), cancellationToken);
    }

    // Safe to call many times, for an extension whose payment succeeded.
    private async Task SettleExtensionAsync(string extensionCode, CancellationToken cancellationToken)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var keys = await context.ReservationExtensions.Where(x => x.Code == extensionCode)
            .Select(x => new
            {
                x.Reservation.VehicleId, VehicleType = x.Reservation.Vehicle.Type, x.Reservation.ParkingSpace.ParkingLevel.ParkingLotId
            }).SingleAsync(cancellationToken);

        ReservationExtension extension;
        await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken))
        {
            await LockAsync(context, keys.VehicleId, keys.ParkingLotId, cancellationToken);
            extension = await context.ReservationExtensions.Include(x => x.Reservation)
                .SingleAsync(x => x.Code == extensionCode, cancellationToken);
            if (extension.Status == ExtensionStatus.Applied) return;
            if (extension.Status != ExtensionStatus.Refused)
            {
                if (await CanApplyAsync(context, extension, keys.ParkingLotId, keys.VehicleType, cancellationToken))
                    Apply(context, extension);
                else
                {
                    extension.Status = ExtensionStatus.Refused;
                    AddNotification(context, extension.Reservation, $"Reservation {extension.Reservation.Code} could not be extended "
                        + "because your payment arrived too late. A full refund of the extension has been requested.");
                }
                await context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
        }

        if (extension.Status == ExtensionStatus.Applied)
        {
            await MoveReminderAsync(extension.Reservation, cancellationToken);
            return;
        }
        var paymentId = await context.Payments.Where(x => x.ReservationReference == extensionCode)
            .Select(x => x.Id).SingleAsync(cancellationToken);
        // The driver got nothing for this payment, so the late-cancellation reduction (BR-09) must not apply.
        await refunds.RequestAsync(extension.Reservation.UserId, paymentId, FullRefundStart, cancellationToken);
    }

    private async Task<bool> CanApplyAsync(ApplicationDbContext context, ReservationExtension extension, int parkingLotId,
        VehicleType vehicleType, CancellationToken cancellationToken)
    {
        var now = Now;
        var reservation = extension.Reservation;
        // The stay can have ended, been cancelled or been extended in another way since the driver asked.
        if (extension.Status != ExtensionStatus.Pending || reservation.EndUtc != extension.OldEndUtc
            || reservation.Status is not (ReservationStatus.Confirmed or ReservationStatus.InProgress)) return false;
        // Paid in time: the hold kept the space. Paid late: only if nobody took the added time.
        return extension.HoldUntilUtc > now || (extension.NewEndUtc > now
            && await CanStayAsync(context, reservation, extension.NewEndUtc, parkingLotId, vehicleType, now, cancellationToken));
    }
}
