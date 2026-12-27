
using DormHub.Api.Infrastructure;
using DormHub.Application.Dtos;
using DormHub.Application.Services;
using DormHub.Domain;
using DormHub.Domain.Common;
using DormHub.Domain.Entities;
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

    /// <summary>Paginated list of contracts (page starts at 1, max pageSize 100).</summary>
    [HttpGet("contracts/paged")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<PagedResult<ContractDto>>> ListPaged(
        [FromQuery] ContractStatus? status,
        [FromQuery] Guid? studentId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PaginationExtensions.DefaultPageSize,
        CancellationToken ct = default) =>
        Ok(await _contracts.ListPagedAsync(status, studentId, page, pageSize, ct));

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
    /// Staff cancels a contract created by mistake while it awaits staff confirmation.
    /// Frees the room bed immediately.
    /// </summary>
    [HttpPost("contracts/{id:guid}/staff-cancel")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<ContractDto>> StaffCancel(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)]
        RejectContractRequest? request,
        CancellationToken ct) =>
        Ok(await _contracts.CancelByStaffAsync(
            id,
            request?.Reason,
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

    /// <summary>Latest shared contract template used when rendering printable contracts.</summary>
    [HttpGet("contract-template")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<ContractTemplateDto>> GetTemplate(CancellationToken ct) =>
        Ok(await _contracts.GetTemplateAsync(ct));

    /// <summary>All saved versions of the shared contract template, newest first.</summary>
    [HttpGet("contract-template/versions")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<List<ContractTemplateDto>>> TemplateVersions(CancellationToken ct) =>
        Ok(await _contracts.ListTemplateVersionsAsync(ct));

    /// <summary>Save a new version of the shared contract template (Admin only).</summary>
    [HttpPut("contract-template")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ContractTemplateDto>> UpdateTemplate(
        UpdateContractTemplateRequest request,
        CancellationToken ct) =>
        Ok(await _contracts.UpdateTemplateAsync(request, User.UserId(), ct));

    /// <summary>Metadata of the signed contract file attached to a contract.</summary>
    [HttpGet("contracts/{id:guid}/file/meta")]
    [Authorize]
    public async Task<ActionResult<ContractFileDto>> FileMetadata(
        Guid id,
        CancellationToken ct) =>
        Ok(await _contracts.GetFileMetadataAsync(id, User.StudentId(), ct));

    /// <summary>Preview or download the signed contract file. Students may only access their own.</summary>
    [HttpGet("contracts/{id:guid}/file")]
    [Authorize]
    public async Task<IActionResult> DownloadFile(
        Guid id,
        [FromQuery] bool download = false,
        CancellationToken ct = default)
    {
        var (content, contentType, fileName) = await _contracts.GetFileAsync(id, User.StudentId(), ct);
        if (download)
            return File(content, contentType, fileName);

        Response.Headers.ContentDisposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline")
        {
            FileName = fileName,
            FileNameStar = fileName
        }.ToString();
        return File(content, contentType);
    }

    /// <summary>Upload or replace the signed PDF/image file for a contract (Admin only, max 10 MB).</summary>
    [HttpPost("contracts/{id:guid}/file")]
    [Authorize(Roles = "Admin")]
    [RequestSizeLimit(ContractFile.MaxSizeBytes + 1_048_576)]
    public async Task<ActionResult<ContractFileDto>> UploadFile(
        Guid id,
        IFormFile? file,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new BusinessRuleException("Vui lòng chọn tệp hợp đồng để tải lên.");
        if (file.Length > ContractFile.MaxSizeBytes)
            throw new BusinessRuleException($"Kích thước tệp hợp đồng không được vượt quá {ContractFile.MaxSizeBytes / (1024 * 1024)} MB.");

        await using var stream = new MemoryStream();
        await file.CopyToAsync(stream, ct);
        var saved = await _contracts.UploadFileAsync(
            id,
            file.FileName,
            file.ContentType,
            stream.ToArray(),
            User.UserId(),
            ct);
        return Ok(saved);
    }

    /// <summary>Delete the uploaded signed file attached to a contract (Admin only).</summary>
    [HttpDelete("contracts/{id:guid}/file")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> DeleteFile(
        Guid id,
        CancellationToken ct)
    {
        await _contracts.DeleteFileAsync(id, User.UserId(), ct);
        return NoContent();
    }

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
