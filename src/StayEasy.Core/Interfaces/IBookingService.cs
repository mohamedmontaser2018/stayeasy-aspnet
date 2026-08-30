using StayEasy.Core.Entities;

namespace StayEasy.Core.Interfaces;

public interface IBookingService
{
    /// <summary>
    /// Atomically checks for an overlapping confirmed booking on the same room and, if none
    /// exists, creates the new booking. Throws <see cref="Exceptions.BookingConflictException"/>
    /// if an overlap is found (including identical or partially-overlapping ranges).
    /// </summary>
    Task<Booking> CreateBookingAsync(int roomId, Guid guestId, DateOnly checkIn, DateOnly checkOut, CancellationToken ct = default);

    Task<bool> IsRoomAvailableAsync(int roomId, DateOnly checkIn, DateOnly checkOut, CancellationToken ct = default);

    Task<IReadOnlyList<Room>> GetAvailableRoomsAsync(DateOnly checkIn, DateOnly checkOut, CancellationToken ct = default);

    Task CancelBookingAsync(Guid bookingId, Guid guestId, CancellationToken ct = default);

    Task<IReadOnlyList<Booking>> GetBookingsForGuestAsync(Guid guestId, CancellationToken ct = default);
}
