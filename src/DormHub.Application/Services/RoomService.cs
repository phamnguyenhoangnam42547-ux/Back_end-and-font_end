
using System.Data;
using DormHub.Application.Abstractions;
using DormHub.Application.Dtos;
using DormHub.Domain;
using DormHub.Domain.Common;
using DormHub.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DormHub.Application.Services;

public class RoomService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly IVacantRoomCache? _vacantRoomCache;
    private readonly ILogger<RoomService>? _logger;

    public RoomService(
        IAppDbContext db,
        IClock clock,
        IVacantRoomCache? vacantRoomCache = null,
        ILogger<RoomService>? logger = null)
    {
        _db = db;
        _clock = clock;
        _vacantRoomCache = vacantRoomCache;
        _logger = logger;
    }

    public async Task<BuildingDto> CreateBuildingAsync(
        CreateBuildingRequest request,
        CancellationToken ct = default)
    {
        var name = request.Name?.Trim() ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(name) &&
            await _db.Buildings.AnyAsync(
                b => b.Name.ToLower() == name.ToLower(), ct))
        {
            throw new BusinessRuleException($"Tòa nhà {name} đã tồn tại.");
        }

        var building = new Building(request.Name ?? string.Empty, request.Address);
        _db.Buildings.Add(building);
        await _db.SaveChangesAsync(ct);

        return new BuildingDto(building.Id, building.Name, building.Address);
    }

    public async Task<BuildingDto> UpdateBuildingAsync(
        Guid id,
        UpdateBuildingRequest request,
        CancellationToken ct = default)
    {
        var building = await _db.Buildings.FirstOrDefaultAsync(b => b.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy tòa nhà.");

        var name = request.Name?.Trim() ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(name) &&
            await _db.Buildings.AnyAsync(
                b => b.Id != id && b.Name.ToLower() == name.ToLower(), ct))
        {
            throw new BusinessRuleException($"Tòa nhà {name} đã tồn tại.");
        }

        building.Update(request.Name ?? string.Empty, request.Address);
        await _db.SaveChangesAsync(ct);
        await InvalidateVacantCacheAsync(ct);

        return new BuildingDto(building.Id, building.Name, building.Address);
    }

    public async Task<List<BuildingDto>> ListBuildingsAsync(
        CancellationToken ct = default) =>
        await _db.Buildings
            .OrderBy(b => b.Name)
            .Select(b => new BuildingDto(b.Id, b.Name, b.Address))
            .ToListAsync(ct);

    public async Task<RoomDto> CreateRoomAsync(
        CreateRoomRequest request,
        CancellationToken ct = default)
    {
        if (!await _db.Buildings.AnyAsync(b => b.Id == request.BuildingId, ct))
            throw new NotFoundException("Không tìm thấy tòa nhà.");

        if (await _db.Rooms.AnyAsync(
            r => r.BuildingId == request.BuildingId &&
                 r.Number == request.Number.Trim(), ct))
        {
            throw new BusinessRuleException(
                $"Phòng {request.Number} đã tồn tại trong tòa nhà này.");
        }

        var room = new Room(
            request.BuildingId,
            request.Number,
            request.Capacity,
            request.MonthlyPrice);

        _db.Rooms.Add(room);
        await _db.SaveChangesAsync(ct);
        await InvalidateVacantCacheAsync(ct);

        return await GetAsync(room.Id, ct);
    }

    public async Task<List<RoomDto>> ListAsync(
        bool onlyWithVacancy,
        Guid? buildingId,
        CancellationToken ct = default)
    {
        if (onlyWithVacancy && _vacantRoomCache is not null)
        {
            var cached = await _vacantRoomCache.GetAsync(buildingId, ct);

            if (cached is not null)
                return cached;
        }

        var today = _clock.Today;
        var query = _db.Rooms.AsQueryable();

        if (buildingId is not null)
            query = query.Where(r => r.BuildingId == buildingId);

        var rooms = await query
            .OrderBy(r => r.Building!.Name)
            .ThenBy(r => r.Number)
            .Select(r => new RoomDto(
                r.Id,
                r.Building!.Name,
                r.Number,
                r.Capacity,
                _db.Contracts.Count(c =>
                    c.RoomId == r.Id &&
                    (c.Status == ContractStatus.Active ||
                     c.Status == ContractStatus.PendingStaffConfirmation ||
                     c.Status == ContractStatus.PendingStudentConfirmation) &&
                    c.EndDate >= today),
                r.MonthlyPrice,
                r.Status))
            .ToListAsync(ct);

        if (!onlyWithVacancy)
            return rooms;

        var vacant = rooms
            .Where(r =>
                r.Status == RoomStatus.Available &&
                r.Occupied < r.Capacity)
            .ToList();

        if (_vacantRoomCache is not null)
            await _vacantRoomCache.SetAsync(buildingId, vacant, ct);

        return vacant;
    }

    public async Task<RoomDto> GetAsync(
        Guid id,
        CancellationToken ct = default)
    {
        var today = _clock.Today;

        return await _db.Rooms
            .Where(r => r.Id == id)
            .Select(r => new RoomDto(
                r.Id,
                r.Building!.Name,
                r.Number,
                r.Capacity,
                _db.Contracts.Count(c =>
                    c.RoomId == r.Id &&
                    (c.Status == ContractStatus.Active ||
                     c.Status == ContractStatus.PendingStaffConfirmation ||
                     c.Status == ContractStatus.PendingStudentConfirmation) &&
                    c.EndDate >= today),
                r.MonthlyPrice,
                r.Status))
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy phòng.");
    }

    public async Task<RoomDto> UpdateAsync(
        Guid id,
        UpdateRoomRequest request,
        CancellationToken ct = default)
    {
        var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy phòng.");

        var today = _clock.Today;

        if (request.Capacity is not null)
        {
            var occupied = await _db.Contracts.CountAsync(
                c => c.RoomId == id &&
                     (c.Status == ContractStatus.Active ||
                      c.Status == ContractStatus.PendingStaffConfirmation ||
                      c.Status == ContractStatus.PendingStudentConfirmation) &&
                     c.EndDate >= today,
                ct);

            room.ChangeCapacity(request.Capacity.Value, occupied);
        }

        if (request.Status is not null)
            room.SetStatus(request.Status.Value);

        if (request.MonthlyPrice is not null)
            room.ChangeMonthlyPrice(request.MonthlyPrice.Value);

        await _db.SaveChangesAsync(ct);
        await InvalidateVacantCacheAsync(ct);

        return await GetAsync(id, ct);
    }

    public async Task<List<RoomResidentDto>> ListResidentsAsync(
        Guid roomId,
        CancellationToken ct = default)
    {
        if (!await _db.Rooms.AnyAsync(r => r.Id == roomId, ct))
            throw new NotFoundException("Không tìm thấy phòng.");

        var today = _clock.Today;

        return await _db.Contracts
            .Where(c =>
                c.RoomId == roomId &&
                c.Status == ContractStatus.Active &&
                c.EndDate >= today)
            .OrderBy(c => c.Student!.StudentCode)
            .Select(c => new RoomResidentDto(
                c.Id,
                c.StudentId,
                c.Student!.StudentCode,
                c.Student.FullName,
                c.StartDate,
                c.EndDate))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Transfers a student with an effective contract to another available room with capacity.
    /// Runs in a serializable transaction on relational databases and clears the vacant-room cache.
    /// </summary>
    public async Task<ContractDto> TransferRoomAsync(
        TransferRoomRequest request,
        CancellationToken ct = default)
    {
        var useTransaction = _db.Database.IsRelational();

        var tx = useTransaction
            ? await _db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, ct)
            : null;

        try
        {
            var today = _clock.Today;

            var contract = await _db.Contracts
                .Include(c => c.Student)
                .FirstOrDefaultAsync(c => c.Id == request.ContractId, ct)
                ?? throw new NotFoundException("Không tìm thấy hợp đồng.");

            if (!contract.IsInEffectOn(today))
                throw new BusinessRuleException(
                    "Chỉ hợp đồng đang hiệu lực mới được chuyển phòng.");

            var targetRoom = await _db.Rooms
                .Include(r => r.Building)
                .FirstOrDefaultAsync(r => r.Id == request.TargetRoomId, ct)
                ?? throw new NotFoundException("Không tìm thấy phòng đích.");

            if (targetRoom.Id == contract.RoomId)
                throw new BusinessRuleException(
                    "Sinh viên đã được xếp vào phòng này.");

            var targetOccupied = await _db.Contracts.CountAsync(
                c => c.RoomId == targetRoom.Id &&
                     (c.Status == ContractStatus.Active ||
                      c.Status == ContractStatus.PendingStaffConfirmation ||
                      c.Status == ContractStatus.PendingStudentConfirmation) &&
                     c.EndDate >= today,
                ct);

            targetRoom.EnsureCanAccommodate(targetOccupied);

            var previousRoomId = contract.RoomId;

            _db.SetContractRoom(contract, targetRoom.Id);

            await _db.SaveChangesAsync(ct);

            if (tx is not null)
                await tx.CommitAsync(ct);

            await InvalidateVacantCacheAsync(ct);

            _logger?.LogInformation(
                "Transferred contract {ContractId} (student {StudentCode}) from room {OldRoomId} to room {NewRoomId} ({RoomNumber})",
                contract.Id,
                contract.Student?.StudentCode,
                previousRoomId,
                targetRoom.Id,
                targetRoom.Number);

            return await _db.Contracts
                .Where(c => c.Id == contract.Id)
                .Select(c => new ContractDto(
                    c.Id,
                    c.StudentId,
                    c.Student!.StudentCode,
                    c.Student.FullName,
                    c.RoomId,
                    c.Room!.Building!.Name,
                    c.Room.Number,
                    c.StartDate,
                    c.EndDate,
                    c.Status,
                    c.TerminatedOn))
                .FirstAsync(ct);
        }
        finally
        {
            if (tx is not null)
                await tx.DisposeAsync();
        }
    }

    private Task InvalidateVacantCacheAsync(CancellationToken ct) =>
        _vacantRoomCache is null
            ? Task.CompletedTask
            : _vacantRoomCache.InvalidateAsync(ct);
}
