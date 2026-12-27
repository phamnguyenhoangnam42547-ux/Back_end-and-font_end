using DormHub.Application.Abstractions;
using DormHub.Application.Dtos;
using DormHub.Domain;
using DormHub.Domain.Common;
using DormHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DormHub.Application.Services;

public class StudentService
{
    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IClock? _clock;

    public StudentService(IAppDbContext db, IPasswordHasher hasher, IClock? clock = null)
    {
        _db = db;
        _hasher = hasher;
        _clock = clock;
    }

    private DateOnly Today => _clock?.Today ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

    public async Task<StudentDto> CreateAsync(CreateStudentRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 6)
            throw new BusinessRuleException("Mật khẩu phải có ít nhất 6 ký tự.");

        var code = request.StudentCode?.Trim() ?? string.Empty;
        if (await _db.Students.AnyAsync(s => s.StudentCode == code, ct))
            throw new BusinessRuleException($"Mã sinh viên {code} đã tồn tại.");
        if (await _db.Users.AnyAsync(u => u.Username == code, ct))
            throw new BusinessRuleException($"Tên đăng nhập {code} đã tồn tại.");

        var student = new Student(code, request.FullName, request.Email, request.Phone);
        var account = new AppUser(student.StudentCode, _hasher.Hash(request.Password), UserRole.Student, student.Id);

        _db.Students.Add(student);
        _db.Users.Add(account);
        await _db.SaveChangesAsync(ct);
        return ToDto(student);
    }

    public async Task<List<StudentDto>> ListAsync(string? search, CancellationToken ct = default)
    {
        var query = BuildListQuery(search);
        var students = await query.OrderBy(x => x.StudentCode).ToListAsync(ct);
        return await AttachRoomsAsync(students, ct);
    }

    public async Task<PagedResult<StudentDto>> ListPagedAsync(
        string? search,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var paged = await BuildListQuery(search)
            .OrderBy(x => x.StudentCode)
            .ToPagedResultAsync(page, pageSize, ct);
        var items = await AttachRoomsAsync(paged.Items, ct);
        return new PagedResult<StudentDto>(items, paged.Page, paged.PageSize, paged.TotalCount, paged.TotalPages);
    }

    private IQueryable<Student> BuildListQuery(string? search)
    {
        var query = _db.Students.AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(x => x.StudentCode.ToLower().Contains(s) || x.FullName.ToLower().Contains(s));
        }
        return query;
    }

    public async Task<StudentDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy sinh viên.");
        return (await AttachRoomsAsync(new[] { student }, ct))[0];
    }

    public async Task<StudentDto> GetByCodeAsync(string code, CancellationToken ct = default)
    {
        var trimmed = code.Trim();
        var student = await _db.Students.FirstOrDefaultAsync(s => s.StudentCode == trimmed, ct)
            ?? throw new NotFoundException("Không tìm thấy sinh viên.");
        return (await AttachRoomsAsync(new[] { student }, ct))[0];
    }

    public async Task<StudentDto> UpdateAsync(Guid id, UpdateStudentRequest request, CancellationToken ct = default)
    {
        var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy sinh viên.");

        student.Update(request.FullName, request.Email, request.Phone);
        await _db.SaveChangesAsync(ct);
        return (await AttachRoomsAsync(new[] { student }, ct))[0];
    }

    private async Task<List<StudentDto>> AttachRoomsAsync(IReadOnlyCollection<Student> students, CancellationToken ct)
    {
        if (students.Count == 0)
            return new List<StudentDto>();

        var today = Today;
        var ids = students.Select(s => s.Id).ToList();

        var roomsByStudent = (await _db.Contracts
            .Where(c => ids.Contains(c.StudentId)
                        && (c.Status == ContractStatus.Active
                            || c.Status == ContractStatus.PendingStaffConfirmation
                            || c.Status == ContractStatus.PendingStudentConfirmation)
                        && c.EndDate >= today)
            .Select(c => new
            {
                c.StudentId,
                Building = c.Room!.Building!.Name,
                RoomNumber = c.Room.Number,
                c.Status,
                c.StartDate
            })
            .ToListAsync(ct))
            .GroupBy(x => x.StudentId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(x => x.Status == ContractStatus.Active)
                      .ThenByDescending(x => x.StartDate)
                      .First());

        return students.Select(s =>
        {
            if (roomsByStudent.TryGetValue(s.Id, out var room))
            {
                return new StudentDto(s.Id, s.StudentCode, s.FullName, s.Email, s.Phone)
                {
                    Building = room.Building,
                    RoomNumber = room.RoomNumber,
                    ContractStatus = room.Status
                };
            }
            return ToDto(s);
        }).ToList();
    }

    private static StudentDto ToDto(Student s) => new(s.Id, s.StudentCode, s.FullName, s.Email, s.Phone);
}
