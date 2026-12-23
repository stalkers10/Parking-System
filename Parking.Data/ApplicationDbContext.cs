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
    }
}