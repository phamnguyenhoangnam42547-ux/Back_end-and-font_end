using DormHub.Api.Infrastructure;
using DormHub.Application.Dtos;
using DormHub.Application.Services;
using DormHub.Domain;
using DormHub.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DormHub.Api.Controllers;

[ApiController]
[Route("api/applications")]
public class ApplicationsController : ControllerBase
{
    private readonly ApplicationService _applications;
    public ApplicationsController(ApplicationService applications) => _applications = applications;

    /// <summary>Submit a dormitory application. Rejected when a pending application or an active contract exists.</summary>
    [HttpPost]
    [Authorize(Roles = "Student")]
    public async Task<ActionResult<ApplicationDto>> Submit(SubmitApplicationRequest request, CancellationToken ct)
    {
        var application = await _applications.SubmitAsync(CurrentStudentId(), request, ct);
        return CreatedAtAction(nameof(Get), new { id = application.Id }, application);
    }

    /// <summary>The signed-in student's own applications.</summary>
    [HttpGet("me")]
    [Authorize(Roles = "Student")]
    public async Task<ActionResult<List<ApplicationDto>>> Mine(CancellationToken ct) =>
        Ok(await _applications.ListAsync(null, CurrentStudentId(), ct));

    /// <summary>Cancel your own application while it is still pending.</summary>
    [HttpPost("{id:guid}/cancel")]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        await _applications.CancelAsync(id, CurrentStudentId(), ct);
        return NoContent();
    }

    [HttpGet]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<List<ApplicationDto>>> List([FromQuery] ApplicationStatus? status,
        [FromQuery] Guid? studentId, CancellationToken ct) =>
        Ok(await _applications.ListAsync(status, studentId, ct));

    /// <summary>Paginated list of dormitory applications (page starts at 1, max pageSize 100).</summary>
    [HttpGet("paged")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<PagedResult<ApplicationDto>>> ListPaged(
        [FromQuery] ApplicationStatus? status,
        [FromQuery] Guid? studentId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PaginationExtensions.DefaultPageSize,
        CancellationToken ct = default) =>
        Ok(await _applications.ListPagedAsync(status, studentId, page, pageSize, ct));

    /// <summary>Application details. Students may only view their own.</summary>
    [HttpGet("{id:guid}")]
    [Authorize]
    public async Task<ActionResult<ApplicationDto>> Get(Guid id, CancellationToken ct) =>
        Ok(await _applications.GetAsync(id, User.StudentId(), ct));

    /// <summary>Approve a pending application: assigns the room and creates the contract.</summary>
    [HttpPost("{id:guid}/approve")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<ContractDto>> Approve(Guid id, ApproveApplicationRequest request, CancellationToken ct)
    {
        var contract = await _applications.ApproveAsync(id, User.UserId(), request.RoomId!.Value, ct);
        return CreatedAtAction(nameof(ContractsController.Get), "Contracts", new { id = contract.Id }, contract);
    }

    /// <summary>Reject a pending application. A reason is required.</summary>
    [HttpPost("{id:guid}/reject")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<ApplicationDto>> Reject(Guid id, RejectApplicationRequest request, CancellationToken ct) =>
        Ok(await _applications.RejectAsync(id, User.UserId(), request.Reason, ct));

    private Guid CurrentStudentId() =>
        User.StudentId() ?? throw new ForbiddenException("Tài khoản này chưa được liên kết với sinh viên.");
}
