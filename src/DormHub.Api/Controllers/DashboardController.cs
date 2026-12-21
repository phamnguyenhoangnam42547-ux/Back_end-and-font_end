using DormHub.Application.Dtos;
using DormHub.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DormHub.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
[Authorize(Roles = "Admin,Manager")]
public class DashboardController : ControllerBase
{
    private readonly DashboardService _dashboard;
    public DashboardController(DashboardService dashboard) => _dashboard = dashboard;

    /// <summary>Vacant rooms, residents, revenue and unpaid invoices, plus billed/collected money per month of a year.</summary>
    [HttpGet]
    public async Task<ActionResult<DashboardDto>> Get([FromQuery] int? year, CancellationToken ct) =>
        Ok(await _dashboard.GetAsync(year, ct));
}
