using Microsoft.EntityFrameworkCore;
using Parking.Services.Models;

namespace Parking.Services.Extensions;

public static class PagingExtensions
{
    // Apply filtering and a stable ordering before calling this method.
    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> query, int pageNumber, int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        var total = await query.CountAsync(cancellationToken);
        var pages = Math.Max(1, (int)Math.Ceiling((double)total / pageSize));
        var currentPage = Math.Min(pageNumber, pages);
        var items = await query.Skip((currentPage - 1) * pageSize)
            .Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<T>(items, total, currentPage, pageSize);
    }
}
