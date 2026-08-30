using Microsoft.EntityFrameworkCore;
using StayEasy.Core.Entities;
using StayEasy.Core.Exceptions;
using StayEasy.Core.Interfaces;
using StayEasy.Infrastructure.Data;

namespace StayEasy.Infrastructure.Services;

/// <summary>
/// Owns the one piece of business logic in this app that has a real concurrency story:
/// preventing two overlapping bookings from ever being created for the same room.
///
/// SQL Server has no native date-range exclusion constraint (unlike PostgreSQL's
/// EXCLUDE USING gist), so correctness here comes entirely from how the
/// check-for-overlap-then-insert sequence is locked.
///
/// Strategy: a single database transaction wraps both the overlap check and the
/// insert. The overlap check is issued as raw SQL carrying the SQL Server table hints
/// <c>WITH (UPDLOCK, HOLDLOCK)</c>:
///   - UPDLOCK takes an update-intent lock on whatever the SELECT touches, so a second
///     transaction running the *same* SELECT concurrently is forced to block on it
///     instead of both transactions independently reading "no conflict" (the classic
///     check-then-act race).
///   - HOLDLOCK is SQL Server's per-table-hint equivalent of SERIALIZABLE for this one
///     query: it holds the lock until the transaction commits or rolls back, and -
///     critically - if there is a supporting index it takes a *key-range* lock, which
///     also blocks a concurrent INSERT into the gap even when the SELECT returns zero
///     rows (protecting against phantoms, not just already-visible rows).
///   - The supporting index is StayEasyDbContext's IX_Bookings_RoomId_CheckIn_CheckOut,
///     with RoomId as the leading column. That scopes the range lock to the specific
///     room being booked, so two guests booking two *different* rooms at the same
///     instant are not serialized against each other - only concurrent attempts on the
///     *same* room are.
///
/// Net effect: the second of two concurrent overlapping requests for the same room
/// blocks on the SELECT until the first transaction commits its INSERT, then re-runs
/// the SELECT, sees the just-committed row, and is correctly rejected with
/// BookingConflictException. Exactly one of the two succeeds - never zero, never both.
///
/// Caveat (documented, not swept under the rug): this in-process test proves
/// correctness for concurrent callers sharing one SQL Server instance and one
/// connection pool. It does not by itself prove behavior under true multi-instance
/// horizontal scale-out, connection pool exhaustion, or extended lock-wait timeouts
/// under heavy load - a full load test against a deployed cluster would additionally
/// need to measure lock-wait queueing time and tune the command timeout accordingly.
/// </summary>
public class BookingService : IBookingService
{
    private readonly StayEasyDbContext _db;

    public BookingService(StayEasyDbContext db)
    {
        _db = db;
    }

    public async Task<Booking> CreateBookingAsync(int roomId, Guid guestId, DateOnly checkIn, DateOnly checkOut, CancellationToken ct = default)
    {
        if (checkIn >= checkOut)
        {
            throw new InvalidBookingRangeException("Check-in date must be before check-out date.");
        }

        var roomExists = await _db.Rooms.AnyAsync(r => r.Id == roomId, ct);
        if (!roomExists)
        {
            throw new RoomNotFoundException(roomId);
        }

        // Explicit transaction: both the locked overlap check and the insert must
        // happen atomically, or the lock is pointless.
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);

        var confirmedStatus = (int)BookingStatus.Confirmed;

        // Raw SQL (not LINQ) specifically so we can attach the UPDLOCK/HOLDLOCK table
        // hints - this is the line that makes the whole class concurrency-safe.
        var overlapping = await _db.Bookings
            .FromSqlInterpolated($@"
                SELECT * FROM Bookings WITH (UPDLOCK, HOLDLOCK)
                WHERE RoomId = {roomId}
                  AND Status = {confirmedStatus}
                  AND CheckIn < {checkOut}
                  AND CheckOut > {checkIn}")
            .AsNoTracking()
            .ToListAsync(ct);

        if (overlapping.Count > 0)
        {
            await transaction.RollbackAsync(ct);
            throw new BookingConflictException(roomId, checkIn, checkOut);
        }

        var booking = new Booking
        {
            RoomId = roomId,
            GuestId = guestId,
            CheckIn = checkIn,
            CheckOut = checkOut,
            Status = BookingStatus.Confirmed
        };

        _db.Bookings.Add(booking);
        await _db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return booking;
    }

    public async Task<bool> IsRoomAvailableAsync(int roomId, DateOnly checkIn, DateOnly checkOut, CancellationToken ct = default)
    {
        var hasOverlap = await _db.Bookings.AsNoTracking().AnyAsync(
            b => b.RoomId == roomId
                 && b.Status == BookingStatus.Confirmed
                 && b.CheckIn < checkOut
                 && b.CheckOut > checkIn,
            ct);

        return !hasOverlap;
    }

    public async Task<IReadOnlyList<Room>> GetAvailableRoomsAsync(DateOnly checkIn, DateOnly checkOut, CancellationToken ct = default)
    {
        if (checkIn >= checkOut)
        {
            throw new InvalidBookingRangeException("Check-in date must be before check-out date.");
        }

        var bookedRoomIds = _db.Bookings
            .Where(b => b.Status == BookingStatus.Confirmed && b.CheckIn < checkOut && b.CheckOut > checkIn)
            .Select(b => b.RoomId);

        return await _db.Rooms
            .AsNoTracking()
            .Where(r => !bookedRoomIds.Contains(r.Id))
            .OrderBy(r => r.RoomNumber)
            .ToListAsync(ct);
    }

    public async Task CancelBookingAsync(Guid bookingId, Guid guestId, CancellationToken ct = default)
    {
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == bookingId, ct);
        if (booking is null)
        {
            throw new BookingNotFoundException(bookingId);
        }

        if (booking.GuestId != guestId)
        {
            throw new ForbiddenBookingActionException("You do not own this booking.");
        }

        booking.Status = BookingStatus.Cancelled;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<Booking>> GetBookingsForGuestAsync(Guid guestId, CancellationToken ct = default)
    {
        return await _db.Bookings
            .AsNoTracking()
            .Include(b => b.Room)
            .Where(b => b.GuestId == guestId)
            .OrderByDescending(b => b.CreatedAtUtc)
            .ToListAsync(ct);
    }
}
