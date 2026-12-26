
using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.DTOs;
using Parking.Services.Interfaces;

namespace Parking.Services.Services;

public class PricingRuleService(IDbContextFactory<ApplicationDbContext> factory) : IPricingRuleService
{
    public async Task<IReadOnlyList<PricingRuleDto>> GetByParkingLotAsync(
        int parkingLotId)
    {
        await using var context = await factory.CreateDbContextAsync();
        return await context.PricingRules
            .AsNoTracking()
            .Where(p => p.ParkingLotId == parkingLotId)
            .OrderByDescending(p => p.EffectiveFrom)
            .Select(p => new PricingRuleDto
            {
                Id = p.Id,
                ParkingLotId = p.ParkingLotId,
                ParkingLotName = p.ParkingLot.Name,
                SpaceType = p.SpaceType,
                HourlyRate = p.HourlyRate,
                DailyRate = p.DailyRate,
                NightRate = p.NightRate,
                MaximumDailyPrice = p.MaximumDailyPrice,
                EffectiveFrom = p.EffectiveFrom,
                EffectiveTo = p.EffectiveTo,
                IsActive = p.IsActive
            })
            .ToListAsync();
    }

    public async Task<PricingRuleDto?> GetByIdAsync(int id)
    {
        await using var context = await factory.CreateDbContextAsync();
        return await context.PricingRules
            .AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new PricingRuleDto
            {
                Id = p.Id,
                ParkingLotId = p.ParkingLotId,
                ParkingLotName = p.ParkingLot.Name,
                SpaceType = p.SpaceType,
                HourlyRate = p.HourlyRate,
                DailyRate = p.DailyRate,
                NightRate = p.NightRate,
                MaximumDailyPrice = p.MaximumDailyPrice,
                EffectiveFrom = p.EffectiveFrom,
                EffectiveTo = p.EffectiveTo,
                IsActive = p.IsActive
            })
            .FirstOrDefaultAsync();
    }

    public async Task<PricingRuleDto> CreateAsync(
        CreatePricingRuleRequest request)
    {
        await using var context = await factory.CreateDbContextAsync();
        ValidateRequest(request);

        var parkingLot = await context.ParkingLots
            .FirstOrDefaultAsync(p =>
                p.Id == request.ParkingLotId && p.IsActive);

        if (parkingLot == null)
        {
            throw new InvalidOperationException(
                "The selected car park does not exist or is inactive.");
        }

        bool overlap = await context.PricingRules.AnyAsync(p =>
            p.ParkingLotId == request.ParkingLotId &&
            p.SpaceType == request.SpaceType &&
            p.IsActive &&
            (p.EffectiveTo == null ||
             p.EffectiveTo >= request.EffectiveFrom) &&
            (request.EffectiveTo == null ||
             p.EffectiveFrom <= request.EffectiveTo));

        if (overlap)
        {
            throw new InvalidOperationException(
                "An active pricing rule already exists for this period and space type.");
        }

        var rule = new PricingRule
        {
            ParkingLotId = request.ParkingLotId,
            SpaceType = request.SpaceType,
            HourlyRate = request.HourlyRate,
            DailyRate = request.DailyRate,
            NightRate = request.NightRate,
            MaximumDailyPrice = request.MaximumDailyPrice,
            EffectiveFrom = request.EffectiveFrom,
            EffectiveTo = request.EffectiveTo,
            IsActive = true
        };

        context.PricingRules.Add(rule);
        await context.SaveChangesAsync();

        return await GetByIdAsync(rule.Id)
            ?? throw new InvalidOperationException(
                "The pricing rule could not be retrieved after creation.");
    }

    public async Task<bool> UpdateAsync(
        int id,
        CreatePricingRuleRequest request)
    {
        await using var context = await factory.CreateDbContextAsync();
        ValidateRequest(request);

        var rule = await context.PricingRules
            .FirstOrDefaultAsync(p => p.Id == id);

        if (rule == null)
            return false;

        var parkingLot = await context.ParkingLots
            .FirstOrDefaultAsync(p =>
                p.Id == request.ParkingLotId && p.IsActive);

        if (parkingLot == null)
        {
            throw new InvalidOperationException(
                "The selected car park does not exist or is inactive.");
        }

        bool overlap = await context.PricingRules.AnyAsync(p =>
            p.Id != id &&
            p.ParkingLotId == request.ParkingLotId &&
            p.SpaceType == request.SpaceType &&
            p.IsActive &&
            (p.EffectiveTo == null ||
             p.EffectiveTo >= request.EffectiveFrom) &&
            (request.EffectiveTo == null ||
             p.EffectiveFrom <= request.EffectiveTo));

        if (overlap)
        {
            throw new InvalidOperationException(
                "Another active pricing rule already exists for this period and space type.");
        }

        rule.ParkingLotId = request.ParkingLotId;
        rule.SpaceType = request.SpaceType;
        rule.HourlyRate = request.HourlyRate;
        rule.DailyRate = request.DailyRate;
        rule.NightRate = request.NightRate;
        rule.MaximumDailyPrice = request.MaximumDailyPrice;
        rule.EffectiveFrom = request.EffectiveFrom;
        rule.EffectiveTo = request.EffectiveTo;

        await context.SaveChangesAsync();

        return true;
    }

    public async Task<bool> DeactivateAsync(int id)
    {
        await using var context = await factory.CreateDbContextAsync();
        var rule = await context.PricingRules
            .FirstOrDefaultAsync(p => p.Id == id);

        if (rule == null)
            return false;

        rule.IsActive = false;

        await context.SaveChangesAsync();

        return true;
    }

    private static void ValidateRequest(
        CreatePricingRuleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ParkingLotId <= 0)
            throw new ArgumentException("A valid car park is required.");

        if (request.HourlyRate < 0 ||
            request.DailyRate < 0 ||
            request.NightRate < 0 ||
            request.MaximumDailyPrice < 0)
        {
            throw new ArgumentException(
                "Pricing values cannot be negative.");
        }

        if (request.EffectiveTo.HasValue &&
            request.EffectiveTo.Value <= request.EffectiveFrom)
        {
            throw new ArgumentException(
                "The end date must be later than the start date.");
        }

        if (request.SpaceType.HasValue &&
            !Enum.IsDefined(request.SpaceType.Value))
        {
            throw new ArgumentException("Invalid parking space type.");
        }
    }
}
