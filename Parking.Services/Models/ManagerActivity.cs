namespace Parking.Services.Models;

/// <summary>Paid bookings that start in the period. Cancelled and missed ones are included in the total.</summary>
public sealed record ManagerActivity(IReadOnlyList<CarParkActivity> CarParks, int Reservations, int Cancelled, int NoShows)
{
    /// <summary>The booked share of the spaces for each hour of the day in Cameroon time, for one car park or for all.</summary>
    public IReadOnlyList<double> OccupancyByHour(int? carParkId = null)
    {
        var carParks = CarParks.Where(x => carParkId is null || x.Id == carParkId).ToList();
        var spaces = carParks.Sum(x => x.Spaces);
        return Enumerable.Range(0, 24)
            .Select(hour => spaces == 0 ? 0 : carParks.Sum(x => x.OccupancyByHour[hour] * x.Spaces) / spaces).ToList();
    }
}

/// <summary>Shares go from 0 to 1. Occupancy covers the opening hours only.</summary>
public sealed record CarParkActivity(int Id, string Name, int Spaces, int Reservations, double Occupancy,
    IReadOnlyList<double> OccupancyByHour);
