namespace StayEasy.Core.Exceptions;

/// <summary>
/// Thrown when a requested booking's date range overlaps an existing, confirmed
/// booking for the same room. Mapped to HTTP 409 Conflict at the API boundary.
/// </summary>
public class BookingConflictException : Exception
{
    public int RoomId { get; }
    public DateOnly CheckIn { get; }
    public DateOnly CheckOut { get; }

    public BookingConflictException(int roomId, DateOnly checkIn, DateOnly checkOut)
        : base($"Room {roomId} is already booked for some part of {checkIn:yyyy-MM-dd} to {checkOut:yyyy-MM-dd}.")
    {
        RoomId = roomId;
        CheckIn = checkIn;
        CheckOut = checkOut;
    }
}
