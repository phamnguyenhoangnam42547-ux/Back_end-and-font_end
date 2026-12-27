using DormHub.Api.Infrastructure;
using DormHub.Application.Dtos;
using DormHub.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DormHub.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize(Roles = "Admin,Manager")]
public class RoomsController : ControllerBase
{
    private readonly RoomService _rooms;
    public RoomsController(RoomService rooms) => _rooms = rooms;

    [HttpGet("buildings")]
    public async Task<ActionResult<List<BuildingDto>>> ListBuildings(CancellationToken ct) =>
        Ok(await _rooms.ListBuildingsAsync(ct));

    [HttpPost("buildings")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<BuildingDto>> CreateBuilding(CreateBuildingRequest request, CancellationToken ct) =>
        Ok(await _rooms.CreateBuildingAsync(request, ct));

    [HttpPut("buildings/{id:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<BuildingDto>> UpdateBuilding(Guid id, UpdateBuildingRequest request, CancellationToken ct) =>
        Ok(await _rooms.UpdateBuildingAsync(id, request, ct));

    /// <summary>List rooms with live occupancy; set onlyWithVacancy=true to see rooms that can still take residents.</summary>
    [HttpGet("rooms")]
    public async Task<ActionResult<List<RoomDto>>> List([FromQuery] bool onlyWithVacancy, [FromQuery] Guid? buildingId,
        CancellationToken ct) => Ok(await _rooms.ListAsync(onlyWithVacancy, buildingId, ct));

    /// <summary>Paginated list of rooms (page starts at 1, max pageSize 100).</summary>
    [HttpGet("rooms/paged")]
    public async Task<ActionResult<PagedResult<RoomDto>>> ListPaged(
        [FromQuery] bool onlyWithVacancy = false,
        [FromQuery] Guid? buildingId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PaginationExtensions.DefaultPageSize,
        CancellationToken ct = default) =>
        Ok(await _rooms.ListPagedAsync(onlyWithVacancy, buildingId, page, pageSize, ct));

    [HttpGet("rooms/{id:guid}")]
    public async Task<ActionResult<RoomDto>> Get(Guid id, CancellationToken ct) =>
        Ok(await _rooms.GetAsync(id, ct));

    [HttpPost("rooms")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<RoomDto>> Create(CreateRoomRequest request, CancellationToken ct)
    {
        var room = await _rooms.CreateRoomAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = room.Id }, room);
    }

    [HttpPatch("rooms/{id:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<RoomDto>> Update(Guid id, UpdateRoomRequest request, CancellationToken ct) =>
        Ok(await _rooms.UpdateAsync(id, request, ct));

    /// <summary>List students currently residing in a room.</summary>
    [HttpGet("rooms/{id:guid}/residents")]
    public async Task<ActionResult<List<RoomResidentDto>>> Residents(Guid id, CancellationToken ct) =>
        Ok(await _rooms.ListResidentsAsync(id, ct));

    /// <summary>Transfer a student with an active contract to another available room.</summary>
    [HttpPost("rooms/transfer")]
    public async Task<ActionResult<ContractDto>> Transfer(TransferRoomRequest request, CancellationToken ct) =>
        Ok(await _rooms.TransferRoomAsync(request, ct, User.UserId()));
}
