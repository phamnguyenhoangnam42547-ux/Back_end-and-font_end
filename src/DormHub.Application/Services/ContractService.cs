
using System.Data;
using System.Data.Common;
using DormHub.Application.Abstractions;
using DormHub.Application.Dtos;
using DormHub.Domain;
using DormHub.Domain.Common;
using DormHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DormHub.Application.Services;

public class ContractService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly IQrTokenService _qr;
    private readonly IQrImageRenderer _renderer;

    public ContractService(IAppDbContext db, IClock clock, IQrTokenService qr, IQrImageRenderer renderer)
    {
        _db = db;
        _clock = clock;
        _qr = qr;
        _renderer = renderer;
    }

    /// <summary>
    /// Assigns a student to a room by creating a contract.
    /// Rules: room never exceeds capacity; a student holds at most one effective or pending contract.
    /// Runs in a serializable transaction on relational providers to prevent two concurrent
    /// requests from filling the same last bed.
    /// </summary>
    /// <param name="beforeSave">
    /// Extra change to save together with the contract, run once every rule has passed
    /// (for example marking the dormitory application as approved).
    /// </param>
    /// <param name="actorId">Account doing this, written to the contract history.</param>
    public async Task<ContractDto> CreateAsync(CreateContractRequest request, CancellationToken ct = default,
        Action? beforeSave = null, Guid? actorId = null)
    {
        var useTransaction = _db.Database.IsRelational();
        var tx = useTransaction ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        try
        {
            var today = _clock.Today;

            var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == request.StudentId, ct)
                ?? throw new NotFoundException("Không tìm thấy sinh viên.");
            var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Id == request.RoomId, ct)
                ?? throw new NotFoundException("Không tìm thấy phòng.");

            // Expire any overdue active/pending contracts of this student right away so the
            // PostgreSQL unique index does not falsely block a new contract before the hourly job runs.
            var overdueStudentContracts = await _db.Contracts
                .Where(c => c.StudentId == student.Id &&
                            (c.Status == ContractStatus.Active ||
                             c.Status == ContractStatus.PendingStaffConfirmation ||
                             c.Status == ContractStatus.PendingStudentConfirmation) &&
                            c.EndDate < today)
                .ToListAsync(ct);

            foreach (var stale in overdueStudentContracts)
            {
                stale.MarkExpired();
                Record(stale, ContractAction.Expired, actorId: null);
            }

            // A student may hold only one active or pending contract at a time.
            var hasActive = await _db.Contracts.AnyAsync(
                c => c.StudentId == student.Id &&
                     (c.Status == ContractStatus.Active ||
                      c.Status == ContractStatus.PendingStaffConfirmation ||
                      c.Status == ContractStatus.PendingStudentConfirmation) &&
                     c.EndDate >= today,
                ct);

            if (hasActive)
                throw new BusinessRuleException(
                    $"Sinh viên {student.StudentCode} đã có hợp đồng đang hiệu lực hoặc đang chờ duyệt.");

            // Pending contracts also reserve room capacity.
            var occupied = await _db.Contracts.CountAsync(
                c => c.RoomId == room.Id &&
                     (c.Status == ContractStatus.Active ||
                      c.Status == ContractStatus.PendingStaffConfirmation ||
                      c.Status == ContractStatus.PendingStudentConfirmation) &&
                     c.EndDate >= today,
                ct);

            room.EnsureCanAccommodate(occupied);

            var contract = Contract.Create(student.Id, room.Id, request.StartDate, request.EndDate, today,
                await NextContractNumberAsync(today.Year, ct), room.MonthlyPrice);

            var templateVersion = await _db.ContractTemplates
                .Select(t => (int?)t.Version)
                .MaxAsync(ct) ?? 0;
            contract.AssignTemplateVersion(templateVersion);

            beforeSave?.Invoke();
            Record(contract, ContractAction.Created, actorId);
            _db.Contracts.Add(contract);
            await _db.SaveChangesAsync(ct);

            if (tx is not null)
                await tx.CommitAsync(ct);

            return await GetAsync(contract.Id, ct);
        }
        catch (Exception ex) when (IsConcurrencyConflict(ex))
        {
            throw new BusinessRuleException(
                "Có người khác vừa thay đổi dữ liệu này. Hãy tải lại trang và thử lại.");
        }
        finally
        {
            if (tx is not null)
                await tx.DisposeAsync();
        }
    }

    public async Task<List<ContractDto>> ListAsync(ContractStatus? status, Guid? studentId, CancellationToken ct = default)
    {
        var query = BuildListQuery(status, studentId);
        return await query.OrderByDescending(c => c.StartDate).ThenBy(c => c.ContractNumber).Select(Projection).ToListAsync(ct);
    }

    public async Task<PagedResult<ContractDto>> ListPagedAsync(
        ContractStatus? status,
        Guid? studentId,
        int page,
        int pageSize,
        CancellationToken ct = default) =>
        await BuildListQuery(status, studentId)
            .OrderByDescending(c => c.StartDate)
            .ThenBy(c => c.ContractNumber)
            .Select(Projection)
            .ToPagedResultAsync(page, pageSize, ct);

    private IQueryable<Contract> BuildListQuery(ContractStatus? status, Guid? studentId)
    {
        var query = _db.Contracts.AsQueryable();
        if (status is not null) query = query.Where(c => c.Status == status);
        if (studentId is not null) query = query.Where(c => c.StudentId == studentId);
        return query;
    }

    public async Task<ContractDto> GetAsync(Guid id, CancellationToken ct = default) =>
        await _db.Contracts.Where(c => c.Id == id).Select(Projection).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException("Không tìm thấy hợp đồng.");

    /// <summary>The paper contract, ready to print. Students may only open their own.</summary>
    public async Task<ContractDocumentDto> GetDocumentAsync(Guid id, Guid? requesterStudentId, CancellationToken ct = default)
    {
        var c = await _db.Contracts.Include(x => x.Student).Include(x => x.Room!.Building)
            .FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy hợp đồng.");

        if (requesterStudentId is not null && c.StudentId != requesterStudentId)
            throw new ForbiddenException("Bạn chỉ có thể xem hợp đồng của chính mình.");

        var template = await GetTemplateForVersionAsync(c.TemplateVersion, ct);
        var uploadedFile = await GetFileMetadataOrNullAsync(id, ct);

        return new ContractDocumentDto(c.Id, c.ContractNumber, c.SignedOn,
            c.Student!.StudentCode, c.Student.FullName, c.Student.Email, c.Student.Phone,
            c.Room!.Building!.Name, c.Room.Building.Address, c.Room.Number, c.Room.Capacity, c.MonthlyPrice,
            c.StartDate, c.EndDate, Contract.WholeMonths(c.StartDate, c.EndDate),
            c.EndDate.DayNumber - c.StartDate.DayNumber, c.Status, c.TerminatedOn, c.TerminationReason)
        {
            Template = template,
            UploadedFile = uploadedFile
        };
    }

    /// <summary>Returns the latest shared contract template, or the built-in default (Version 0).</summary>
    public async Task<ContractTemplateDto> GetTemplateAsync(CancellationToken ct = default)
    {
        var latest = await _db.ContractTemplates
            .OrderByDescending(t => t.Version)
            .Select(t => new ContractTemplateDto(
                t.Id, t.Version, t.Title, t.PartyAName, t.PaymentTerms,
                t.RenewalAndTerminationTerms, t.GateAccessTerms, t.AdditionalTerms,
                _db.Users.Where(u => u.Id == t.UpdatedBy).Select(u => u.Username).FirstOrDefault(),
                t.UpdatedAtUtc))
            .FirstOrDefaultAsync(ct);

        return latest ?? DefaultTemplateDto();
    }

    private async Task<ContractTemplateDto> GetTemplateForVersionAsync(int? version, CancellationToken ct)
    {
        if (version is null)
            return await GetTemplateAsync(ct);
        if (version == 0)
            return DefaultTemplateDto();

        var pinned = await _db.ContractTemplates
            .Where(t => t.Version == version.Value)
            .Select(t => new ContractTemplateDto(
                t.Id, t.Version, t.Title, t.PartyAName, t.PaymentTerms,
                t.RenewalAndTerminationTerms, t.GateAccessTerms, t.AdditionalTerms,
                _db.Users.Where(u => u.Id == t.UpdatedBy).Select(u => u.Username).FirstOrDefault(),
                t.UpdatedAtUtc))
            .FirstOrDefaultAsync(ct);

        return pinned ?? await GetTemplateAsync(ct);
    }

    private ContractTemplateDto DefaultTemplateDto() =>
        new(
            Guid.Empty,
            0,
            ContractTemplate.DefaultTitle,
            ContractTemplate.DefaultPartyAName,
            ContractTemplate.DefaultPaymentTerms,
            ContractTemplate.DefaultRenewalTerms,
            ContractTemplate.DefaultGateAccessTerms,
            null,
            null,
            _clock.UtcNow);

    /// <summary>All saved versions of the contract template, newest first.</summary>
    public async Task<List<ContractTemplateDto>> ListTemplateVersionsAsync(CancellationToken ct = default) =>
        await _db.ContractTemplates
            .OrderByDescending(t => t.Version)
            .Select(t => new ContractTemplateDto(
                t.Id, t.Version, t.Title, t.PartyAName, t.PaymentTerms,
                t.RenewalAndTerminationTerms, t.GateAccessTerms, t.AdditionalTerms,
                _db.Users.Where(u => u.Id == t.UpdatedBy).Select(u => u.Username).FirstOrDefault(),
                t.UpdatedAtUtc))
            .ToListAsync(ct);

    /// <summary>Saves a new version of the shared contract template.</summary>
    public async Task<ContractTemplateDto> UpdateTemplateAsync(
        UpdateContractTemplateRequest request,
        Guid actorId,
        CancellationToken ct = default)
    {
        var currentMaxVersion = await _db.ContractTemplates
            .Select(t => (int?)t.Version)
            .MaxAsync(ct) ?? 0;

        var template = ContractTemplate.Create(
            currentMaxVersion + 1,
            request.Title,
            request.PartyAName,
            request.PaymentTerms,
            request.RenewalAndTerminationTerms,
            request.GateAccessTerms,
            request.AdditionalTerms,
            actorId,
            _clock.UtcNow);

        _db.ContractTemplates.Add(template);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (IsConcurrencyConflict(ex))
        {
            throw new BusinessRuleException(
                "Có quản trị viên khác vừa lưu phiên bản mẫu mới. Hãy tải lại và thử lại.");
        }

        var updatedBy = await _db.Users
            .Where(u => u.Id == actorId)
            .Select(u => u.Username)
            .FirstOrDefaultAsync(ct);

        return new ContractTemplateDto(
            template.Id,
            template.Version,
            template.Title,
            template.PartyAName,
            template.PaymentTerms,
            template.RenewalAndTerminationTerms,
            template.GateAccessTerms,
            template.AdditionalTerms,
            updatedBy,
            template.UpdatedAtUtc);
    }

    /// <summary>Uploads or replaces the signed contract file (PDF/PNG/JPG/WEBP) attached to a contract.</summary>
    public async Task<ContractFileDto> UploadFileAsync(
        Guid contractId,
        string fileName,
        string contentType,
        byte[] content,
        Guid actorId,
        CancellationToken ct = default)
    {
        var contract = await FindAsync(contractId, ct);
        var existing = await _db.ContractFiles.FirstOrDefaultAsync(f => f.ContractId == contractId, ct);
        ContractFile target;

        if (existing is null)
        {
            target = new ContractFile(contractId, fileName, contentType, content, actorId, _clock.UtcNow);
            _db.ContractFiles.Add(target);
        }
        else
        {
            existing.Replace(fileName, contentType, content, actorId, _clock.UtcNow);
            target = existing;
        }

        var note = $"Tải lên bản hợp đồng: {target.FileName} (v{target.Version})";
        if (note.Length > Contract.MaxTerminationReasonLength)
            note = note[..Contract.MaxTerminationReasonLength];

        _db.ContractHistories.Add(new ContractHistory(
            contract, ContractAction.FileUploaded, actorId, _clock.UtcNow, note: note));

        await SaveContractChangesAsync(ct);

        return (await GetFileMetadataOrNullAsync(contractId, ct))!;
    }

    /// <summary>Gets metadata of the uploaded file for a contract (students may only query their own).</summary>
    public async Task<ContractFileDto> GetFileMetadataAsync(
        Guid contractId,
        Guid? requesterStudentId,
        CancellationToken ct = default)
    {
        var contract = await FindAsync(contractId, ct);
        if (requesterStudentId is not null && contract.StudentId != requesterStudentId)
            throw new ForbiddenException("Bạn chỉ có thể xem hợp đồng của chính mình.");

        return await GetFileMetadataOrNullAsync(contractId, ct)
               ?? throw new NotFoundException("Hợp đồng này chưa có tệp đính kèm.");
    }

    /// <summary>Downloads the uploaded contract file bytes (students may only download their own).</summary>
    public async Task<(byte[] Content, string ContentType, string FileName)> GetFileAsync(
        Guid contractId,
        Guid? requesterStudentId,
        CancellationToken ct = default)
    {
        var contract = await FindAsync(contractId, ct);
        if (requesterStudentId is not null && contract.StudentId != requesterStudentId)
            throw new ForbiddenException("Bạn chỉ có thể tải hợp đồng của chính mình.");

        var file = await _db.ContractFiles.FirstOrDefaultAsync(f => f.ContractId == contractId, ct)
                   ?? throw new NotFoundException("Hợp đồng này chưa có tệp đính kèm.");

        return (file.Content, file.ContentType, file.FileName);
    }

    /// <summary>Deletes the uploaded contract file attached to a contract.</summary>
    public async Task DeleteFileAsync(Guid contractId, Guid actorId, CancellationToken ct = default)
    {
        var contract = await FindAsync(contractId, ct);
        var file = await _db.ContractFiles.FirstOrDefaultAsync(f => f.ContractId == contractId, ct)
                   ?? throw new NotFoundException("Hợp đồng này chưa có tệp đính kèm.");

        var note = $"Xóa bản hợp đồng đính kèm: {file.FileName}";
        if (note.Length > Contract.MaxTerminationReasonLength)
            note = note[..Contract.MaxTerminationReasonLength];

        _db.ContractFiles.Remove(file);
        _db.ContractHistories.Add(new ContractHistory(
            contract, ContractAction.FileDeleted, actorId, _clock.UtcNow, note: note));

        await SaveContractChangesAsync(ct);
    }

    private Task<ContractFileDto?> GetFileMetadataOrNullAsync(Guid contractId, CancellationToken ct) =>
        _db.ContractFiles
            .Where(f => f.ContractId == contractId)
            .Select(f => new ContractFileDto(
                f.Id,
                f.ContractId,
                f.FileName,
                f.ContentType,
                f.SizeBytes,
                f.Version,
                _db.Users.Where(u => u.Id == f.UploadedBy).Select(u => u.Username).FirstOrDefault(),
                f.UploadedAtUtc))
            .FirstOrDefaultAsync(ct);

    /// <summary>Everything that happened to a contract, newest first.</summary>
    public async Task<List<ContractHistoryDto>> GetHistoryAsync(Guid id, CancellationToken ct = default)
    {
        await FindAsync(id, ct);
        return await _db.ContractHistories
            .Where(h => h.ContractId == id)
            .OrderByDescending(h => h.OccurredAtUtc)
            .ThenByDescending(h => h.Action)
            .Select(h => new ContractHistoryDto(h.Action, h.OldEndDate, h.EndDate, h.Note,
                _db.Users.Where(u => u.Id == h.PerformedBy).Select(u => u.Username).FirstOrDefault(),
                h.OccurredAtUtc))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Staff cancels a contract created by mistake while it still awaits staff confirmation.
    /// Immediately frees the room bed and invalidates vacant-room cache.
    /// </summary>
    public async Task<ContractDto> CancelByStaffAsync(
        Guid id,
        string? reason = null,
        CancellationToken ct = default,
        Guid? actorId = null)
    {
        var contract = await FindAsync(id, ct);

        contract.CancelByStaff(_clock.UtcNow, reason);
        Record(contract, ContractAction.StaffCancelled, actorId);

        await SaveContractChangesAsync(ct);

        return await GetAsync(id, ct);
    }

    /// <summary>
    /// Staff confirms a newly created contract.
    /// The contract then waits for the student's decision.
    /// </summary>
    public async Task<ContractDto> ConfirmByStaffAsync(
        Guid id,
        CancellationToken ct = default,
        Guid? actorId = null)
    {
        var contract = await FindAsync(id, ct);

        contract.ConfirmByStaff(_clock.UtcNow);
        Record(contract, ContractAction.StaffConfirmed, actorId);

        await SaveContractChangesAsync(ct);

        return await GetAsync(id, ct);
    }

    /// <summary>
    /// Student confirms their own contract.
    /// The contract becomes active after confirmation.
    /// </summary>
    public async Task<ContractDto> ConfirmByStudentAsync(
        Guid id,
        Guid studentId,
        CancellationToken ct = default,
        Guid? actorId = null)
    {
        var contract = await FindAsync(id, ct);

        if (contract.StudentId != studentId)
            throw new ForbiddenException("Bạn chỉ có thể xác nhận hợp đồng của chính mình.");

        contract.ConfirmByStudent(_clock.UtcNow);
        Record(contract, ContractAction.StudentConfirmed, actorId);

        await SaveContractChangesAsync(ct);

        return await GetAsync(id, ct);
    }

    /// <summary>
    /// Student rejects their own contract.
    /// Rejected contracts no longer reserve room capacity.
    /// </summary>
    public async Task<ContractDto> RejectByStudentAsync(
        Guid id,
        Guid studentId,
        string? reason,
        CancellationToken ct = default,
        Guid? actorId = null)
    {
        var contract = await FindAsync(id, ct);

        if (contract.StudentId != studentId)
            throw new ForbiddenException("Bạn chỉ có thể từ chối hợp đồng của chính mình.");

        contract.RejectByStudent(_clock.UtcNow, reason);
        Record(contract, ContractAction.StudentRejected, actorId);

        await SaveContractChangesAsync(ct);

        return await GetAsync(id, ct);
    }

    /// <summary>
    /// Ends a contract early (checkout), which frees the bed.
    /// Rule: the student must first pay every invoice, including those of earlier contracts.
    /// </summary>
    public async Task<ContractDto> TerminateAsync(Guid id, string? reason = null, CancellationToken ct = default,
        Guid? actorId = null)
    {
        var contract = await FindAsync(id, ct);
        var unpaid = await _db.Invoices.CountAsync(
            i => i.Contract!.StudentId == contract.StudentId && i.Status == InvoiceStatus.Unpaid, ct);

        if (unpaid > 0)
            throw new BusinessRuleException(
                $"Sinh viên vẫn còn {unpaid} hóa đơn chưa thanh toán; hãy thu đủ trước khi chấm dứt hợp đồng.");

        contract.Terminate(_clock.Today, reason);
        Record(contract, ContractAction.Terminated, actorId);
        await SaveContractChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<ContractDto> RenewAsync(Guid id, RenewContractRequest request, CancellationToken ct = default,
        Guid? actorId = null)
    {
        var contract = await FindAsync(id, ct);
        var oldEndDate = contract.EndDate;
        contract.Renew(request.NewEndDate, _clock.Today);
        Record(contract, ContractAction.Renewed, actorId, oldEndDate);
        await SaveContractChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Marks every active or pending contract past its end date as expired. Returns how many changed.</summary>
    public async Task<int> ExpireOverdueAsync(CancellationToken ct = default)
    {
        var today = _clock.Today;
        var overdue = await _db.Contracts
            .Where(c => (c.Status == ContractStatus.Active ||
                         c.Status == ContractStatus.PendingStaffConfirmation ||
                         c.Status == ContractStatus.PendingStudentConfirmation) &&
                        c.EndDate < today)
            .ToListAsync(ct);

        foreach (var c in overdue)
            Record(c, ContractAction.Expired, actorId: null);

        foreach (var c in overdue)
            c.MarkExpired();

        await SaveContractChangesAsync(ct);
        return overdue.Count;
    }

    /// <summary>Issues the signed gate QR token. A student may only request the token of their own contract.</summary>
    public async Task<QrTokenDto> GetQrTokenAsync(Guid contractId, Guid? requesterStudentId, CancellationToken ct = default)
    {
        var contract = await FindAsync(contractId, ct);

        if (requesterStudentId is not null && contract.StudentId != requesterStudentId)
            throw new ForbiddenException("Bạn chỉ có thể xem mã QR của hợp đồng của chính mình.");

        if (!contract.IsInEffectOn(_clock.Today))
            throw new BusinessRuleException("Hợp đồng chưa có hiệu lực; không thể cấp mã QR.");

        var expires = contract.QrExpiresAtUtc();
        return new QrTokenDto(_qr.Issue(contract.Id, expires), expires);
    }

    public async Task<byte[]> GetQrPngAsync(Guid contractId, Guid? requesterStudentId, CancellationToken ct = default)
    {
        var token = await GetQrTokenAsync(contractId, requesterStudentId, ct);
        return _renderer.RenderPng(token.Token);
    }

    private async Task<Contract> FindAsync(Guid id, CancellationToken ct) =>
        await _db.Contracts.FirstOrDefaultAsync(c => c.Id == id, ct)
        ?? throw new NotFoundException("Không tìm thấy hợp đồng.");

    /// <summary>Adds a history line; the caller's SaveChanges stores it together with the change itself.</summary>
    private void Record(Contract contract, ContractAction action, Guid? actorId, DateOnly? oldEndDate = null, string? note = null) =>
        _db.ContractHistories.Add(new ContractHistory(contract, action, actorId, _clock.UtcNow, oldEndDate, note));

    /// <summary>
    /// Contracts are never deleted, so counting them gives the next number of the year. Two simultaneous
    /// requests cannot take the same number: the serializable transaction and the unique index stop the second.
    /// </summary>
    private async Task<string> NextContractNumberAsync(int year, CancellationToken ct)
    {
        var prefix = Contract.NumberPrefix(year);
        var count = await _db.Contracts.CountAsync(c => c.ContractNumber.StartsWith(prefix), ct);
        return Contract.FormatNumber(year, count + 1);
    }

    /// <summary>
    /// True when the database refused the change because of another simultaneous request:
    /// 40001 = serialization failure, 23505 = unique index violated (second contract or duplicate number).
    /// </summary>
    private static bool IsConcurrencyConflict(Exception ex) =>
        ex is DbUpdateConcurrencyException
        || ex.GetBaseException() is DbException { SqlState: "40001" or "23505" };

    /// <summary>
    /// Saves contract changes and translates concurrent updates into a business conflict.
    /// </summary>
    private async Task SaveContractChangesAsync(CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (IsConcurrencyConflict(ex))
        {
            throw new BusinessRuleException(
                "Hợp đồng vừa được người khác thay đổi. Hãy tải lại trang và thử lại.");
        }
    }

    private static readonly System.Linq.Expressions.Expression<Func<Contract, ContractDto>> Projection = c =>
        new ContractDto(c.Id, c.StudentId, c.Student!.StudentCode, c.Student.FullName,
            c.RoomId, c.Room!.Building!.Name, c.Room.Number, c.StartDate, c.EndDate, c.Status, c.TerminatedOn)
        {
            TerminationReason = c.TerminationReason,
            ContractNumber = c.ContractNumber
        };
}
