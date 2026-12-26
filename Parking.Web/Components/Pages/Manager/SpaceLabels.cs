using Parking.Data.Entities;

namespace Parking.Web.Components.Pages.Manager;

internal static class SpaceLabels
{
    public static string Label(this ParkingSpaceType type) => type switch
    {
        ParkingSpaceType.ElectricVehicle => "Electric vehicle",
        ParkingSpaceType.Accessible => "Disabled access",
        _ => type.ToString()
    };

    public static string Label(this ParkingSpaceStatus status) => status switch
    {
        ParkingSpaceStatus.Available => "Free",
        ParkingSpaceStatus.OutOfService => "Out of service",
        _ => status.ToString()
    };
}
