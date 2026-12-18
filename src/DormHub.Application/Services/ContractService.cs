using System.Data;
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
    private readonly IVacantRoomCache? _vacantRoomCache;

    public ContractService(
        IAppDbContext db,
        IClock clock,
        IQrTokenService qr,
        IQrImageRenderer renderer,
        IVacantRoomCache? vacantRoomCache = null)
    {
        _db = db;
        _clock = clock;
        _qr = qr;
        _renderer = renderer;
        _vacantRoomCache = vacantRoomCache;
    }

    /// <summary>
    /// Assigns a student to a room by creating a contract.
    /// Rules: room never exceeds capacity; a student holds at most one effective contract.
    /// Runs in a serializable transaction on relational providers to prevent two concurrent
    /// requests from filling the same last bed.
    /// </summary>
    public async Task<ContractDto> CreateAsync(CreateContractRequest request, CancellationToken ct = default)
    {
        var useTransaction = _db.Database.IsRelational();
        var tx = useTransaction ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        try
        {
            var today = _clock.Today;

            var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == request.StudentId, ct)
                ?? throw new NotFoundException("Student not found.");
            var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Id == request.RoomId, ct)
                ?? throw new NotFoundException("Room not found.");

            var hasActive = await _db.Contracts.AnyAsync(
                c => c.StudentId == student.Id && c.Status == ContractStatus.Active && c.EndDate >= today, ct);
            if (hasActive)
                throw new BusinessRuleException($"Student {student.StudentCode} already has an active contract.");

            var occupied = await _db.Contracts.CountAsync(
                c => c.RoomId == room.Id && c.Status == ContractStatus.Active && c.EndDate >= today, ct);
            room.EnsureCanAccommodate(occupied);

            var contract = Contract.Create(student.Id, room.Id, request.StartDate, request.EndDate, today);
            _db.Contracts.Add(contract);

            var expires = contract.QrExpiresAtUtc();
            var accessCode = new GateAccessCode(contract.Id, _qr.Issue(contract.Id, expires), expires, _clock.UtcNow);
            _db.GateAccessCodes.Add(accessCode);

            await _db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);

            await InvalidateVacantCacheAsync(ct);
            return await GetAsync(contract.Id, ct);
        }
        finally
        {
            if (tx is not null) await tx.DisposeAsync();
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
        ?? throw new NotFoundException("Contract not found.");

    public async Task<ContractDto> TerminateAsync(Guid id, CancellationToken ct = default)
    {
        var contract = await FindAsync(id, ct);
        contract.Terminate(_clock.Today);

        var accessCode = await _db.GateAccessCodes.FirstOrDefaultAsync(g => g.ContractId == id, ct);
        accessCode?.Revoke(_clock.UtcNow);

        await _db.SaveChangesAsync(ct);
        await InvalidateVacantCacheAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<ContractDto> RenewAsync(Guid id, RenewContractRequest request, CancellationToken ct = default)
    {
        var contract = await FindAsync(id, ct);
        contract.Renew(request.NewEndDate);

        var newExpires = contract.QrExpiresAtUtc();
        var newToken = _qr.Issue(contract.Id, newExpires);
        var accessCode = await _db.GateAccessCodes.FirstOrDefaultAsync(g => g.ContractId == id, ct);
        if (accessCode is null)
        {
            _db.GateAccessCodes.Add(new GateAccessCode(contract.Id, newToken, newExpires, _clock.UtcNow));
        }
        else if (!accessCode.IsRevoked)
        {
            accessCode.UpdateExpiry(newToken, newExpires, _clock.UtcNow);
        }

        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Marks every active contract past its end date as expired. Returns how many changed.</summary>
    public async Task<int> ExpireOverdueAsync(CancellationToken ct = default)
    {
        var today = _clock.Today;
        var overdue = await _db.Contracts
            .Where(c => c.Status == ContractStatus.Active && c.EndDate < today)
            .ToListAsync(ct);
        foreach (var c in overdue) c.MarkExpired();

        if (overdue.Count > 0)
        {
            var overdueIds = overdue.Select(c => c.Id).ToList();
            var codes = await _db.GateAccessCodes
                .Where(g => overdueIds.Contains(g.ContractId) && !g.IsRevoked)
                .ToListAsync(ct);
            foreach (var code in codes) code.Revoke(_clock.UtcNow);
        }

        await _db.SaveChangesAsync(ct);
        if (overdue.Count > 0)
            await InvalidateVacantCacheAsync(ct);
        return overdue.Count;
    }

    /// <summary>Issues the signed gate QR token. A student may only request the token of their own contract.</summary>
    public async Task<QrTokenDto> GetQrTokenAsync(Guid contractId, Guid? requesterStudentId, CancellationToken ct = default)
    {
        var contract = await FindAsync(contractId, ct);
        if (requesterStudentId is not null && contract.StudentId != requesterStudentId)
            throw new ForbiddenException("You can only view the QR code of your own contract.");
        if (!contract.IsInEffectOn(_clock.Today))
            throw new BusinessRuleException("Contract is not in effect; no QR code can be issued.");

        var expires = contract.QrExpiresAtUtc();
        var accessCode = await _db.GateAccessCodes.FirstOrDefaultAsync(g => g.ContractId == contract.Id, ct);
        if (accessCode is null)
        {
            accessCode = new GateAccessCode(contract.Id, _qr.Issue(contract.Id, expires), expires, _clock.UtcNow);
            _db.GateAccessCodes.Add(accessCode);
            await _db.SaveChangesAsync(ct);
        }
        else if (accessCode.IsRevoked)
        {
            throw new BusinessRuleException("QR code for this contract has been revoked.");
        }
        else if (accessCode.ExpiresAtUtc != expires)
        {
            accessCode.UpdateExpiry(_qr.Issue(contract.Id, expires), expires, _clock.UtcNow);
            await _db.SaveChangesAsync(ct);
        }

        return new QrTokenDto(accessCode.Token, accessCode.ExpiresAtUtc);
    }

    public async Task<byte[]> GetQrPngAsync(Guid contractId, Guid? requesterStudentId, CancellationToken ct = default)
    {
        var token = await GetQrTokenAsync(contractId, requesterStudentId, ct);
        return _renderer.RenderPng(token.Token);
    }

    private Task InvalidateVacantCacheAsync(CancellationToken ct) =>
        _vacantRoomCache is null ? Task.CompletedTask : _vacantRoomCache.InvalidateAsync(ct);

    private async Task<Contract> FindAsync(Guid id, CancellationToken ct) =>
        await _db.Contracts.FirstOrDefaultAsync(c => c.Id == id, ct)
        ?? throw new NotFoundException("Contract not found.");

    private static readonly System.Linq.Expressions.Expression<Func<Contract, ContractDto>> Projection = c =>
        new ContractDto(c.Id, c.StudentId, c.Student!.StudentCode, c.Student.FullName,
            c.RoomId, c.Room!.Building!.Name, c.Room.Number, c.StartDate, c.EndDate, c.Status, c.TerminatedOn);
}
