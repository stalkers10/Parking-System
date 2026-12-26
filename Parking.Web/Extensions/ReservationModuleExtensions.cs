using Parking.Services.Implementations;
using Parking.Services.Interfaces;

namespace Parking.Web.Extensions;

public static class ReservationModuleExtensions
{
    public static IServiceCollection AddReservationModule(this IServiceCollection services)
    {
        services.AddScoped<IAvailabilityService, AvailabilityService>();
        return services;
    }
}
