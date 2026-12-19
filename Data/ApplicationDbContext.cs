using BookingMusicStudio.Domain;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BookingMusicStudio.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Studio> Studios => Set<Studio>();
    public DbSet<Equipment> Equipments => Set<Equipment>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<ReservationEquipment> ReservationEquipments => Set<ReservationEquipment>();
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Studio>().HasIndex(x => x.Number).IsUnique();
        builder.Entity<Equipment>().HasIndex(x => x.Code).IsUnique();
        builder.Entity<Reservation>().HasIndex(x => x.ReservationNo).IsUnique();
        builder.Entity<Reservation>().HasIndex(x => x.CheckInToken).IsUnique();
        builder.Entity<Reservation>().HasIndex(x => new { x.StudioId, x.StartAt, x.EndAt });
        builder.Entity<Reservation>().HasIndex(x => new { x.UserId, x.StartAt });
        builder.Entity<Reservation>().Property(x => x.Version).IsConcurrencyToken();
        builder.Entity<ReservationEquipment>().HasKey(x => new { x.ReservationId, x.EquipmentId });
        builder.Entity<ReservationEquipment>().HasOne(x => x.Reservation)
            .WithMany(x => x.Equipments).HasForeignKey(x => x.ReservationId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Notification>().HasIndex(x => new { x.UserId, x.IsRead, x.CreatedAt });
    }
}
