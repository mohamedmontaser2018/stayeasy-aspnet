namespace StayEasy.Core.Entities;

public class Booking
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int RoomId { get; set; }
    public Room? Room { get; set; }
    public Guid GuestId { get; set; }
    public User? Guest { get; set; }
    public DateOnly CheckIn { get; set; }
    public DateOnly CheckOut { get; set; }
    public BookingStatus Status { get; set; } = BookingStatus.Confirmed;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
