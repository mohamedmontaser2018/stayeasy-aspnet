namespace StayEasy.Core.Exceptions;

public class BookingNotFoundException : Exception
{
    public BookingNotFoundException(Guid bookingId) : base($"Booking {bookingId} was not found.") { }
}
