using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StayEasy.Api.Dtos;
using StayEasy.Core.Exceptions;
using StayEasy.Core.Interfaces;

namespace StayEasy.Api.Controllers;

[ApiController]
[Route("api/bookings")]
[Authorize]
public class BookingsController : ControllerBase
{
    private readonly IBookingService _bookingService;

    public BookingsController(IBookingService bookingService)
    {
        _bookingService = bookingService;
    }

    private Guid CurrentUserId =>
        Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub")!);

    [HttpPost]
    public async Task<ActionResult<BookingResponse>> Create(CreateBookingRequest request, CancellationToken ct)
    {
        try
        {
            var booking = await _bookingService.CreateBookingAsync(request.RoomId, CurrentUserId, request.CheckIn, request.CheckOut, ct);
            return Ok(new BookingResponse(booking.Id, booking.RoomId, null, booking.CheckIn, booking.CheckOut, booking.Status.ToString(), booking.CreatedAtUtc));
        }
        catch (BookingConflictException ex)
        {
            return Conflict(new { error = ex.Message });
        }
        catch (RoomNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (InvalidBookingRangeException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("mine")]
    public async Task<ActionResult<IEnumerable<BookingResponse>>> GetMine(CancellationToken ct)
    {
        var bookings = await _bookingService.GetBookingsForGuestAsync(CurrentUserId, ct);
        return Ok(bookings.Select(b => new BookingResponse(
            b.Id, b.RoomId, b.Room?.RoomNumber, b.CheckIn, b.CheckOut, b.Status.ToString(), b.CreatedAtUtc)));
    }

    [HttpPost("{bookingId:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid bookingId, CancellationToken ct)
    {
        try
        {
            await _bookingService.CancelBookingAsync(bookingId, CurrentUserId, ct);
            return NoContent();
        }
        catch (BookingNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (ForbiddenBookingActionException ex)
        {
            return Forbid(ex.Message);
        }
    }
}
