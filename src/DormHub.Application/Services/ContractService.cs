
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
        var query = _db.Contracts.AsQueryable();
        if (status is not null) query = query.Where(c => c.Status == status);
        if (studentId is not null) query = query.Where(c => c.StudentId == studentId);

        return await query.OrderByDescending(c => c.StartDate).Select(Projection).ToListAsync(ct);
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

        return new ContractDocumentDto(c.Id, c.ContractNumber, c.SignedOn,
            c.Student!.StudentCode, c.Student.FullName, c.Student.Email, c.Student.Phone,
            c.Room!.Building!.Name, c.Room.Building.Address, c.Room.Number, c.Room.Capacity, c.MonthlyPrice,
            c.StartDate, c.EndDate, Contract.WholeMonths(c.StartDate, c.EndDate),
            c.EndDate.DayNumber - c.StartDate.DayNumber, c.Status, c.TerminatedOn, c.TerminationReason);
    }

    /// <summary>Everything that happened to a contract, newest first.</summary>
    public async Task<List<ContractHistoryDto>> GetHistoryAsync(Guid id, CancellationToken ct = default)
    {
        await FindAsync(id, ct);
        return await _db.ContractHistories
            .Where(h => h.ContractId == id)
            .OrderByDescending(h => h.OccurredAtUtc)
            .Select(h => new ContractHistoryDto(h.Action, h.OldEndDate, h.EndDate, h.Note,
                _db.Users.Where(u => u.Id == h.PerformedBy).Select(u => u.Username).FirstOrDefault(),
                h.OccurredAtUtc))
            .ToListAsync(ct);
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

    /// <summary>Marks every active contract past its end date as expired. Returns how many changed.</summary>
    public async Task<int> ExpireOverdueAsync(CancellationToken ct = default)
    {
        var today = _clock.Today;
        var overdue = await _db.Contracts
            .Where(c => c.Status == ContractStatus.Active && c.EndDate < today)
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
    private void Record(Contract contract, ContractAction action, Guid? actorId, DateOnly? oldEndDate = null) =>
        _db.ContractHistories.Add(new ContractHistory(contract, action, actorId, _clock.UtcNow, oldEndDate));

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
