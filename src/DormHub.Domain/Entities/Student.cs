using DormHub.Domain.Common;

namespace DormHub.Domain.Entities;

public class Student
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string StudentCode { get; private set; } = string.Empty;
    public string FullName { get; private set; } = string.Empty;
    public string? Email { get; private set; }
    public string? Phone { get; private set; }

    private Student() { }

    public Student(string studentCode, string fullName, string? email, string? phone)
    {
        if (string.IsNullOrWhiteSpace(studentCode))
            throw new BusinessRuleException("Student code is required.");

        StudentCode = studentCode.Trim();
        Update(fullName, email, phone);
    }

    public void Update(string fullName, string? email, string? phone)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            throw new BusinessRuleException("Full name is required.");

        FullName = fullName.Trim();
        Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
    }
}
