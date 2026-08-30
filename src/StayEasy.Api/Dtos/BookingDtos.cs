namespace StayEasy.Api.Dtos;

public record CreateBookingRequest(int RoomId, DateOnly CheckIn, DateOnly CheckOut);

public record BookingResponse(
    Guid Id,
    int RoomId,
    string? RoomNumber,
    DateOnly CheckIn,
    DateOnly CheckOut,
    string Status,
    DateTime CreatedAtUtc);
