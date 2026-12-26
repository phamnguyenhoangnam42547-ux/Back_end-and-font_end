using DormHub.Application.Abstractions;
using DormHub.Application.Dtos;
using DormHub.Application.Services;
using DormHub.Domain;
using DormHub.Domain.Common;
using DormHub.Domain.Entities;
using DormHub.Infrastructure.Caching;
using DormHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DormHub.Tests;

/// <summary>
/// Unit tests for student updates, building/room management, room capacity rules,
/// room transfers, and vacant-room Redis/distributed cache invalidation.
/// </summary>
public class RoomManagementTests
{
    private sealed class SpyVacantRoomCache : IVacantRoomCache
    {
        private readonly VacantRoomCache _inner;
        public int GetCalls { get; private set; }
        public int Hits { get; private set; }
        public int SetCalls { get; private set; }
        public int InvalidateCalls { get; private set; }

        public SpyVacantRoomCache()
        {
            var distributed = new MemoryDistributedCache(
                Options.Create(new MemoryDistributedCacheOptions()));

            _inner = new VacantRoomCache(
                distributed,
                NullLogger<VacantRoomCache>.Instance);
        }

        public async Task<List<RoomDto>?> GetAsync(
            Guid? buildingId,
            CancellationToken ct = default)
        {
            GetCalls++;

            var value = await _inner.GetAsync(buildingId, ct);

            if (value is not null)
                Hits++;

            return value;
        }

        public Task SetAsync(
            Guid? buildingId,
            List<RoomDto> rooms,
            CancellationToken ct = default)
        {
            SetCalls++;
            return _inner.SetAsync(buildingId, rooms, ct);
        }

        public Task InvalidateAsync(CancellationToken ct = default)
        {
            InvalidateCalls++;
            return _inner.InvalidateAsync(ct);
        }
    }

    [Fact]
    public void Room_CanAccept_EnforcesCapacityAndMaintenanceRules()
    {
        var room = new Room(
            Guid.NewGuid(),
            "A101",
            capacity: 2,
            monthlyPrice: 300_000m);

        Assert.True(room.CanAccept(0));
        Assert.True(room.CanAccept(1));
        Assert.False(room.CanAccept(2));

        Assert.Throws<BusinessRuleException>(
            () => room.EnsureCanAccommodate(2));

        room.SetStatus(RoomStatus.Maintenance);

        Assert.False(room.CanAccept(0));

        Assert.Throws<BusinessRuleException>(
            () => room.EnsureCanAccommodate(0));
    }

    [Fact]
    public async Task Building_CreateAndUpdate_RejectsDuplicateNames()
    {
        var f = new TestFixture();

        var blockA = await f.Rooms.CreateBuildingAsync(
            new CreateBuildingRequest("Block A", "Khu Tay"));

        var blockB = await f.Rooms.CreateBuildingAsync(
            new CreateBuildingRequest("Block B", "Khu Dong"));

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Rooms.CreateBuildingAsync(
                new CreateBuildingRequest("block a", "Dup")));

        var updated = await f.Rooms.UpdateBuildingAsync(
            blockB.Id,
            new UpdateBuildingRequest("Block B2", "Khu Nam"));

