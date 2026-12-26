
using Parking.Services.DTOs;

namespace Parking.Services.Interfaces;

public interface IManagerDashboardService
{
    Task<ManagerDashboardDto> GetDashboardAsync();
}
