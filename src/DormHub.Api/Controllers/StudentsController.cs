using DormHub.Application.Dtos;
using DormHub.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DormHub.Api.Controllers;

[ApiController]
[Route("api/students")]
[Authorize(Roles = "Admin,Manager")]
public class StudentsController : ControllerBase
{
    private readonly StudentService _students;
    public StudentsController(StudentService students) => _students = students;

    /// <summary>Register a student and create the student's login (username = student code).</summary>
    [HttpPost]
    public async Task<ActionResult<StudentDto>> Create(CreateStudentRequest request, CancellationToken ct)
    {
        var student = await _students.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = student.Id }, student);
    }

    [HttpGet]
    public async Task<ActionResult<List<StudentDto>>> List([FromQuery] string? search, CancellationToken ct) =>
        Ok(await _students.ListAsync(search, ct));

    /// <summary>Paginated list of students (page starts at 1, max pageSize 100).</summary>
    [HttpGet("paged")]
    public async Task<ActionResult<PagedResult<StudentDto>>> ListPaged(
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PaginationExtensions.DefaultPageSize,
        CancellationToken ct = default) =>
        Ok(await _students.ListPagedAsync(search, page, pageSize, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<StudentDto>> Get(Guid id, CancellationToken ct) =>
        Ok(await _students.GetAsync(id, ct));

    /// <summary>Update a student's profile details (full name, email, phone).</summary>
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<StudentDto>> Update(Guid id, UpdateStudentRequest request, CancellationToken ct) =>
        Ok(await _students.UpdateAsync(id, request, ct));
}
