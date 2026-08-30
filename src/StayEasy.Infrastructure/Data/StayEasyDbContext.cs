using Microsoft.EntityFrameworkCore;
using StayEasy.Core.Entities;

namespace StayEasy.Infrastructure.Data;

public class StayEasyDbContext : DbContext
{
    public StayEasyDbContext(DbContextOptions<StayEasyDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Booking> Bookings => Set<Booking>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.Email).HasMaxLength(256).IsRequired();
            e.Property(u => u.FullName).HasMaxLength(200).IsRequired();
            e.Property(u => u.PasswordHash).IsRequired();
        });

        modelBuilder.Entity<Room>(e =>
        {
            e.HasIndex(r => r.RoomNumber).IsUnique();
            e.Property(r => r.RoomNumber).HasMaxLength(20).IsRequired();
            e.Property(r => r.RoomType).HasMaxLength(50).IsRequired();
            e.Property(r => r.NightlyRate).HasColumnType("decimal(10,2)");
        });

        modelBuilder.Entity<Booking>(e =>
        {
            e.HasOne(b => b.Room).WithMany(r => r.Bookings).HasForeignKey(b => b.RoomId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(b => b.Guest).WithMany(u => u.Bookings).HasForeignKey(b => b.GuestId).OnDelete(DeleteBehavior.Restrict);

            // Supporting index for the RoomId-scoped range lock: SQL Server's
            // (UPDLOCK, HOLDLOCK) query in BookingService needs an index whose leading
            // column is RoomId so it can take a key-range lock scoped to that one room
            // (and the CheckIn/CheckOut gap within it) instead of escalating to a full
            // table lock. See BookingService.CreateBookingAsync and the README for detail.
            e.HasIndex(b => new { b.RoomId, b.CheckIn, b.CheckOut });

            e.Property(b => b.Status).HasConversion<int>();
        });
    }
}
