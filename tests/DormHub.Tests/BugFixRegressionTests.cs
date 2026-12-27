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

public class BugFixRegressionTests
{
    private static (AppDbContext Db, FakeClock Clock, RoomService Rooms, ContractService Contracts, BillingService Billing, DashboardService Dashboard, GateService Gate, VacantRoomCache Cache) CreateEnv()
    {
        var f = new TestFixture();
        var distributed = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var cache = new VacantRoomCache(distributed, NullLogger<VacantRoomCache>.Instance);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options, f.Clock, f.Qr, cache);
        var rooms = new RoomService(db, f.Clock, cache, NullLogger<RoomService>.Instance);
        var contracts = new ContractService(db, f.Clock, f.Qr, new FakeQrRenderer());
        var billing = new BillingService(db, f.Clock, NullLogger<BillingService>.Instance);
        var dashboard = new DashboardService(db, f.Clock);
        var gate = new GateService(db, f.Clock, f.Qr);
        return (db, f.Clock, rooms, contracts, billing, dashboard, gate, cache);
    }

    [Fact]
    public async Task Billing_OnlyChargesActiveAndExpiredContracts_NotPendingOrRejected()
    {
        var (db, clock, rooms, contracts, billing, _, _, _) = CreateEnv();
        using var _ = db;
        var today = ((IClock)clock).Today;
        var b = await rooms.CreateBuildingAsync(new CreateBuildingRequest("Block A", null));
        var r = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A101", 4, 300_000m));
        var sActive = new Student("SV001", "Active Student", null, null);
        var sPending = new Student("SV002", "Pending Student", null, null);
        var sRejected = new Student("SV003", "Rejected Student", null, null);
        db.Students.AddRange(sActive, sPending, sRejected);
        await db.SaveChangesAsync();

        var c1 = await contracts.CreateAsync(new CreateContractRequest(sActive.Id, r.Id, today, today.AddMonths(3)));
        await contracts.ConfirmByStaffAsync(c1.Id);
        await contracts.ConfirmByStudentAsync(c1.Id, sActive.Id);

        await contracts.CreateAsync(new CreateContractRequest(sPending.Id, r.Id, today, today.AddMonths(3)));

        var c3 = await contracts.CreateAsync(new CreateContractRequest(sRejected.Id, r.Id, today, today.AddMonths(3)));
        await contracts.ConfirmByStaffAsync(c3.Id);
        await contracts.RejectByStudentAsync(c3.Id, sRejected.Id, "Changed mind");

        var invoices = await billing.GenerateForRoomAsync(new GenerateInvoicesRequest(r.Id, today.Month, today.Year, 150m, 3m));

        var only = Assert.Single(invoices);
        Assert.Equal("SV001", only.StudentCode);
        Assert.Equal(375_000m, only.ElectricAmount);
        Assert.Equal(30_000m, only.WaterAmount);
    }

    [Fact]
    public async Task Billing_UsesSignedContractMonthlyPrice_NotUpdatedRoomPrice()
    {
        var (db, clock, rooms, contracts, billing, _, _, _) = CreateEnv();
        using var _ = db;
        var today = ((IClock)clock).Today;
        var b = await rooms.CreateBuildingAsync(new CreateBuildingRequest("Block A", null));
        var r = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A101", 2, 300_000m));
        var s = new Student("SV001", "Student 1", null, null);
        db.Students.Add(s);
        await db.SaveChangesAsync();

        var c = await contracts.CreateAsync(new CreateContractRequest(s.Id, r.Id, today, today.AddMonths(6)));
        await contracts.ConfirmByStaffAsync(c.Id);
        await contracts.ConfirmByStudentAsync(c.Id, s.Id);

        await rooms.UpdateAsync(r.Id, new UpdateRoomRequest(null, null, 500_000m));

        var preview = await billing.PreviewAsync(new GenerateInvoicesRequest(r.Id, today.Month, today.Year, 50m, 1m));
        var invoices = await billing.GenerateForRoomAsync(new GenerateInvoicesRequest(r.Id, today.Month, today.Year, 50m, 1m));

        Assert.Equal(300_000m, preview.Shares[0].RoomFee);
        Assert.Equal(300_000m, invoices[0].RoomFee);
    }

    [Fact]
    public async Task RejectedContract_InvalidatesVacantCache_AndDoesNotLeaveActiveQr()
    {
        var (db, clock, rooms, contracts, _, _, _, _) = CreateEnv();
        using var _ = db;
        var today = ((IClock)clock).Today;
        var b = await rooms.CreateBuildingAsync(new CreateBuildingRequest("Block A", null));
        var r = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A101", 1, 300_000m));
        var s = new Student("SV001", "Student 1", null, null);
        db.Students.Add(s);
        await db.SaveChangesAsync();

        var c = await contracts.CreateAsync(new CreateContractRequest(s.Id, r.Id, today, today.AddMonths(3)));
        // No QR code should be pre-issued before confirmation
        Assert.Empty(await db.GateAccessCodes.Where(g => g.ContractId == c.Id).ToListAsync());

        await contracts.ConfirmByStaffAsync(c.Id);
        Assert.Empty(await rooms.ListAsync(onlyWithVacancy: true, b.Id));

        await contracts.RejectByStudentAsync(c.Id, s.Id, "Not suitable");

        var afterReject = await rooms.ListAsync(onlyWithVacancy: true, b.Id);
        Assert.Single(afterReject);
        Assert.Equal(r.Id, afterReject[0].Id);
        Assert.Empty(await db.GateAccessCodes.Where(g => g.ContractId == c.Id && !g.IsRevoked).ToListAsync());
    }

    [Fact]
    public async Task Billing_BlocksDuplicateRoomInvoiceAfterResidentTransfer()
    {
        var (db, clock, rooms, contracts, billing, _, _, _) = CreateEnv();
        using var _ = db;
        var today = ((IClock)clock).Today;
        var b = await rooms.CreateBuildingAsync(new CreateBuildingRequest("Block A", null));
        var r1 = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A101", 2, 300_000m));
        var r2 = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A102", 2, 300_000m));
        var s1 = new Student("SV001", "Student 1", null, null);
        var s2 = new Student("SV002", "Student 2", null, null);
        db.Students.AddRange(s1, s2);
        await db.SaveChangesAsync();

        var c1 = await contracts.CreateAsync(new CreateContractRequest(s1.Id, r1.Id, today, today.AddMonths(3)));
        await contracts.ConfirmByStaffAsync(c1.Id);
        await contracts.ConfirmByStudentAsync(c1.Id, s1.Id);

        await billing.GenerateForRoomAsync(new GenerateInvoicesRequest(r1.Id, today.Month, today.Year, 100m, 10m));

        await rooms.TransferRoomAsync(new TransferRoomRequest(c1.Id, r2.Id));
        var c2 = await contracts.CreateAsync(new CreateContractRequest(s2.Id, r1.Id, today, today.AddMonths(3)));
        await contracts.ConfirmByStaffAsync(c2.Id);
        await contracts.ConfirmByStudentAsync(c2.Id, s2.Id);

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            billing.GenerateForRoomAsync(new GenerateInvoicesRequest(r1.Id, today.Month, today.Year, 100m, 10m)));
    }

    [Fact]
    public async Task OverduePendingContract_CannotBeConfirmed_AndIsExpiredByWorker()
    {
        var (db, clock, rooms, contracts, _, _, _, _) = CreateEnv();
        using var _ = db;
        var today = ((IClock)clock).Today;
        var b = await rooms.CreateBuildingAsync(new CreateBuildingRequest("Block A", null));
        var r = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A101", 1, 300_000m));
        var s = new Student("SV001", "Student 1", null, null);
        db.Students.Add(s);
        await db.SaveChangesAsync();

        var c = await contracts.CreateAsync(new CreateContractRequest(s.Id, r.Id, today, today.AddDays(40)));
        clock.UtcNow = clock.UtcNow.AddDays(50);

        await Assert.ThrowsAsync<BusinessRuleException>(() => contracts.ConfirmByStaffAsync(c.Id));
        Assert.Equal(1, await contracts.ExpireOverdueAsync());
        Assert.Equal(ContractStatus.Expired, (await contracts.GetAsync(c.Id)).Status);
    }

    [Fact]
    public async Task GetMyAccessCode_RejectsFutureStartDateContract()
    {
        var (db, clock, rooms, contracts, _, _, gate, _) = CreateEnv();
        using var _ = db;
        var today = ((IClock)clock).Today;
        var b = await rooms.CreateBuildingAsync(new CreateBuildingRequest("Block A", null));
        var r = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A101", 2, 300_000m));
        var s = new Student("SV001", "Future Student", null, null);
        db.Students.Add(s);
        await db.SaveChangesAsync();

        var c = await contracts.CreateAsync(new CreateContractRequest(s.Id, r.Id, today.AddDays(7), today.AddMonths(3)));
        await contracts.ConfirmByStaffAsync(c.Id);
        await contracts.ConfirmByStudentAsync(c.Id, s.Id);

        await Assert.ThrowsAsync<NotFoundException>(() => gate.GetMyAccessCodeAsync(s.Id));
    }

    [Fact]
    public async Task DashboardOccupancy_MatchesRoomServiceWithPendingContracts()
    {
        var (db, clock, rooms, contracts, _, dashboard, _, _) = CreateEnv();
        using var _ = db;
        var today = ((IClock)clock).Today;
        var b = await rooms.CreateBuildingAsync(new CreateBuildingRequest("Block A", null));
        var r = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A101", 1, 300_000m));
        var s = new Student("SV001", "Pending Student", null, null);
        db.Students.Add(s);
        await db.SaveChangesAsync();

        await contracts.CreateAsync(new CreateContractRequest(s.Id, r.Id, today, today.AddMonths(3)));

        var roomDto = await rooms.GetAsync(r.Id);
        var dash = await dashboard.GetAsync(today.Year);

        Assert.Equal(roomDto.Occupied, dash.OccupiedBeds);
        Assert.Equal(0, dash.VacantRooms);
        Assert.Equal(0, dash.ActiveContracts);
    }

    [Fact]
    public async Task TransferRoom_PreservesContractNumber_AndRecordsHistory()
    {
        var (db, clock, rooms, contracts, _, _, _, _) = CreateEnv();
        using var _ = db;
        var today = ((IClock)clock).Today;
        var manager = new AppUser("manager", "hash", UserRole.Manager);
        db.Users.Add(manager);
        var b = await rooms.CreateBuildingAsync(new CreateBuildingRequest("Block A", null));
        var r1 = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A101", 2, 300_000m));
        var r2 = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A102", 2, 450_000m));
        var s = new Student("SV001", "Student 1", null, null);
        db.Students.Add(s);
        await db.SaveChangesAsync();

        var c = await contracts.CreateAsync(new CreateContractRequest(s.Id, r1.Id, today, today.AddMonths(3)));
        await contracts.ConfirmByStaffAsync(c.Id);
        await contracts.ConfirmByStudentAsync(c.Id, s.Id);

        var transferred = await rooms.TransferRoomAsync(new TransferRoomRequest(c.Id, r2.Id), actorId: manager.Id);
        var history = await contracts.GetHistoryAsync(c.Id);

        Assert.Equal(c.ContractNumber, transferred.ContractNumber);
        Assert.Contains(history, h => h.Action == ContractAction.Transferred
                                      && h.PerformedBy == "manager"
                                      && h.Note != null
                                      && h.Note.StartsWith("Chuyển từ phòng A101 sang phòng A102"));
        var doc = await contracts.GetDocumentAsync(c.Id, s.Id);
        Assert.Equal(450_000m, doc.MonthlyPrice);
    }

    [Fact]
    public async Task CreateRoom_NullNumber_AndWhitespaceTerminateReason_ThrowBusinessRuleException()
    {
        var (db, clock, rooms, contracts, _, _, _, _) = CreateEnv();
        using var _ = db;
        var today = ((IClock)clock).Today;
        var b = await rooms.CreateBuildingAsync(new CreateBuildingRequest("Block A", null));

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, null!, 4, 300_000m)));

        var r = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A101", 2, 300_000m));
        var s = new Student("SV001", "Student 1", null, null);
        db.Students.Add(s);
        await db.SaveChangesAsync();

        var c = await contracts.CreateAsync(new CreateContractRequest(s.Id, r.Id, today, today.AddMonths(3)));
        await contracts.ConfirmByStaffAsync(c.Id);
        await contracts.ConfirmByStudentAsync(c.Id, s.Id);

        await Assert.ThrowsAsync<BusinessRuleException>(() => contracts.TerminateAsync(c.Id, "      "));
    }

    [Fact]
    public async Task Login_TrimsUsername()
    {
        var f = new TestFixture();
        await f.Students.CreateAsync(new CreateStudentRequest("SV001", "An", null, null, "secret1"));

        var res = await f.Auth.LoginAsync(new LoginRequest("  SV001  ", "secret1"));
        Assert.Equal("Student", res.Role);
    }

    [Fact]
    public async Task VacantRoomCache_DoesNotOverwriteNewVersionWithStaleData()
    {
        var distributed = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var cache = new VacantRoomCache(distributed, NullLogger<VacantRoomCache>.Instance);

        var oldVersion = await cache.GetVersionAsync();
        await cache.InvalidateAsync(); // simulates concurrent write bumping version

        await cache.SetWithVersionAsync(null, oldVersion, new List<RoomDto>());

        // Reading current version must still miss instead of returning the stale list!
        Assert.Null(await cache.GetAsync(null));
    }

    [Fact]
    public async Task StudentService_ReturnsCurrentRoom_ForPendingActiveTransferredAndUnassigned()
    {
        var f = new TestFixture();
        var r1 = await f.AddRoomAsync(2, number: "A101");
        var r2 = await f.AddRoomAsync(2, number: "A102");
        var sAssigned = await f.Students.CreateAsync(new CreateStudentRequest("SV001", "An", null, null, "secret1"));
        var sFree = await f.Students.CreateAsync(new CreateStudentRequest("SV002", "Binh", null, null, "secret1"));

        // Initially no room
        Assert.Null((await f.Students.GetAsync(sAssigned.Id)).RoomNumber);

        // Immediately after room assignment (PendingStaffConfirmation), room is shown
        var contract = await f.Contracts.CreateAsync(
            new CreateContractRequest(sAssigned.Id, r1.Id, f.Today, f.Today.AddMonths(3)));
        var pending = await f.Students.GetAsync(sAssigned.Id);
        Assert.Equal("A101", pending.RoomNumber);
        Assert.Equal("Block A", pending.Building);
        Assert.Equal(ContractStatus.PendingStaffConfirmation, pending.ContractStatus);

        // After two-step confirmation -> Active
        await f.Contracts.ConfirmByStaffAsync(contract.Id);
        await f.Contracts.ConfirmByStudentAsync(contract.Id, sAssigned.Id);
        var list = await f.Students.ListAsync(null);
        var active = list.Single(s => s.Id == sAssigned.Id);
        Assert.Equal("A101", active.RoomNumber);
        Assert.Equal(ContractStatus.Active, active.ContractStatus);
        Assert.Null(list.Single(s => s.Id == sFree.Id).RoomNumber);

        // After transfer -> new room A102
        await f.Rooms.TransferRoomAsync(new TransferRoomRequest(contract.Id, r2.Id));
        Assert.Equal("A102", (await f.Students.GetAsync(sAssigned.Id)).RoomNumber);

        // After termination -> no room
        await f.Contracts.TerminateAsync(contract.Id);
        Assert.Null((await f.Students.GetAsync(sAssigned.Id)).RoomNumber);
    }

    [Fact]
    public async Task StaffCancel_PendingStaffContract_FreesBedAndInvalidatesCache()
    {
        var (db, clock, rooms, contracts, _, _, _, _) = CreateEnv();
        using var _ = db;
        var today = ((IClock)clock).Today;
        var manager = new AppUser("manager", "hash", UserRole.Manager);
        db.Users.Add(manager);
        var b = await rooms.CreateBuildingAsync(new CreateBuildingRequest("Block A", null));
        var r = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A101", 1, 300_000m));
        var s = new Student("SV001", "Mistaken Student", null, null);
        db.Students.Add(s);
        await db.SaveChangesAsync();

        var c = await contracts.CreateAsync(new CreateContractRequest(s.Id, r.Id, today, today.AddMonths(3)));
        Assert.Empty(await rooms.ListAsync(onlyWithVacancy: true, b.Id));

        var cancelled = await contracts.CancelByStaffAsync(c.Id, "Xếp nhầm phòng", actorId: manager.Id);
        Assert.Equal(ContractStatus.Rejected, cancelled.Status);

        var vacant = await rooms.ListAsync(onlyWithVacancy: true, b.Id);
        Assert.Single(vacant);
        Assert.Equal(r.Id, vacant[0].Id);

        var history = await contracts.GetHistoryAsync(c.Id);
        Assert.Contains(history, h => h.Action == ContractAction.StaffCancelled
                                      && h.PerformedBy == "manager"
                                      && h.Note == "Xếp nhầm phòng");

        // Cannot staff-cancel after staff confirmation
        var c2 = await contracts.CreateAsync(new CreateContractRequest(s.Id, r.Id, today, today.AddMonths(3)));
        await contracts.ConfirmByStaffAsync(c2.Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => contracts.CancelByStaffAsync(c2.Id, "Too late"));
    }

    [Fact]
    public async Task Reading_RejectsFarFuturePeriod_AndDeletesLatestUninvoicedReading()
    {
        var (db, clock, rooms, contracts, billing, _, _, _) = CreateEnv();
        using var _ = db;
        var today = ((IClock)clock).Today;
        var b = await rooms.CreateBuildingAsync(new CreateBuildingRequest("Block A", null));
        var r = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A101", 2, 300_000m));
        var s = new Student("SV001", "Student 1", null, null);
        db.Students.Add(s);
        await db.SaveChangesAsync();
        var c = await contracts.CreateAsync(new CreateContractRequest(s.Id, r.Id, today, today.AddMonths(3)));
        await contracts.ConfirmByStaffAsync(c.Id);
        await contracts.ConfirmByStudentAsync(c.Id, s.Id);

        // Far future rejected
        var farFuture = today.AddMonths(3);
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            billing.RecordReadingAsync(new RecordReadingRequest(r.Id, farFuture.Month, farFuture.Year, 100, 10)));

        // Record reading then delete it -> reverts room readings
        var r1 = await billing.RecordReadingAsync(new RecordReadingRequest(r.Id, today.Month, today.Year, 120, 15));
        await billing.DeleteReadingAsync(r1.Id);
        var roomEntity = await db.Rooms.FindAsync(r.Id);
        Assert.Equal(0m, roomEntity!.LastElectricReading);
        Assert.Equal(0m, roomEntity.LastWaterReading);

        // Re-record and invoice -> delete must be blocked
        var r2 = await billing.RecordReadingAsync(new RecordReadingRequest(r.Id, today.Month, today.Year, 100, 10));
        await billing.GenerateForRoomAsync(new GenerateInvoicesRequest(r.Id, today.Month, today.Year, null, null));
        await Assert.ThrowsAsync<BusinessRuleException>(() => billing.DeleteReadingAsync(r2.Id));
    }

    [Fact]
    public async Task Room_UpdateToMaintenance_RejectedWhenOccupied()
    {
        var (db, clock, rooms, contracts, _, _, _, _) = CreateEnv();
        using var _ = db;
        var today = ((IClock)clock).Today;
        var b = await rooms.CreateBuildingAsync(new CreateBuildingRequest("Block A", null));
        var r = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A101", 2, 300_000m));
        var s = new Student("SV001", "Student 1", null, null);
        db.Students.Add(s);
        await db.SaveChangesAsync();

        await contracts.CreateAsync(new CreateContractRequest(s.Id, r.Id, today, today.AddMonths(3)));

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            rooms.UpdateAsync(r.Id, new UpdateRoomRequest(null, RoomStatus.Maintenance)));
    }

    [Fact]
    public async Task ContractFile_AcceptsImageJpgAndEmptyContentTypeForPdf()
    {
        var f = new TestFixture();
        var admin = new AppUser("admin", "hash", UserRole.Admin);
        f.Db.Users.Add(admin);
        var room = await f.AddRoomAsync();
        var student = await f.AddStudentAsync("SV001");
        var contract = await f.AssignAsync(student.Id, room.Id);

        var jpegBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 };
        var v1 = await f.Contracts.UploadFileAsync(contract.Id, "photo.jpg", "image/jpg", jpegBytes, admin.Id);
        Assert.Equal("image/jpeg", v1.ContentType);

        var pdfBytes = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n%%EOF");
        var v2 = await f.Contracts.UploadFileAsync(contract.Id, "contract.pdf", "", pdfBytes, admin.Id);
        Assert.Equal("application/pdf", v2.ContentType);
    }

    [Fact]
    public async Task VacantRoomCache_KeyChangesWhenVietnamDateRollsOver()
    {
        var clock = new FakeClock { UtcNow = new DateTime(2026, 11, 14, 16, 59, 0, DateTimeKind.Utc) }; // 23:59 VN
        var distributed = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var cache = new VacantRoomCache(distributed, NullLogger<VacantRoomCache>.Instance, clock);

        var version = await cache.GetVersionAsync();
        await cache.SetWithVersionAsync(null, version, new List<RoomDto>());
        Assert.NotNull(await cache.GetAsync(null));

        // 2 minutes later -> 00:01 next day in Vietnam
        clock.UtcNow = clock.UtcNow.AddMinutes(2);
        Assert.Null(await cache.GetAsync(null));
    }

    [Fact]
    public async Task Billing_InvoicedResidentTransferringIntoNewRoom_StillBillsRoommate()
    {
        var (db, clock, rooms, contracts, billing, _, _, _) = CreateEnv();
        using var _ = db;
        var today = ((IClock)clock).Today;
        var b = await rooms.CreateBuildingAsync(new CreateBuildingRequest("Block A", null));
        var a101 = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A101", 2, 300_000m));
        var a102 = await rooms.CreateRoomAsync(new CreateRoomRequest(b.Id, "A102", 2, 300_000m));
        var lan = new Student("SV001", "Lan", null, null);
        var hoa = new Student("SV002", "Hoa", null, null);
        db.Students.AddRange(lan, hoa);
        await db.SaveChangesAsync();

        var cLan = await contracts.CreateAsync(new CreateContractRequest(lan.Id, a101.Id, today, today.AddMonths(3)));
        await contracts.ConfirmByStaffAsync(cLan.Id);
        await contracts.ConfirmByStudentAsync(cLan.Id, lan.Id);

        var cHoa = await contracts.CreateAsync(new CreateContractRequest(hoa.Id, a102.Id, today, today.AddMonths(3)));
        await contracts.ConfirmByStaffAsync(cHoa.Id);
        await contracts.ConfirmByStudentAsync(cHoa.Id, hoa.Id);

        // Lan is already billed for this month in A101
        await billing.GenerateForRoomAsync(new GenerateInvoicesRequest(a101.Id, today.Month, today.Year, 50m, 2m));

        // Lan transfers into A102 where Hoa has not been billed yet
        await rooms.TransferRoomAsync(new TransferRoomRequest(cLan.Id, a102.Id));

        // Billing A102 must still succeed for Hoa without double-billing Lan
        var a102Invoices = await billing.GenerateForRoomAsync(
            new GenerateInvoicesRequest(a102.Id, today.Month, today.Year, 60m, 3m));
        var only = Assert.Single(a102Invoices);
        Assert.Equal("SV002", only.StudentCode);
    }
}
