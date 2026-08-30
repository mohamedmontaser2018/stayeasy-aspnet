namespace StayEasy.Api.Dtos;

public record RoomResponse(int Id, string RoomNumber, string RoomType, decimal NightlyRate);
public record AvailabilityRequest(int RoomId, DateOnly CheckIn, DateOnly CheckOut);
public record AvailabilityResponse(bool Available);
