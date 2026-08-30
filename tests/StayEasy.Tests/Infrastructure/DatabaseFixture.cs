using Microsoft.EntityFrameworkCore;
using StayEasy.Core.Entities;
using StayEasy.Infrastructure.Data;

namespace StayEasy.Tests.Infrastructure;

/// <summary>
/// Points at a dedicated StayEasyTestDb on the same local SQL Server instance used by
/// the app (never StayEasyDb, and never any other database on the shared instance).
/// Applies the real EF Core migrations once per test run, then hands out fresh,
/// independently-connected DbContext instances so tests (including the concurrency
/// test) can simulate genuinely separate database clients.
/// </summary>
public class DatabaseFixture : IAsyncLifetime
{
    public const string ConnectionString =
        "Server=localhost;Database=StayEasyTestDb;Trusted_Connection=True;TrustServerCertificate=True;";

    public int RoomAId { get; private set; }
    public int RoomBId { get; private set; }
    public Guid GuestAId { get; private set; }
    public Guid GuestBId { get; private set; }

    public async Task InitializeAsync()
    {
        await using var db = CreateContext();
        await db.Database.MigrateAsync();

        var roomA = await db.Rooms.FirstOrDefaultAsync(r => r.RoomNumber == "TEST-A");
        if (roomA is null)
        {
            roomA = new Room { RoomNumber = "TEST-A", RoomType = "Single", NightlyRate = 50m };
            db.Rooms.Add(roomA);
        }

        var roomB = await db.Rooms.FirstOrDefaultAsync(r => r.RoomNumber == "TEST-B");
        if (roomB is null)
        {
            roomB = new Room { RoomNumber = "TEST-B", RoomType = "Double", NightlyRate = 80m };
            db.Rooms.Add(roomB);
        }

        var guestA = await db.Users.FirstOrDefaultAsync(u => u.Email == "guest-a@test.stayeasy.local");
        if (guestA is null)
        {
            guestA = new User { Email = "guest-a@test.stayeasy.local", FullName = "Test Guest A", PasswordHash = "n/a" };
            db.Users.Add(guestA);
        }

        var guestB = await db.Users.FirstOrDefaultAsync(u => u.Email == "guest-b@test.stayeasy.local");
        if (guestB is null)
        {
            guestB = new User { Email = "guest-b@test.stayeasy.local", FullName = "Test Guest B", PasswordHash = "n/a" };
            db.Users.Add(guestB);
        }

        await db.SaveChangesAsync();
        RoomAId = roomA.Id;
        RoomBId = roomB.Id;
        GuestAId = guestA.Id;
        GuestBId = guestB.Id;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public StayEasyDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<StayEasyDbContext>()
            .UseSqlServer(ConnectionString)
            .Options;
        return new StayEasyDbContext(options);
    }
}

[CollectionDefinition("Database")]
public class DatabaseCollection : ICollectionFixture<DatabaseFixture>
{
}
