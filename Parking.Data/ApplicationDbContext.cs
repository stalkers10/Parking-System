
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Parking.Data.Entities;

namespace Parking.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<ParkingLot> ParkingLots => Set<ParkingLot>();

    public DbSet<ParkingLevel> ParkingLevels => Set<ParkingLevel>();

    public DbSet<ParkingSpace> ParkingSpaces => Set<ParkingSpace>();

    public DbSet<PricingRule> PricingRules => Set<PricingRule>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Payment>(entity =>
        {
            entity.Property(x => x.ReservationReference).HasMaxLength(100).IsRequired();
            entity.Property(x => x.CamPayReference).HasMaxLength(100);
            entity.Property(x => x.PayerPhone).HasMaxLength(15);
            entity.Property(x => x.Status).IsConcurrencyToken();
            entity.HasIndex(x => x.ReservationReference).IsUnique();
            entity.HasIndex(x => x.CamPayReference).IsUnique().HasFilter("[CamPayReference] IS NOT NULL");
            entity.HasIndex(x => new { x.UserId, x.CreatedAtUtc });
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Receipt).WithOne(x => x.Payment).HasForeignKey<Receipt>(x => x.PaymentId);
        });

        builder.Entity<Refund>(entity =>
        {
            entity.Property(x => x.CamPayReference).HasMaxLength(100);
            entity.Property(x => x.ReviewedByUserId).HasMaxLength(450);
            entity.Property(x => x.Status).IsConcurrencyToken();
            entity.HasOne(x => x.Payment).WithMany().HasForeignKey(x => x.PaymentId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => x.PaymentId).IsUnique();
        });

        builder.Entity<Vehicle>(entity =>
        {
            entity.Property(x => x.Plate).HasMaxLength(15).IsRequired();
            entity.HasIndex(x => x.Plate).IsUnique();
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId);
        });

        builder.Entity<Notification>(entity =>
        {
            entity.Property(x => x.Message).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.DeduplicationKey).HasMaxLength(160);
            entity.HasIndex(x => new { x.UserId, x.DeduplicationKey }).IsUnique()
                .HasFilter("[DeduplicationKey] IS NOT NULL");
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId);
            entity.HasIndex(x => new { x.UserId, x.CreatedAtUtc });
        });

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
