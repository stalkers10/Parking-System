using Parking.Services.Implementations;
using Parking.Services.Interfaces;
using Parking.Services.Rules;
using Parking.Web.Services;

namespace Parking.Web.Extensions;

public static class ReservationModuleExtensions
{
    public static IServiceCollection AddReservationModule(this IServiceCollection services)
    {
        services.AddScoped<IAvailabilityService, AvailabilityService>();
        services.AddScoped<IReservationService, ReservationService>();
        services.AddSingleton(provider =>
            provider.GetRequiredService<IConfiguration>().GetSection("Parking").Get<ParkingOptions>() ?? new());
        services.AddHostedService<ReservationWorker>();
        return services;
    }
}
