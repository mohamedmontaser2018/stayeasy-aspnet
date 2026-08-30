using Microsoft.EntityFrameworkCore;
using StayEasy.Core.Entities;
using StayEasy.Core.Exceptions;
using StayEasy.Infrastructure.Services;
using StayEasy.Tests.Infrastructure;

namespace StayEasy.Tests;

/// <summary>
/// Runs against a real SQL Server database (StayEasyTestDb on the same local instance
/// as the app's StayEasyDb - never an in-memory provider) because the whole point of
/// this test suite is proving the UPDLOCK/HOLDLOCK locking strategy in
/// BookingService.CreateBookingAsync actually serializes concurrent writers on real
/// SQL Server transaction/lock machinery.
/// </summary>
[Collection("Database")]
public class BookingServiceTests : IAsyncLifetime
{
    private readonly DatabaseFixture _fixture;

    public BookingServiceTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        // Fresh slate for every test: delete only booking rows (rooms/users are
        // shared, stable fixtures) so each test's overlap logic is unambiguous.
        await using var db = _fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM Bookings");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task CreateBooking_NonOverlapping_Succeeds()
    {
        await using var db = _fixture.CreateContext();
        var service = new BookingService(db);

        var booking = await service.CreateBookingAsync(
            _fixture.RoomAId, _fixture.GuestAId,
            new DateOnly(2027, 1, 10), new DateOnly(2027, 1, 15));

        Assert.NotEqual(Guid.Empty, booking.Id);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.Equal(_fixture.RoomAId, booking.RoomId);
    }

    [Fact]
    public async Task CreateBooking_OverlappingSameRoom_IsRejected_ExistingBookingUntouched()
    {
        await using var db1 = _fixture.CreateContext();
        var service1 = new BookingService(db1);
        var existing = await service1.CreateBookingAsync(
            _fixture.RoomAId, _fixture.GuestAId,
            new DateOnly(2027, 2, 10), new DateOnly(2027, 2, 15));

        await using var db2 = _fixture.CreateContext();
        var service2 = new BookingService(db2);

        await Assert.ThrowsAsync<BookingConflictException>(() =>
            service2.CreateBookingAsync(
                _fixture.RoomAId, _fixture.GuestBId,
                new DateOnly(2027, 2, 12), new DateOnly(2027, 2, 18)));

        await using var verifyDb = _fixture.CreateContext();
        var stillThere = await verifyDb.Bookings.AsNoTracking().FirstOrDefaultAsync(b => b.Id == existing.Id);
        Assert.NotNull(stillThere);
        Assert.Equal(BookingStatus.Confirmed, stillThere!.Status);
        Assert.Equal(new DateOnly(2027, 2, 10), stillThere.CheckIn);
        Assert.Equal(new DateOnly(2027, 2, 15), stillThere.CheckOut);

        var confirmedCountForRoom = await verifyDb.Bookings
            .CountAsync(b => b.RoomId == _fixture.RoomAId && b.Status == BookingStatus.Confirmed);
        Assert.Equal(1, confirmedCountForRoom);
    }

    [Fact]
    public async Task CreateBooking_IdenticalDateRange_IsRejected()
    {
        await using var db1 = _fixture.CreateContext();
        var service1 = new BookingService(db1);
        await service1.CreateBookingAsync(
            _fixture.RoomAId, _fixture.GuestAId,
            new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 5));

        await using var db2 = _fixture.CreateContext();
        var service2 = new BookingService(db2);

