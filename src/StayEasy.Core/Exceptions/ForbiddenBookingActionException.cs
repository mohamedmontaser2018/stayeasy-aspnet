namespace StayEasy.Core.Exceptions;

public class ForbiddenBookingActionException : Exception
{
    public ForbiddenBookingActionException(string message) : base(message) { }
}
