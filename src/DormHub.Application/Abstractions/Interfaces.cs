using DormHub.Application.Dtos;
using DormHub.Domain;
using DormHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace DormHub.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<Building> Buildings { get; }
    DbSet<Room> Rooms { get; }
    DbSet<Student> Students { get; }
    DbSet<DormApplication> Applications { get; }
    DbSet<Contract> Contracts { get; }
    DbSet<ContractHistory> ContractHistories { get; }
    DbSet<ContractTemplate> ContractTemplates { get; }
    DbSet<ContractFile> ContractFiles { get; }
    DbSet<Invoice> Invoices { get; }
    DbSet<UtilityReading> UtilityReadings { get; }
    DbSet<AppUser> Users { get; }
    DbSet<GateAccessCode> GateAccessCodes { get; }
    DbSet<GateAccessLog> GateLogs { get; }
    DatabaseFacade Database { get; }
    void SetContractRoom(Contract contract, Guid targetRoomId);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Caches the list of rooms with free beds (backed by Redis when configured).</summary>
public interface IVacantRoomCache
{
    Task<List<RoomDto>?> GetAsync(Guid? buildingId, CancellationToken ct = default);
    Task SetAsync(Guid? buildingId, List<RoomDto> rooms, CancellationToken ct = default);
    Task InvalidateAsync(CancellationToken ct = default);

    /// <summary>Gets the current cache version before querying DB so concurrent invalidations cannot be overwritten.</summary>
    Task<string?> GetVersionAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);

    /// <summary>Writes cached rooms under a previously captured version key.</summary>
    Task SetWithVersionAsync(Guid? buildingId, string? version, List<RoomDto> rooms, CancellationToken ct = default) =>
        SetAsync(buildingId, rooms, ct);
}

public interface IClock
{
    DateTime UtcNow { get; }

    /// <summary>Current date in Vietnam time (UTC+7).</summary>
    DateOnly Today => DateOnly.FromDateTime(UtcNow.AddHours(7));
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string hash);
}

public interface ITokenService
{
    (string Token, DateTime ExpiresAtUtc) CreateAccessToken(AppUser user);
}

public record QrPayload(Guid ContractId, DateTime ExpiresAtUtc);

public enum QrValidationResult
{
    Valid,
    Malformed,
    BadSignature,
    Expired
}

public interface IQrTokenService
{
    string Issue(Guid contractId, DateTime expiresAtUtc);
    (QrValidationResult Result, QrPayload? Payload) Validate(string token, DateTime utcNow);
}

public interface IQrImageRenderer
{
    byte[] RenderPng(string content);
}