        await Assert.ThrowsAsync<BookingConflictException>(() =>
            service2.CreateBookingAsync(
                _fixture.RoomAId, _fixture.GuestBId,
                new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 5)));
    }

    [Fact]
    public async Task CreateBooking_PartiallyOverlappingDateRange_IsRejected()
    {
        await using var db1 = _fixture.CreateContext();
        var service1 = new BookingService(db1);
        await service1.CreateBookingAsync(
            _fixture.RoomAId, _fixture.GuestAId,
            new DateOnly(2027, 4, 10), new DateOnly(2027, 4, 20));

        await using var db2 = _fixture.CreateContext();
        var service2 = new BookingService(db2);

        // Overlaps only the tail end of the existing booking.
        await Assert.ThrowsAsync<BookingConflictException>(() =>
            service2.CreateBookingAsync(
                _fixture.RoomAId, _fixture.GuestBId,
                new DateOnly(2027, 4, 18), new DateOnly(2027, 4, 25)));
    }

    [Fact]
    public async Task CreateBooking_BackToBackAdjacentRanges_BothSucceed()
    {
        // Boundary check on the overlap predicate: a checkout date equal to another
        // booking's checkin date must NOT count as an overlap (standard hotel
        // semantics - the room turns over same-day).
        await using var db1 = _fixture.CreateContext();
        var service1 = new BookingService(db1);
        var first = await service1.CreateBookingAsync(
            _fixture.RoomAId, _fixture.GuestAId,
            new DateOnly(2027, 6, 1), new DateOnly(2027, 6, 5));

        await using var db2 = _fixture.CreateContext();
        var service2 = new BookingService(db2);
        var second = await service2.CreateBookingAsync(
            _fixture.RoomAId, _fixture.GuestBId,
            new DateOnly(2027, 6, 5), new DateOnly(2027, 6, 9));

        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public async Task CreateBooking_DifferentRoomSameDates_Succeeds()
    {
        var checkIn = new DateOnly(2027, 7, 1);
        var checkOut = new DateOnly(2027, 7, 8);

        await using var db1 = _fixture.CreateContext();
        var service1 = new BookingService(db1);
        var bookingA = await service1.CreateBookingAsync(_fixture.RoomAId, _fixture.GuestAId, checkIn, checkOut);

        await using var db2 = _fixture.CreateContext();
        var service2 = new BookingService(db2);
        var bookingB = await service2.CreateBookingAsync(_fixture.RoomBId, _fixture.GuestBId, checkIn, checkOut);

        Assert.Equal(_fixture.RoomAId, bookingA.RoomId);
        Assert.Equal(_fixture.RoomBId, bookingB.RoomId);
        Assert.NotEqual(bookingA.RoomId, bookingB.RoomId);
    }

    [Fact]
    public async Task CreateBooking_TwoConcurrentOverlappingRequestsSameRoom_OnlyOneSucceeds()
    {
        // The key test: two genuinely separate DbContexts (separate SqlConnections,
        // simulating two separate concurrent API requests) race to book overlapping
        // ranges on the SAME room via Task.WhenAll. The UPDLOCK+HOLDLOCK hint in
        // BookingService must force one to block behind the other's transaction and
        // then correctly see the just-committed row as a conflict.
        var checkIn1 = new DateOnly(2027, 8, 1);
        var checkOut1 = new DateOnly(2027, 8, 10);
        var checkIn2 = new DateOnly(2027, 8, 5); // overlaps checkIn1..checkOut1
        var checkOut2 = new DateOnly(2027, 8, 12);

        await using var db1 = _fixture.CreateContext();
        await using var db2 = _fixture.CreateContext();
        var service1 = new BookingService(db1);
        var service2 = new BookingService(db2);

        var task1 = TryCreate(service1, _fixture.RoomAId, _fixture.GuestAId, checkIn1, checkOut1);
        var task2 = TryCreate(service2, _fixture.RoomAId, _fixture.GuestBId, checkIn2, checkOut2);

        var results = await Task.WhenAll(task1, task2);

        var successes = results.Where(r => r.Success).ToList();
        var failures = results.Where(r => !r.Success).ToList();

        Assert.Equal(1, successes.Count);
        Assert.Equal(1, failures.Count);
        Assert.IsType<BookingConflictException>(failures[0].Error);

        await using var verifyDb = _fixture.CreateContext();
        var confirmedCount = await verifyDb.Bookings
            .CountAsync(b => b.RoomId == _fixture.RoomAId && b.Status == BookingStatus.Confirmed);
        Assert.Equal(1, confirmedCount);
    }

    [Fact]
    public async Task CancelBooking_ThenRebookSameRange_Succeeds()
    {
        await using var db1 = _fixture.CreateContext();
        var service1 = new BookingService(db1);
        var booking = await service1.CreateBookingAsync(
            _fixture.RoomAId, _fixture.GuestAId,
            new DateOnly(2027, 9, 1), new DateOnly(2027, 9, 5));

        await service1.CancelBookingAsync(booking.Id, _fixture.GuestAId);

        await using var db2 = _fixture.CreateContext();
        var service2 = new BookingService(db2);
        var rebooked = await service2.CreateBookingAsync(
            _fixture.RoomAId, _fixture.GuestBId,
            new DateOnly(2027, 9, 1), new DateOnly(2027, 9, 5));

        Assert.Equal(BookingStatus.Confirmed, rebooked.Status);
    }

    [Fact]
    public async Task GetAvailableRoomsAsync_ExcludesBookedRoom()
    {
        var checkIn = new DateOnly(2027, 10, 1);
        var checkOut = new DateOnly(2027, 10, 5);

        await using var db1 = _fixture.CreateContext();
        var service1 = new BookingService(db1);
        await service1.CreateBookingAsync(_fixture.RoomAId, _fixture.GuestAId, checkIn, checkOut);

        await using var db2 = _fixture.CreateContext();
        var service2 = new BookingService(db2);
        var available = await service2.GetAvailableRoomsAsync(checkIn, checkOut);

        Assert.DoesNotContain(available, r => r.Id == _fixture.RoomAId);
        Assert.Contains(available, r => r.Id == _fixture.RoomBId);
    }

    private static async Task<(bool Success, Exception? Error)> TryCreate(
        BookingService service, int roomId, Guid guestId, DateOnly checkIn, DateOnly checkOut)
    {
        try
        {
            await service.CreateBookingAsync(roomId, guestId, checkIn, checkOut);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex);
        }
    }
}
