
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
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

    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<AccessLog> AccessLogs => Set<AccessLog>();
    public DbSet<ReservationExtension> ReservationExtensions => Set<ReservationExtension>();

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

        builder.Entity<Reservation>(entity =>
        {
            entity.ToTable(table => table.HasCheckConstraint("CK_Reservations_EndAfterStart", "[EndUtc] > [StartUtc]"));
            entity.Property(x => x.Code).HasMaxLength(20).IsRequired();
            // Databases do not remember that a date is UTC, and services refuse dates that do not say so.
            var utc = new ValueConverter<DateTime, DateTime>(x => x, x => DateTime.SpecifyKind(x, DateTimeKind.Utc));
            entity.Property(x => x.StartUtc).HasConversion(utc);
            entity.Property(x => x.EndUtc).HasConversion(utc);
            entity.Property(x => x.CreatedAtUtc).HasConversion(utc);
            entity.Property(x => x.HoldUntilUtc).HasConversion(utc);
            entity.Property(x => x.CancelledAtUtc).HasConversion(utc);
            entity.Property(x => x.Status).IsConcurrencyToken();
            entity.HasIndex(x => x.Code).IsUnique();
            entity.HasIndex(x => new { x.ParkingSpaceId, x.StartUtc, x.EndUtc });
            // Small index for the job that looks for payments of held reservations.
            entity.HasIndex(x => x.HoldUntilUtc).HasFilter("[HoldUntilUtc] IS NOT NULL");
            // Reservations are history: a user, vehicle or space that has some cannot be deleted.
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Vehicle).WithMany().HasForeignKey(x => x.VehicleId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.ParkingSpace).WithMany().HasForeignKey(x => x.ParkingSpaceId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ReservationExtension>(entity =>
        {
            entity.ToTable(table => table.HasCheckConstraint("CK_ReservationExtensions_NewEndAfterOldEnd", "[NewEndUtc] > [OldEndUtc]"));
            entity.Property(x => x.Code).HasMaxLength(30).IsRequired();
            var utc = new ValueConverter<DateTime, DateTime>(x => x, x => DateTime.SpecifyKind(x, DateTimeKind.Utc));
            entity.Property(x => x.OldEndUtc).HasConversion(utc);
            entity.Property(x => x.NewEndUtc).HasConversion(utc);
            entity.Property(x => x.CreatedAtUtc).HasConversion(utc);
            entity.Property(x => x.HoldUntilUtc).HasConversion(utc);
            entity.Property(x => x.PaymentStartedAtUtc).HasConversion(utc);
            entity.Property(x => x.Status).IsConcurrencyToken();
            entity.HasIndex(x => x.Code).IsUnique();
            entity.HasIndex(x => x.Status);
            entity.HasOne(x => x.Reservation).WithMany().HasForeignKey(x => x.ReservationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AccessLog>(entity =>
        {
            var utc = new ValueConverter<DateTime, DateTime>(x => x, x => DateTime.SpecifyKind(x, DateTimeKind.Utc));
            entity.Property(x => x.EntryAtUtc).HasConversion(utc);
            // Two agents must not fix two different fees for the same exit.
            entity.Property(x => x.ExitAtUtc).HasConversion(utc).IsConcurrencyToken();
            entity.HasOne(x => x.Reservation).WithOne().HasForeignKey<AccessLog>(x => x.ReservationId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
