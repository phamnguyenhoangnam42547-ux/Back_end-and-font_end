using DormHub.Domain;
using DormHub.Domain.Common;
using DormHub.Domain.Entities;

namespace DormHub.Tests;

public class DormApplicationTests
{
    private static readonly DateOnly Today = new(2026, 11, 14);
    private static readonly DateTime Now = new(2026, 11, 14, 3, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Reviewer = Guid.NewGuid();

    private static DormApplication NewApplication(string? roomType = null, string? note = null) =>
        DormApplication.Submit(Guid.NewGuid(), Today, StayTerm.OneSemester, roomType, note, Today, Now);

    [Fact]
    public void Submit_ValidRequest_IsPendingAndTrimsText()
    {
        var app = NewApplication("  4 people ", "   ");

        Assert.Equal(ApplicationStatus.Pending, app.Status);
        Assert.Equal("4 people", app.PreferredRoomType);
        Assert.Null(app.Note);
        Assert.Equal(Now, app.SubmittedAtUtc);
    }

    [Fact]
    public void Submit_StartInPast_Throws() =>
        Assert.Throws<BusinessRuleException>(() => DormApplication.Submit(
            Guid.NewGuid(), Today.AddDays(-1), StayTerm.OneSemester, null, null, Today, Now));

    [Theory]
    [InlineData(StayTerm.OneSemester, 5)]
    [InlineData(StayTerm.SchoolYear, 10)]
    public void Submit_Term_SetsEndDate(StayTerm term, int months)
    {
        var app = DormApplication.Submit(Guid.NewGuid(), Today, term, null, null, Today, Now);
        Assert.Equal(Today.AddMonths(months), app.EndDate);
    }

    [Fact]
    public void Submit_UnknownTerm_Throws() =>
        Assert.Throws<BusinessRuleException>(() => DormApplication.Submit(
            Guid.NewGuid(), Today, (StayTerm)3, null, null, Today, Now));

    [Fact]
    public void Submit_NoteTooLong_Throws() =>
        Assert.Throws<BusinessRuleException>(() =>
            NewApplication(note: new string('x', DormApplication.MaxNoteLength + 1)));

    [Fact]
    public void Approve_PendingApplication_RecordsReviewer()
    {
        var app = NewApplication();
        app.Approve(Reviewer, Now);

        Assert.Equal(ApplicationStatus.Approved, app.Status);
        Assert.Equal(Reviewer, app.ReviewedBy);
        Assert.Equal(Now, app.ReviewedAtUtc);
    }

    [Fact]
    public void Reject_PendingApplication_KeepsReason()
    {
        var app = NewApplication();
        app.Reject(Reviewer, " Missing documents ", Now);

        Assert.Equal(ApplicationStatus.Rejected, app.Status);
        Assert.Equal("Missing documents", app.RejectReason);
        Assert.Equal(Reviewer, app.ReviewedBy);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  no  ")]
    public void Reject_ReasonTooShort_ThrowsAndStaysPending(string reason)
    {
        var app = NewApplication();
        Assert.Throws<BusinessRuleException>(() => app.Reject(Reviewer, reason, Now));
        Assert.Equal(ApplicationStatus.Pending, app.Status);
    }

    [Theory]
    [InlineData(ApplicationStatus.Approved)]
    [InlineData(ApplicationStatus.Rejected)]
    [InlineData(ApplicationStatus.Cancelled)]
    public void ProcessedApplication_CannotChangeAgain(ApplicationStatus final)
    {
        var app = NewApplication();
        if (final == ApplicationStatus.Approved) app.Approve(Reviewer, Now);
        else if (final == ApplicationStatus.Rejected) app.Reject(Reviewer, "Missing documents", Now);
        else app.Cancel();

        Assert.Throws<BusinessRuleException>(() => app.Approve(Reviewer, Now));
        Assert.Throws<BusinessRuleException>(() => app.Reject(Reviewer, "Another reason", Now));
        Assert.Throws<BusinessRuleException>(() => app.Cancel());
        Assert.Equal(final, app.Status);
    }
}
