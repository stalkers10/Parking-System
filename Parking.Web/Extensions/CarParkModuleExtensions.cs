using Parking.Services.Extensions;

namespace Parking.Web.Extensions;

public static class CarParkModuleExtensions
{
    public static IServiceCollection AddCarParkModule(this IServiceCollection services)
    {
        return services.AddParkingServices();
    }
}
