using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StayEasy.Api.Dtos;
using StayEasy.Core.Exceptions;
using StayEasy.Core.Interfaces;
using StayEasy.Infrastructure.Data;

namespace StayEasy.Api.Controllers;

[ApiController]
[Route("api/rooms")]
public class RoomsController : ControllerBase
{
    private readonly StayEasyDbContext _db;
    private readonly IBookingService _bookingService;

    public RoomsController(StayEasyDbContext db, IBookingService bookingService)
    {
        _db = db;
        _bookingService = bookingService;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<RoomResponse>>> GetAll(CancellationToken ct)
    {
        var rooms = await _db.Rooms.AsNoTracking().OrderBy(r => r.RoomNumber).ToListAsync(ct);
        return Ok(rooms.Select(r => new RoomResponse(r.Id, r.RoomNumber, r.RoomType, r.NightlyRate)));
    }

    [HttpGet("available")]
    public async Task<ActionResult<IEnumerable<RoomResponse>>> GetAvailable([FromQuery] DateOnly checkIn, [FromQuery] DateOnly checkOut, CancellationToken ct)
    {
        try
        {
            var rooms = await _bookingService.GetAvailableRoomsAsync(checkIn, checkOut, ct);
            return Ok(rooms.Select(r => new RoomResponse(r.Id, r.RoomNumber, r.RoomType, r.NightlyRate)));
        }
        catch (InvalidBookingRangeException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("{roomId:int}/availability")]
    public async Task<ActionResult<AvailabilityResponse>> CheckAvailability(int roomId, [FromQuery] DateOnly checkIn, [FromQuery] DateOnly checkOut, CancellationToken ct)
    {
        try
        {
            var available = await _bookingService.IsRoomAvailableAsync(roomId, checkIn, checkOut, ct);
            return Ok(new AvailabilityResponse(available));
        }
        catch (InvalidBookingRangeException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}
