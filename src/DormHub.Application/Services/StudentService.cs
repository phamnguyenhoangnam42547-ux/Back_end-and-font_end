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

    public StudentService(IAppDbContext db, IPasswordHasher hasher)
    {
        _db = db;
        _hasher = hasher;
    }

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
        var query = _db.Students.AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(x => x.StudentCode.ToLower().Contains(s) || x.FullName.ToLower().Contains(s));
        }
        var students = await query.OrderBy(x => x.StudentCode).ToListAsync(ct);
        return students.Select(ToDto).ToList();
    }

    public async Task<StudentDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy sinh viên.");
        return ToDto(student);
    }

    public async Task<StudentDto> GetByCodeAsync(string code, CancellationToken ct = default)
    {
        var trimmed = code.Trim();
        var student = await _db.Students.FirstOrDefaultAsync(s => s.StudentCode == trimmed, ct)
            ?? throw new NotFoundException("Không tìm thấy sinh viên.");
        return ToDto(student);
    }

    public async Task<StudentDto> UpdateAsync(Guid id, UpdateStudentRequest request, CancellationToken ct = default)
    {
        var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy sinh viên.");

        student.Update(request.FullName, request.Email, request.Phone);
        await _db.SaveChangesAsync(ct);
        return ToDto(student);
    }

    private static StudentDto ToDto(Student s) => new(s.Id, s.StudentCode, s.FullName, s.Email, s.Phone);
}
