namespace StayEasy.Core.Entities;

public class Room
{
    public int Id { get; set; }
    public required string RoomNumber { get; set; }
    public required string RoomType { get; set; }
    public decimal NightlyRate { get; set; }

    public ICollection<Booking> Bookings { get; set; } = new List<Booking>();
}
