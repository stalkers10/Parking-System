namespace Parking.Data.Entities;

public enum VehicleType { Car, Motorbike, Electric, DisabledAccess }

public class Vehicle
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Plate { get; set; } = string.Empty;
    public VehicleType Type { get; set; }
}
