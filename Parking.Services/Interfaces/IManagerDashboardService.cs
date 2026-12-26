
using Parking.Services.DTOs;
using Parking.Services.Models;

namespace Parking.Services.Interfaces;

public interface IManagerDashboardService
{
    /// <summary>Spaces as they are right now.</summary>
    Task<ManagerDashboardDto> GetDashboardAsync();

    /// <summary>FR-24: bookings and occupancy between two days in Cameroon time, both included.</summary>
    Task<ManagerActivity> GetActivityAsync(DateOnly from, DateOnly through);
}
