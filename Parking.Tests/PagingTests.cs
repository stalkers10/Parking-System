using Microsoft.EntityFrameworkCore;
using Parking.Data.Entities;
using Parking.Services.Extensions;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

public class PagingTests
{
    [Fact]
    public async Task ToPagedResultAsync_OrderedUsers_ReturnsRequestedPageAndTotal()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.AddRange(Enumerable.Range(1, 5).Select(i =>
            new ApplicationUser { UserName = $"user{i}", FullName = $"User {i}" }));
        await context.SaveChangesAsync();

        var page = await context.Users.AsNoTracking().OrderBy(user => user.UserName)
            .ToPagedResultAsync(2, 2);

        Assert.Equal(5, page.TotalCount);
        Assert.Equal(3, page.TotalPages);
        Assert.Equal(new[] { "user3", "user4" }, page.Items.Select(user => user.UserName));
        Assert.True(page.HasPreviousPage);
        Assert.True(page.HasNextPage);
    }

    [Fact]
    public async Task ToPagedResultAsync_PageBeyondEnd_ClampsToLastPage()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.Add(new ApplicationUser { UserName = "user1" });
        await context.SaveChangesAsync();

        var page = await context.Users.OrderBy(user => user.UserName).ToPagedResultAsync(9, 2);

        Assert.Equal(1, page.PageNumber);
        Assert.Single(page.Items);
        Assert.False(page.HasNextPage);
    }

    [Fact]
    public async Task ToPagedResultAsync_EmptyQuery_ReturnsEmptyFirstPage()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();

        var page = await context.Users.OrderBy(user => user.UserName).ToPagedResultAsync(1, 10);

        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalCount);
        Assert.False(page.HasNextPage);
        Assert.False(page.HasPreviousPage);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 0)]
    public async Task ToPagedResultAsync_InvalidArguments_Throws(int pageNumber, int pageSize)
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            context.Users.ToPagedResultAsync(pageNumber, pageSize));
    }
}
