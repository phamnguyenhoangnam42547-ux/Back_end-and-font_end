using DormHub.Application.Abstractions;
using DormHub.Domain;
using DormHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DormHub.Infrastructure.Persistence;

/// <summary>
/// Keeps <see cref="GateAccessCode"/> records and the vacant-room cache synchronized
/// whenever contracts, rooms, or buildings are persisted—without modifying <c>Contract</c>
/// or <c>ContractService</c>.
/// </summary>
internal static class RoomAndGateSyncHook
{
    public static async Task<bool> BeforeSaveAsync(
        AppDbContext db,
        IClock? clock,
        IQrTokenService? qr,
        CancellationToken ct)
    {
        var invalidateVacantCache = false;

        var roomOrBuildingChanged = db.ChangeTracker.Entries<Room>()
            .Any(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            || db.ChangeTracker.Entries<Building>()
            .Any(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);

        if (roomOrBuildingChanged)
            invalidateVacantCache = true;

        var contractEntries = db.ChangeTracker.Entries<Contract>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified)
            .ToList();

        if (contractEntries.Count == 0)
            return invalidateVacantCache;

        var now = clock?.UtcNow ?? DateTime.UtcNow;

        foreach (var entry in contractEntries)
        {
            var contract = entry.Entity;

            if (entry.State == EntityState.Added)
            {
                invalidateVacantCache = true;
                if (qr is not null && contract.Status == ContractStatus.Active)
                {
                    var alreadyTracked = db.ChangeTracker.Entries<GateAccessCode>()
                        .Any(g => g.Entity.ContractId == contract.Id);
                    if (!alreadyTracked)
                    {
                        var expires = contract.QrExpiresAtUtc();
                        db.GateAccessCodes.Add(new GateAccessCode(
                            contract.Id, qr.Issue(contract.Id, expires), expires, now));
                    }
                }
                continue;
            }

            // Modified contract
            var statusProp = entry.Property(c => c.Status);
            var endDateProp = entry.Property(c => c.EndDate);
            var roomIdProp = entry.Property(c => c.RoomId);

            if (roomIdProp.IsModified)
                invalidateVacantCache = true;

            if (contract.Status is ContractStatus.Terminated or ContractStatus.Expired or ContractStatus.Rejected)
            {
                if (statusProp.IsModified)
                    invalidateVacantCache = true;

                var existingCode = await db.GateAccessCodes
                    .FirstOrDefaultAsync(g => g.ContractId == contract.Id, ct);
                existingCode?.Revoke(now);
            }
            else if (contract.Status == ContractStatus.Active && (statusProp.IsModified || endDateProp.IsModified) && qr is not null)
            {
                var newExpires = contract.QrExpiresAtUtc();
                var newToken = qr.Issue(contract.Id, newExpires);
                var existingCode = await db.GateAccessCodes
                    .FirstOrDefaultAsync(g => g.ContractId == contract.Id, ct);
                if (existingCode is null)
                {
                    db.GateAccessCodes.Add(new GateAccessCode(contract.Id, newToken, newExpires, now));
                }
                else if (!existingCode.IsRevoked && endDateProp.IsModified)
                {
                    existingCode.UpdateExpiry(newToken, newExpires, now);
                }
            }
        }

        return invalidateVacantCache;
    }
}
