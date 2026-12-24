
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Parking.Data.Entities;

namespace Parking.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<ParkingLot> ParkingLots => Set<ParkingLot>();

    public DbSet<ParkingLevel> ParkingLevels => Set<ParkingLevel>();

    public DbSet<ParkingSpace> ParkingSpaces => Set<ParkingSpace>();

    public DbSet<PricingRule> PricingRules => Set<PricingRule>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Parking lot -> Levels
        builder.Entity<ParkingLot>()
            .HasMany(p => p.Levels)
            .WithOne(l => l.ParkingLot)
            .HasForeignKey(l => l.ParkingLotId)
            .OnDelete(DeleteBehavior.Cascade);

        // Parking level -> Spaces
        builder.Entity<ParkingLevel>()
            .HasMany<ParkingSpace>()
            .WithOne(s => s.ParkingLevel)
            .HasForeignKey(s => s.ParkingLevelId)
            .OnDelete(DeleteBehavior.Cascade);

        // Parking lot -> Pricing rules
        builder.Entity<PricingRule>()
            .HasOne(p => p.ParkingLot)
            .WithMany()
            .HasForeignKey(p => p.ParkingLotId)
            .OnDelete(DeleteBehavior.Cascade);

        // Latitude and longitude precision
        builder.Entity<ParkingLot>()
            .Property(p => p.Latitude)
            .HasPrecision(9, 6);

        builder.Entity<ParkingLot>()
            .Property(p => p.Longitude)
            .HasPrecision(9, 6);

        // Pricing decimal precision
        builder.Entity<PricingRule>()
            .Property(p => p.HourlyRate)
            .HasPrecision(10, 2);

        builder.Entity<PricingRule>()
            .Property(p => p.DailyRate)
            .HasPrecision(10, 2);

        builder.Entity<PricingRule>()
            .Property(p => p.NightRate)
            .HasPrecision(10, 2);

        builder.Entity<PricingRule>()
            .Property(p => p.MaximumDailyPrice)
            .HasPrecision(10, 2);

        // Prevent duplicate space numbers on the same level
        builder.Entity<ParkingSpace>()
            .HasIndex(s => new { s.ParkingLevelId, s.SpaceNumber })
            .IsUnique();
    }
}
