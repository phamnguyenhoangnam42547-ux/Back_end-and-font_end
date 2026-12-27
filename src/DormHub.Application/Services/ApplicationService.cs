using System.Linq.Expressions;
using DormHub.Application.Abstractions;
using DormHub.Application.Dtos;
using DormHub.Domain;
using DormHub.Domain.Common;
using DormHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DormHub.Application.Services;

/// <summary>Dormitory applications: students submit and cancel them, managers review them.</summary>
public class ApplicationService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly ContractService _contracts;
    private readonly ILogger<ApplicationService> _logger;

    public ApplicationService(IAppDbContext db, IClock clock, ContractService contracts,
        ILogger<ApplicationService> logger)
    {
        _db = db;
        _clock = clock;
        _contracts = contracts;
        _logger = logger;
    }

    /// <summary>
    /// Submits an application. Rules: a student has at most one pending application,
    /// and cannot apply while holding an effective contract (they renew it instead).
    /// </summary>
    public async Task<ApplicationDto> SubmitAsync(Guid studentId, SubmitApplicationRequest request,
        CancellationToken ct = default)
    {
        var today = _clock.Today;

        if (!await _db.Students.AnyAsync(s => s.Id == studentId, ct))
            throw new NotFoundException("Không tìm thấy sinh viên.");
        // Hợp đồng đang chờ xác nhận (đơn đã duyệt nhưng chưa hoàn tất) cũng tính như hợp đồng hiện có.
        if (await _db.Contracts.AnyAsync(
                c => c.StudentId == studentId
                     && ((c.Status == ContractStatus.Active && c.EndDate >= today)
                         || c.Status == ContractStatus.PendingStaffConfirmation
                         || c.Status == ContractStatus.PendingStudentConfirmation), ct))
            throw new BusinessRuleException("Bạn đã có hợp đồng đang hiệu lực hoặc đang chờ xác nhận; hãy gia hạn hoặc hoàn tất hợp đồng đó thay vì nộp đơn mới.");
        if (await HasPendingAsync(studentId, ct))
            throw new BusinessRuleException(PendingExistsMessage);

        var application = DormApplication.Submit(studentId, request.StartDate, request.Term!.Value,
            request.PreferredRoomType, request.Note, today, _clock.UtcNow);
        _db.Applications.Add(application);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two simultaneous requests can both pass the check above; the unique index stops the second one.
            if (await HasPendingAsync(studentId, ct))
                throw new BusinessRuleException(PendingExistsMessage);
            throw;
        }

        _logger.LogInformation("Application {ApplicationId} submitted by student {StudentId}",
            application.Id, studentId);
        return await GetAsync(application.Id, null, ct);
    }

    public async Task<List<ApplicationDto>> ListAsync(ApplicationStatus? status, Guid? studentId,
        CancellationToken ct = default) =>
        await BuildListQuery(status, studentId)
            .OrderByDescending(a => a.SubmittedAtUtc).ThenBy(a => a.Id)
            .Select(Projection).ToListAsync(ct);

    public async Task<PagedResult<ApplicationDto>> ListPagedAsync(
        ApplicationStatus? status,
        Guid? studentId,
        int page,
        int pageSize,
        CancellationToken ct = default) =>
        await BuildListQuery(status, studentId)
            .OrderByDescending(a => a.SubmittedAtUtc)
            .ThenBy(a => a.Id)
            .Select(Projection)
            .ToPagedResultAsync(page, pageSize, ct);

    private IQueryable<DormApplication> BuildListQuery(ApplicationStatus? status, Guid? studentId)
    {
        var query = _db.Applications.AsQueryable();
        if (status is not null) query = query.Where(a => a.Status == status);
        if (studentId is not null) query = query.Where(a => a.StudentId == studentId);
        return query;
    }

    /// <param name="requesterStudentId">Student asking for the application; null when the caller is staff.</param>
    public async Task<ApplicationDto> GetAsync(Guid id, Guid? requesterStudentId, CancellationToken ct = default)
    {
        var application = await _db.Applications.Where(a => a.Id == id).Select(Projection).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy đơn đăng ký.");
        if (requesterStudentId is not null && application.StudentId != requesterStudentId)
            throw new ForbiddenException("Bạn chỉ có thể xem đơn đăng ký của chính mình.");
        return application;
    }

    public async Task CancelAsync(Guid id, Guid studentId, CancellationToken ct = default)
    {
        var application = await FindAsync(id, ct);
        if (application.StudentId != studentId)
            throw new ForbiddenException("Bạn chỉ có thể hủy đơn đăng ký của chính mình.");

        application.Cancel();
        await SaveStatusChangeAsync(ct);
        _logger.LogInformation("Application {ApplicationId} cancelled by its student", id);
    }

    /// <summary>
    /// Approves a pending application and creates the student's contract in the chosen room.
    /// Both are saved in one transaction: if the room is full, the application stays pending
    /// and the manager can choose another room.
    /// </summary>
    public async Task<ContractDto> ApproveAsync(Guid id, Guid reviewerId, Guid roomId, CancellationToken ct = default)
    {
        var application = await FindAsync(id, ct);
        application.EnsurePending("approved");

        var contract = await _contracts.CreateAsync(
            new CreateContractRequest(application.StudentId, roomId, application.StartDate, application.EndDate), ct,
            beforeSave: () => application.Approve(reviewerId, _clock.UtcNow), actorId: reviewerId);

        _logger.LogInformation("Application {ApplicationId} approved by {ReviewerId}, contract {ContractId} created",
            id, reviewerId, contract.Id);
        return contract;
    }

    public async Task<ApplicationDto> RejectAsync(Guid id, Guid reviewerId, string reason,
        CancellationToken ct = default)
    {
        var application = await FindAsync(id, ct);
        application.Reject(reviewerId, reason, _clock.UtcNow);
        await SaveStatusChangeAsync(ct);
        _logger.LogInformation("Application {ApplicationId} rejected by {ReviewerId}", id, reviewerId);
        return await GetAsync(id, null, ct);
    }

    private const string PendingExistsMessage = "Bạn đã có đơn đăng ký đang chờ duyệt.";

    private Task<bool> HasPendingAsync(Guid studentId, CancellationToken ct) =>
        _db.Applications.AnyAsync(a => a.StudentId == studentId && a.Status == ApplicationStatus.Pending, ct);

    private async Task<DormApplication> FindAsync(Guid id, CancellationToken ct) =>
        await _db.Applications.FirstOrDefaultAsync(a => a.Id == id, ct)
        ?? throw new NotFoundException("Không tìm thấy đơn đăng ký.");

    /// <summary>Status is a concurrency token, so the slower of two simultaneous reviews fails here.</summary>
    private async Task SaveStatusChangeAsync(CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("Đơn này vừa được người khác xử lý.");
        }
    }

    private static readonly Expression<Func<DormApplication, ApplicationDto>> Projection = a =>
        new ApplicationDto(a.Id, a.StudentId, a.Student!.StudentCode, a.Student.FullName,
            a.StartDate, a.EndDate, a.PreferredRoomType, a.Note, a.Status, a.RejectReason,
            a.SubmittedAtUtc, a.ReviewedAtUtc);
}