        Assert.Equal("Block B2", updated.Name);
        Assert.Equal("Khu Nam", updated.Address);

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Rooms.UpdateBuildingAsync(
                blockB.Id,
                new UpdateBuildingRequest("Block A", null)));

        await Assert.ThrowsAsync<NotFoundException>(() =>
            f.Rooms.UpdateBuildingAsync(
                Guid.NewGuid(),
                new UpdateBuildingRequest("Missing", null)));
    }

    [Fact]
    public async Task Student_Update_ChangesProfileDetails()
    {
        var f = new TestFixture();

        var created = await f.Students.CreateAsync(
            new CreateStudentRequest(
                "SV100",
                "Nguyen An",
                "old@dthu.edu.vn",
                "0900",
                "secret1"));

        var updated = await f.Students.UpdateAsync(
            created.Id,
            new UpdateStudentRequest(
                "Nguyen Van An",
                "new@dthu.edu.vn",
                "0911223344"));

        Assert.Equal("SV100", updated.StudentCode);
        Assert.Equal("Nguyen Van An", updated.FullName);
        Assert.Equal("new@dthu.edu.vn", updated.Email);
        Assert.Equal("0911223344", updated.Phone);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            f.Students.UpdateAsync(
                Guid.NewGuid(),
                new UpdateStudentRequest("No One", null, null)));
    }

    [Fact]
    public async Task UpdateRoom_AllowsChangingMonthlyPrice_AndRejectsNegativePrice()
    {
        var f = new TestFixture();

        var room = await f.AddRoomAsync(
            capacity: 4,
            price: 300_000m,
            number: "B101");

        var updated = await f.Rooms.UpdateAsync(
            room.Id,
            new UpdateRoomRequest(null, null, 350_000m));

        Assert.Equal(350_000m, updated.MonthlyPrice);

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Rooms.UpdateAsync(
                room.Id,
                new UpdateRoomRequest(null, null, -10_000m)));
    }

    [Fact]
    public async Task TransferRoom_MovesResidentAndUpdatesBothRoomsOccupancy()
    {
        var f = new TestFixture();

        var room1 = await f.AddRoomAsync(
            capacity: 2,
            number: "A101");

        var room2 = await f.AddRoomAsync(
            capacity: 2,
            number: "A102");

        var student = await f.AddStudentAsync("SV001");

        var contract = await f.AssignAsync(student.Id, room1.Id);

        var transferred = await f.Rooms.TransferRoomAsync(
            new TransferRoomRequest(contract.Id, room2.Id));

        Assert.Equal(room2.Id, transferred.RoomId);
        Assert.Equal("A102", transferred.RoomNumber);

        Assert.Equal(0, (await f.Rooms.GetAsync(room1.Id)).Occupied);
        Assert.Equal(1, (await f.Rooms.GetAsync(room2.Id)).Occupied);

        var residents = await f.Rooms.ListResidentsAsync(room2.Id);
        var resident = Assert.Single(residents);

        Assert.Equal("SV001", resident.StudentCode);
    }

    [Fact]
    public async Task TransferRoom_RejectsFullRoom_MaintenanceRoom_SameRoom_AndTerminatedContract()
    {
        var f = new TestFixture();

        var room1 = await f.AddRoomAsync(
            capacity: 2,
            number: "A101");

        var fullRoom = await f.AddRoomAsync(
            capacity: 1,
            number: "A102");

        var maintRoom = await f.AddRoomAsync(
            capacity: 2,
            number: "A103");

        await f.Rooms.UpdateAsync(
            maintRoom.Id,
            new UpdateRoomRequest(null, RoomStatus.Maintenance));

        var s1 = await f.AddStudentAsync("SV001");
        var s2 = await f.AddStudentAsync("SV002");

        var c1 = await f.AssignAsync(s1.Id, room1.Id);

        await f.AssignAsync(s2.Id, fullRoom.Id);

        var fullEx = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Rooms.TransferRoomAsync(
                new TransferRoomRequest(c1.Id, fullRoom.Id)));

        Assert.Contains("đầy", fullEx.Message);

        var maintEx = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Rooms.TransferRoomAsync(
                new TransferRoomRequest(c1.Id, maintRoom.Id)));

        Assert.Contains("bảo trì", maintEx.Message);

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Rooms.TransferRoomAsync(
                new TransferRoomRequest(c1.Id, room1.Id)));

        await f.Contracts.TerminateAsync(c1.Id);

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Rooms.TransferRoomAsync(
                new TransferRoomRequest(c1.Id, fullRoom.Id)));
    }

    [Fact]
    public async Task VacantRoomCache_CachesReadsAndInvalidatesOnAssignTransferAndTerminate()
    {
        var f = new TestFixture();
        var cache = new SpyVacantRoomCache();

        var dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var db = new AppDbContext(
            dbOptions,
            f.Clock,
            f.Qr,
            cache);

        var rooms = new RoomService(
            db,
            f.Clock,
            cache,
            NullLogger<RoomService>.Instance);

        var contracts = new ContractService(
            db,
            f.Clock,
            f.Qr,
            new FakeQrRenderer());

        var building = await rooms.CreateBuildingAsync(
            new CreateBuildingRequest("Block A", null));

        var room1 = await rooms.CreateRoomAsync(
            new CreateRoomRequest(building.Id, "A101", 1, 300_000m));

        var room2 = await rooms.CreateRoomAsync(
            new CreateRoomRequest(building.Id, "A102", 1, 300_000m));

        var student = new Student(
            "SV001",
            "Student SV001",
            null,
            null);

        db.Students.Add(student);
        await db.SaveChangesAsync();

        var invalidationsBefore = cache.InvalidateCalls;

        // First vacant query misses and populates cache; second hits cache.
        var first = await rooms.ListAsync(
            onlyWithVacancy: true,
            null);

        var second = await rooms.ListAsync(
            onlyWithVacancy: true,
            null);

        Assert.Equal(2, first.Count);
        Assert.Equal(2, second.Count);
        Assert.Equal(1, cache.SetCalls);
        Assert.Equal(1, cache.Hits);

        // Create a pending contract.
        var contract = await contracts.CreateAsync(
            new CreateContractRequest(
                student.Id,
                room1.Id,
                f.Today,
                f.Today.AddMonths(3)));

        // Staff confirms the contract.
        await contracts.ConfirmByStaffAsync(contract.Id);

        // Student confirms the contract, making it Active.
        contract = await contracts.ConfirmByStudentAsync(
            contract.Id,
            student.Id);

        Assert.Equal(ContractStatus.Active, contract.Status);

        Assert.True(
            contract.StartDate <= f.Today,
            $"StartDate={contract.StartDate}, Today={f.Today}");

        Assert.True(
            contract.EndDate >= f.Today,
            $"EndDate={contract.EndDate}, Today={f.Today}");

        // Assigning student invalidates cache so room1 disappears immediately.
        Assert.True(cache.InvalidateCalls > invalidationsBefore);

        var afterAssignInvalidations = cache.InvalidateCalls;

        var afterAssign = await rooms.ListAsync(
            onlyWithVacancy: true,
            null);

        Assert.Single(afterAssign);
        Assert.Equal(room2.Id, afterAssign[0].Id);

        // Transferring student invalidates cache so room1 becomes vacant
        // and room2 becomes full.
        await rooms.TransferRoomAsync(
            new TransferRoomRequest(contract.Id, room2.Id));

        Assert.True(cache.InvalidateCalls > afterAssignInvalidations);

        var afterTransferInvalidations = cache.InvalidateCalls;

        var afterTransfer = await rooms.ListAsync(
            onlyWithVacancy: true,
            null);

        Assert.Single(afterTransfer);
        Assert.Equal(room1.Id, afterTransfer[0].Id);

        // Terminating contract invalidates cache so both rooms are vacant again.
        await contracts.TerminateAsync(contract.Id);

        Assert.True(cache.InvalidateCalls > afterTransferInvalidations);

        var afterTerminate = await rooms.ListAsync(
            onlyWithVacancy: true,
            null);

        Assert.Equal(2, afterTerminate.Count);
    }
}
