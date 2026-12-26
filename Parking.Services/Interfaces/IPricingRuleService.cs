
using Parking.Services.DTOs;

namespace Parking.Services.Interfaces;

public interface IPricingRuleService
{
    Task<IReadOnlyList<PricingRuleDto>> GetByParkingLotAsync(
        int parkingLotId);

    Task<PricingRuleDto?> GetByIdAsync(int id);

    Task<PricingRuleDto> CreateAsync(
        CreatePricingRuleRequest request);

    Task<bool> UpdateAsync(
        int id,
        CreatePricingRuleRequest request);

    Task<bool> DeactivateAsync(int id);
}
