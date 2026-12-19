using DormHub.Application.Dtos;
using DormHub.Domain;
using DormHub.Domain.Common;

namespace DormHub.Tests;

public class ApplicationServiceTests
{
    private readonly TestFixture _f = new();

    private Task<ApplicationDto> SubmitAsync(Guid studentId) =>
        _f.Applications.SubmitAsync(studentId,
            new SubmitApplicationRequest(_f.Today, _f.Today.AddMonths(5), "4 people", null));

    [Fact]
    public async Task Submit_NewStudent_CreatesPendingApplication()
    {
        var student = await _f.AddStudentAsync("SV001");

        var app = await SubmitAsync(student.Id);

        Assert.Equal(ApplicationStatus.Pending, app.Status);
        Assert.Equal("SV001", app.StudentCode);
        Assert.Single(await _f.Applications.ListAsync(ApplicationStatus.Pending, null));
    }

    [Fact]
    public async Task Submit_UnknownStudent_IsNotFound() =>
        await Assert.ThrowsAsync<NotFoundException>(() => SubmitAsync(Guid.NewGuid()));

    [Fact]
    public async Task Submit_SecondPendingApplication_IsRejected()
    {
        var student = await _f.AddStudentAsync("SV001");
        await SubmitAsync(student.Id);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => SubmitAsync(student.Id));
        Assert.Contains("pending application", ex.Message);
    }

    [Fact]
    public async Task Submit_WithActiveContract_IsRejectedUntilContractEnds()
    {
        var room = await _f.AddRoomAsync();
        var student = await _f.AddStudentAsync("SV001");
        var contract = await _f.AssignAsync(student.Id, room.Id);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => SubmitAsync(student.Id));
        Assert.Contains("active contract", ex.Message);

        await _f.Contracts.TerminateAsync(contract.Id);
        Assert.Equal(ApplicationStatus.Pending, (await SubmitAsync(student.Id)).Status);
    }

    [Fact]
    public async Task Cancel_OwnApplication_AllowsApplyingAgain()
    {
        var student = await _f.AddStudentAsync("SV001");
        var app = await SubmitAsync(student.Id);

        await _f.Applications.CancelAsync(app.Id, student.Id);

        Assert.Equal(ApplicationStatus.Cancelled, (await _f.Applications.GetAsync(app.Id, student.Id)).Status);
        await SubmitAsync(student.Id);
        Assert.Equal(2, (await _f.Applications.ListAsync(null, student.Id)).Count);
    }

    [Fact]
    public async Task OtherStudent_CannotViewOrCancel()
    {
        var owner = await _f.AddStudentAsync("SV001");
        var other = await _f.AddStudentAsync("SV002");
        var app = await SubmitAsync(owner.Id);

        await Assert.ThrowsAsync<ForbiddenException>(() => _f.Applications.GetAsync(app.Id, other.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => _f.Applications.CancelAsync(app.Id, other.Id));
        Assert.Equal(ApplicationStatus.Pending, (await _f.Applications.GetAsync(app.Id, null)).Status);
    }

    [Fact]
    public async Task Reject_StoresReasonAndCannotBeRepeated()
    {
        var student = await _f.AddStudentAsync("SV001");
        var app = await SubmitAsync(student.Id);

        var rejected = await _f.Applications.RejectAsync(app.Id, Guid.NewGuid(), "Missing documents");

        Assert.Equal(ApplicationStatus.Rejected, rejected.Status);
        Assert.Equal("Missing documents", rejected.RejectReason);
        Assert.NotNull(rejected.ReviewedAtUtc);
        await Assert.ThrowsAsync<BusinessRuleException>(
            () => _f.Applications.RejectAsync(app.Id, Guid.NewGuid(), "Another reason"));
    }

    [Fact]
    public async Task Approve_CreatesActiveContractForRequestedPeriod()
    {
        var room = await _f.AddRoomAsync(1);
        var student = await _f.AddStudentAsync("SV001");
        var app = await SubmitAsync(student.Id);

        var contract = await _f.Applications.ApproveAsync(app.Id, Guid.NewGuid(), room.Id);

        Assert.Equal(ContractStatus.Active, contract.Status);
        Assert.Equal((student.Id, room.Id), (contract.StudentId, contract.RoomId));
        Assert.Equal((app.StartDate, app.EndDate), (contract.StartDate, contract.EndDate));
        var approved = await _f.Applications.GetAsync(app.Id, null);
        Assert.Equal(ApplicationStatus.Approved, approved.Status);
        Assert.NotNull(approved.ReviewedAtUtc);
    }

    [Fact]
    public async Task Approve_FullRoom_KeepsApplicationPendingSoAnotherRoomCanBeChosen()
    {
        var full = await _f.AddRoomAsync(1, number: "A101");
        var free = await _f.AddRoomAsync(1, number: "A102");
        await _f.AssignAsync((await _f.AddStudentAsync("SV001")).Id, full.Id);
        var app = await SubmitAsync((await _f.AddStudentAsync("SV002")).Id);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => _f.Applications.ApproveAsync(app.Id, Guid.NewGuid(), full.Id));
        Assert.Contains("full", ex.Message);
        Assert.Equal(ApplicationStatus.Pending, (await _f.Applications.GetAsync(app.Id, null)).Status);

        var contract = await _f.Applications.ApproveAsync(app.Id, Guid.NewGuid(), free.Id);
        Assert.Equal(free.Id, contract.RoomId);
    }

    [Fact]
    public async Task Approve_ProcessedApplication_CreatesNoSecondContract()
    {
        var room = await _f.AddRoomAsync(4);
        var student = await _f.AddStudentAsync("SV001");
        var app = await SubmitAsync(student.Id);
        await _f.Applications.ApproveAsync(app.Id, Guid.NewGuid(), room.Id);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => _f.Applications.ApproveAsync(app.Id, Guid.NewGuid(), room.Id));
        Assert.Contains("Only a pending application", ex.Message);
        Assert.Single(await _f.Contracts.ListAsync(null, student.Id));
    }

    [Fact]
    public async Task Approve_UnknownRoom_IsNotFoundAndStaysPending()
    {
        var app = await SubmitAsync((await _f.AddStudentAsync("SV001")).Id);

        await Assert.ThrowsAsync<NotFoundException>(
            () => _f.Applications.ApproveAsync(app.Id, Guid.NewGuid(), Guid.NewGuid()));
        Assert.Equal(ApplicationStatus.Pending, (await _f.Applications.GetAsync(app.Id, null)).Status);
    }

    [Fact]
    public async Task UnknownApplication_IsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _f.Applications.GetAsync(Guid.NewGuid(), null));
        await Assert.ThrowsAsync<NotFoundException>(() => _f.Applications.CancelAsync(Guid.NewGuid(), Guid.NewGuid()));
    }
}
