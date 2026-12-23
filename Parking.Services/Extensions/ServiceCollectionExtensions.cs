
using Microsoft.Extensions.DependencyInjection;
using Parking.Services.Interfaces;
using Parking.Services.Services;

namespace Parking.Services.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddParkingServices(
        this IServiceCollection services)
    {
        services.AddScoped<IParkingLotService, ParkingLotService>();
        services.AddScoped<IParkingLevelService, ParkingLevelService>();
        services.AddScoped<IParkingSpaceService, ParkingSpaceService>();
        services.AddScoped<IPricingRuleService, PricingRuleService>();
        services.AddScoped<IManagerDashboardService, ManagerDashboardService>();

        return services;
    }
}
