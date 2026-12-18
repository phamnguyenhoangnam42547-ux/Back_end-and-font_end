using DormHub.Application.Abstractions;
using DormHub.Application.Dtos;
using DormHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DormHub.Application.Services;

/// <summary>Validates the signed QR code at the dormitory gate and logs every scan.</summary>
public class GateService
{
    private const int VietnamUtcOffsetHours = 7;

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly IQrTokenService _qr;

    public GateService(IAppDbContext db, IClock clock, IQrTokenService qr)
    {
        _db = db;
        _clock = clock;
        _qr = qr;
    }

    public async Task<GateScanResult> ScanAsync(GateScanRequest request, CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var (result, payload) = _qr.Validate(request.Token ?? string.Empty, now);

        switch (result)
        {
            case QrValidationResult.Malformed:
                return await DenyAsync(null, "QR code is malformed.", ct);
            case QrValidationResult.BadSignature:
                return await DenyAsync(null, "QR code signature is invalid.", ct);
            case QrValidationResult.Expired:
                return await DenyAsync(payload?.ContractId, "QR code has expired.", ct);
        }

        var contract = await _db.Contracts
            .Include(c => c.Student).Include(c => c.Room).ThenInclude(r => r!.Building)
            .FirstOrDefaultAsync(c => c.Id == payload!.ContractId, ct);

        if (contract is null)
            return await DenyAsync(payload!.ContractId, "Contract does not exist.", ct);
        if (!contract.IsInEffectOn(_clock.Today))
            return await DenyAsync(contract.Id, $"Contract is not in effect (status: {contract.Status}).", ct);

        var room = $"{contract.Room!.Building!.Name}-{contract.Room.Number}";
        _db.GateLogs.Add(new GateAccessLog(contract.Id, now, true, "Access granted."));
        await _db.SaveChangesAsync(ct);
        return new GateScanResult(true, "Access granted.", contract.Student!.StudentCode, contract.Student.FullName, room);
    }

    public async Task<List<GateAccessLog>> RecentLogsAsync(int take, CancellationToken ct = default) =>
        await _db.GateLogs.OrderByDescending(l => l.ScannedAtUtc).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);

    /// <summary>
    /// Gate history with filters: granted/denied, a date range (Vietnam time, inclusive) and a student code.
    /// Newest first; each row carries the resident's name and room when the scan matched a contract.
    /// </summary>
    public async Task<List<GateLogDto>> SearchLogsAsync(bool? granted, DateOnly? fromDate, DateOnly? toDate,
        string? studentCode, int take, CancellationToken ct = default)
    {
        var query = _db.GateLogs.AsQueryable();

        if (granted is not null)
        {
            var wanted = granted.Value;
            query = query.Where(l => l.Granted == wanted);
        }
        if (fromDate is not null)
        {
            var fromUtc = StartOfVietnamDayUtc(fromDate.Value);
            query = query.Where(l => l.ScannedAtUtc >= fromUtc);
        }
        if (toDate is not null)
        {
            var toUtc = StartOfVietnamDayUtc(toDate.Value.AddDays(1));
            query = query.Where(l => l.ScannedAtUtc < toUtc);
        }
        if (!string.IsNullOrWhiteSpace(studentCode))
        {
            var code = studentCode.Trim().ToLower();
            var contractIds = await _db.Contracts
                .Where(c => c.Student!.StudentCode.ToLower() == code)
                .Select(c => c.Id)
                .ToListAsync(ct);
            query = query.Where(l => l.ContractId != null && contractIds.Contains(l.ContractId.Value));
        }

        var logs = await query
            .OrderByDescending(l => l.ScannedAtUtc)
            .Take(Math.Clamp(take, 1, 200))
            .ToListAsync(ct);

        var logContractIds = logs.Where(l => l.ContractId != null).Select(l => l.ContractId!.Value).Distinct().ToList();
        var contracts = await _db.Contracts
            .Include(c => c.Student).Include(c => c.Room).ThenInclude(r => r!.Building)
            .Where(c => logContractIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);

        return logs.Select(l =>
        {
            Contract? contract = null;
            if (l.ContractId is not null) contracts.TryGetValue(l.ContractId.Value, out contract);
            var room = contract?.Room is null ? null : $"{contract.Room.Building?.Name}-{contract.Room.Number}";
            return new GateLogDto(l.Id, l.ContractId, l.ScannedAtUtc, l.Granted, l.Reason,
                contract?.Student?.StudentCode, contract?.Student?.FullName, room);
        }).ToList();
    }

    private static DateTime StartOfVietnamDayUtc(DateOnly date) =>
        DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue).AddHours(-VietnamUtcOffsetHours), DateTimeKind.Utc);

    private async Task<GateScanResult> DenyAsync(Guid? contractId, string reason, CancellationToken ct)
    {
        _db.GateLogs.Add(new GateAccessLog(contractId, _clock.UtcNow, false, reason));
        await _db.SaveChangesAsync(ct);
        return new GateScanResult(false, reason, null, null, null);
    }
}
