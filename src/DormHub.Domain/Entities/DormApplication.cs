using DormHub.Domain.Common;

namespace DormHub.Domain.Entities;

/// <summary>
/// A student's request to live in the dormitory for a period.
/// It starts as Pending and moves exactly once to Approved, Rejected or Cancelled.
/// </summary>
public class DormApplication
{
    public const int MaxNoteLength = 500;
    public const int MaxRoomTypeLength = 50;
    public const int MinRejectReasonLength = 5;
    public const int MaxRejectReasonLength = 300;

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid StudentId { get; private set; }
    public Student? Student { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }
    public string? PreferredRoomType { get; private set; }
    public string? Note { get; private set; }
    public ApplicationStatus Status { get; private set; } = ApplicationStatus.Pending;
    public string? RejectReason { get; private set; }
    public DateTime SubmittedAtUtc { get; private set; }
    public DateTime? ReviewedAtUtc { get; private set; }

    /// <summary>Account id of the manager who approved or rejected the application.</summary>
    public Guid? ReviewedBy { get; private set; }

    private DormApplication() { }

    public static DormApplication Submit(Guid studentId, DateOnly start, DateOnly end,
        string? preferredRoomType, string? note, DateOnly today, DateTime submittedAtUtc)
    {
        if (start < today)
            throw new BusinessRuleException("Application start date cannot be in the past.");
        if (end.DayNumber - start.DayNumber < Contract.MinimumDurationDays)
            throw new BusinessRuleException(
                $"Application must cover at least {Contract.MinimumDurationDays} days.");

        return new DormApplication
        {
            StudentId = studentId,
            StartDate = start,
            EndDate = end,
            PreferredRoomType = CleanOptional(preferredRoomType, MaxRoomTypeLength, "Preferred room type"),
            Note = CleanOptional(note, MaxNoteLength, "Note"),
            SubmittedAtUtc = submittedAtUtc
        };
    }

    public void Approve(Guid reviewerId, DateTime utcNow)
    {
        EnsurePending("approved");
        Status = ApplicationStatus.Approved;
        ReviewedBy = reviewerId;
        ReviewedAtUtc = utcNow;
    }

    public void Reject(Guid reviewerId, string reason, DateTime utcNow)
    {
        EnsurePending("rejected");
        var cleaned = reason?.Trim() ?? string.Empty;
        if (cleaned.Length is < MinRejectReasonLength or > MaxRejectReasonLength)
            throw new BusinessRuleException(
                $"Reject reason must be {MinRejectReasonLength} to {MaxRejectReasonLength} characters.");

        Status = ApplicationStatus.Rejected;
        RejectReason = cleaned;
        ReviewedBy = reviewerId;
        ReviewedAtUtc = utcNow;
    }

    public void Cancel()
    {
        EnsurePending("cancelled");
        Status = ApplicationStatus.Cancelled;
    }

    /// <summary>Business rule: an application is processed only once.</summary>
    public void EnsurePending(string action)
    {
        if (Status != ApplicationStatus.Pending)
            throw new BusinessRuleException(
                $"Only a pending application can be {action}; this one is {Status}.");
    }

    private static string? CleanOptional(string? value, int maxLength, string field)
    {
        var cleaned = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (cleaned?.Length > maxLength)
            throw new BusinessRuleException($"{field} cannot exceed {maxLength} characters.");
        return cleaned;
    }
}
