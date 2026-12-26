
using DormHub.Api.Infrastructure;
using DormHub.Application.Dtos;
using DormHub.Application.Services;
using DormHub.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace DormHub.Api.Controllers;

[ApiController]
[Route("api")]
public class ContractsController : ControllerBase
{
    private readonly ContractService _contracts;

    public ContractsController(ContractService contracts)
    {
        _contracts = contracts;
    }

    /// <summary>
    /// Assign a student to a room (creates a pending contract).
    /// Rejects full rooms and students who already hold another contract.
    /// </summary>
    [HttpPost("contracts")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<ContractDto>> Create(
        CreateContractRequest request,
        CancellationToken ct)
    {
        var contract = await _contracts.CreateAsync(
            request,
            ct,
            actorId: User.UserId());

        return CreatedAtAction(nameof(Get), new { id = contract.Id }, contract);
    }

    [HttpGet("contracts")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<List<ContractDto>>> List(
        [FromQuery] ContractStatus? status,
        [FromQuery] Guid? studentId,
        CancellationToken ct) =>
        Ok(await _contracts.ListAsync(status, studentId, ct));

    [HttpGet("contracts/{id:guid}")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<ContractDto>> Get(
        Guid id,
        CancellationToken ct) =>
        Ok(await _contracts.GetAsync(id, ct));

    /// <summary>
    /// Staff confirms a contract created for a student.
    /// Only Admin and Manager can perform this action.
    /// </summary>
    [HttpPost("contracts/{id:guid}/staff-confirm")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<ContractDto>> StaffConfirm(
        Guid id,
        CancellationToken ct) =>
        Ok(await _contracts.ConfirmByStaffAsync(
            id,
            ct,
            User.UserId()));

    /// <summary>
    /// Student confirms their own contract.
    /// </summary>
    [HttpPost("contracts/{id:guid}/student-confirm")]
    [Authorize(Roles = "Student")]
    public async Task<ActionResult<ContractDto>> StudentConfirm(
        Guid id,
        CancellationToken ct) =>
        Ok(await _contracts.ConfirmByStudentAsync(
            id,
            User.StudentId() ?? Guid.Empty,
            ct,
            User.UserId()));

    /// <summary>
    /// Student rejects their own contract.
    /// </summary>
    [HttpPost("contracts/{id:guid}/student-reject")]
    [Authorize(Roles = "Student")]
    public async Task<ActionResult<ContractDto>> StudentReject(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)]
        RejectContractRequest? request,
        CancellationToken ct) =>
        Ok(await _contracts.RejectByStudentAsync(
            id,
            User.StudentId() ?? Guid.Empty,
            request?.Reason,
            ct,
            User.UserId()));

    /// <summary>Data of the printable contract. Students may only open their own.</summary>
    [HttpGet("contracts/{id:guid}/document")]
    [Authorize]
    public async Task<ActionResult<ContractDocumentDto>> Document(
        Guid id,
        CancellationToken ct) =>
        Ok(await _contracts.GetDocumentAsync(id, User.StudentId(), ct));

    /// <summary>Who created, confirmed, renewed or terminated the contract and when.</summary>
    [HttpGet("contracts/{id:guid}/history")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<List<ContractHistoryDto>>> History(
        Guid id,
        CancellationToken ct) =>
        Ok(await _contracts.GetHistoryAsync(id, ct));

    /// <summary>End a contract early. Rejected while the student has unpaid invoices.</summary>
    [HttpPost("contracts/{id:guid}/terminate")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<ContractDto>> Terminate(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)]
        TerminateContractRequest? request,
        CancellationToken ct) =>
        Ok(await _contracts.TerminateAsync(
            id,
            request?.Reason,
            ct,
            User.UserId()));

    /// <summary>Extend an active contract to a later end date.</summary>
    [HttpPost("contracts/{id:guid}/renew")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<ContractDto>> Renew(
        Guid id,
        RenewContractRequest request,
        CancellationToken ct) =>
        Ok(await _contracts.RenewAsync(
            id,
            request,
            ct,
            User.UserId()));

    /// <summary>Signed QR token for the gate. Students may only request their own contract.</summary>
    [HttpGet("contracts/{id:guid}/qr-token")]
    [Authorize]
    public async Task<ActionResult<QrTokenDto>> QrToken(
        Guid id,
        CancellationToken ct) =>
        Ok(await _contracts.GetQrTokenAsync(id, User.StudentId(), ct));

    /// <summary>QR code image (PNG). The code expires with the contract.</summary>
    [HttpGet("contracts/{id:guid}/qr")]
    [Authorize]
    public async Task<IActionResult> QrImage(
        Guid id,
        CancellationToken ct) =>
        File(
            await _contracts.GetQrPngAsync(id, User.StudentId(), ct),
            "image/png");

    /// <summary>The signed-in student's own contracts.</summary>
    [HttpGet("me/contracts")]
    [Authorize(Roles = "Student")]
    public async Task<ActionResult<List<ContractDto>>> Mine(
        CancellationToken ct) =>
        Ok(await _contracts.ListAsync(null, User.StudentId(), ct));
}
