using Parking.Services.Models;

namespace Parking.Services.Interfaces;

public interface IReportService
{
    Task<RevenueReport> RevenueAsync(DateOnly from, DateOnly through, int pageNumber, int pageSize,
        CancellationToken cancellationToken = default);
    Task<byte[]> ExportRevenueCsvAsync(DateOnly from, DateOnly through, CancellationToken cancellationToken = default);
}
