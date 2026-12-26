using DormHub.Domain.Common;

namespace DormHub.Domain.Entities;

public class AppUser
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Username { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public UserRole Role { get; private set; }

    /// <summary>Set only when Role == Student.</summary>
    public Guid? StudentId { get; private set; }

    private AppUser() { }

    public AppUser(string username, string passwordHash, UserRole role, Guid? studentId = null)
    {
        if (string.IsNullOrWhiteSpace(username))
            throw new BusinessRuleException("Tên đăng nhập là bắt buộc.");
        if (role == UserRole.Student && studentId is null)
            throw new BusinessRuleException("Tài khoản sinh viên phải được liên kết với một sinh viên.");

        Username = username.Trim();
        PasswordHash = passwordHash;
        Role = role;
        StudentId = studentId;
    }
}
