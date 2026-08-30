namespace StayEasy.Core.Exceptions;

public class InvalidBookingRangeException : Exception
{
    public InvalidBookingRangeException(string message) : base(message) { }
}
