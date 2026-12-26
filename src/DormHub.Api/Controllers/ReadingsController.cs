using DormHub.Application.Dtos;
using DormHub.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DormHub.Api.Controllers;

[ApiController]
[Route("api/readings")]
[Authorize(Roles = "Admin,Manager")]
public class ReadingsController : ControllerBase
{
    private readonly BillingService _billing;
    public ReadingsController(BillingService billing) => _billing = billing;

    /// <summary>Electricity and water meter readings, newest first. Filter by room and/or year.</summary>
    [HttpGet]
    public async Task<ActionResult<List<UtilityReadingDto>>> List([FromQuery] Guid? roomId, [FromQuery] int? year,
        CancellationToken ct) =>
        Ok(await _billing.ListReadingsAsync(roomId, year, ct));

    /// <summary>Record the electricity and water meter readings of a room for a month.</summary>
    [HttpPost]
    public async Task<ActionResult<UtilityReadingDto>> Record(RecordReadingRequest request, CancellationToken ct) =>
        Ok(await _billing.RecordReadingAsync(request, ct));

    /// <summary>Delete the latest un-invoiced meter reading of a room (Admin/Manager).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _billing.DeleteReadingAsync(id, ct);
        return NoContent();
    }
}
