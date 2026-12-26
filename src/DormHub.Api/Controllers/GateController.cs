using DormHub.Api.Infrastructure;
using DormHub.Application.Dtos;
using DormHub.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DormHub.Api.Controllers;

[ApiController]
[Route("api/gate")]
public class GateController : ControllerBase
{
    private readonly GateService _gate;
    public GateController(GateService gate) => _gate = gate;

    /// <summary>Scan a QR token at the gate. Always returns 200 with Granted true/false; every scan is logged.</summary>
    [HttpPost("scan")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<GateScanResult>> Scan(GateScanRequest request, CancellationToken ct) =>
        Ok(await _gate.ScanAsync(request, ct));

    /// <summary>Gate history, newest first. Filter by result, date range (yyyy-MM-dd, Vietnam time) and student code.</summary>
    [HttpGet("logs")]
    [Authorize(Roles = "Admin,Manager")]
    public async Task<ActionResult<List<GateLogDto>>> Logs([FromQuery] int take = 50, [FromQuery] bool? granted = null,
        [FromQuery(Name = "from")] DateOnly? fromDate = null, [FromQuery(Name = "to")] DateOnly? toDate = null,
        [FromQuery] string? studentCode = null, CancellationToken ct = default) =>
        Ok(await _gate.SearchLogsAsync(granted, fromDate, toDate, studentCode, take, ct));

    /// <summary>Get QR access code metadata for a contract (students may only query their own).</summary>
    [HttpGet("qr/{contractId:guid}")]
    [Authorize]
    public async Task<ActionResult<GateAccessCodeDto>> GetQr(Guid contractId, CancellationToken ct) =>
        Ok(await _gate.GetAccessCodeAsync(contractId, User.StudentId(), ct));

    /// <summary>Get the signed-in student's active gate QR access code and contract info.</summary>
    [HttpGet("/api/me/qr")]
    [Authorize(Roles = "Student")]
    public async Task<ActionResult<GateAccessCodeDto>> MyQr(CancellationToken ct)
    {
        var studentId = User.StudentId() ?? throw new DormHub.Domain.Common.ForbiddenException("Yêu cầu tài khoản sinh viên.");
        return Ok(await _gate.GetMyAccessCodeAsync(studentId, ct));
    }
}
