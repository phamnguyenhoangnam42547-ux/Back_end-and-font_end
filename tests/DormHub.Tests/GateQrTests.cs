using DormHub.Application.Dtos;
using DormHub.Application.Services;
using DormHub.Domain.Common;
using DormHub.Domain.Entities;
using DormHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DormHub.Tests;

/// <summary>
/// Unit tests for GateAccessCode lifecycle (issue, renew expiry, revoke on termination),
/// expired QR rejection, student QR lookup, and ILogger warning entries on failed scans.
/// </summary>
public class GateQrTests
{
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception)));
        }
    }

    private static (AppDbContext Db, FakeClock Clock, ContractService Contracts, GateService Gate, TestFixture Base) CreateSyncedScope(
        ILogger<GateService>? logger = null)
    {
        var f = new TestFixture();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new AppDbContext(options, f.Clock, f.Qr);
        var contracts = new ContractService(db, f.Clock, f.Qr, new FakeQrRenderer());
        var gate = new GateService(db, f.Clock, f.Qr, logger);
        return (db, f.Clock, contracts, gate, f);
    }

    private static async Task<(Room Room, Student Student, ContractDto Contract)> SeedActiveContractAsync(
        AppDbContext db, FakeClock clock, ContractService contracts, string roomNumber = "A101", string studentCode = "SV001", int months = 3)
    {
        var building = new Building("Block A", null);
        var room = new Room(building.Id, roomNumber, 2, 300_000m);
        var student = new Student(studentCode, "Student " + studentCode, null, null);
        db.Buildings.Add(building);
        db.Rooms.Add(room);
        db.Students.Add(student);
        await db.SaveChangesAsync();
        var today = ((DormHub.Application.Abstractions.IClock)clock).Today;

        var contract = await contracts.CreateAsync(
            new CreateContractRequest(
                student.Id,
                room.Id,
                today,
                today.AddMonths(months)));

        // Staff confirms the contract first.
        await contracts.ConfirmByStaffAsync(contract.Id);

// Student confirms their own contract.
        contract = await contracts.ConfirmByStudentAsync(
            contract.Id,
            student.Id);

        return (room, student, contract);
    }

    [Fact]
    public async Task RenewContract_UpdatesQrExpiry_AndAllowsAccessDuringExtendedPeriod()
    {
        var (db, clock, contracts, gate, _) = CreateSyncedScope();
        using var _ = db;
        var (_, student, contract) = await SeedActiveContractAsync(db, clock, contracts, months: 2);

        var originalQr = await gate.GetMyAccessCodeAsync(student.Id);
        var newEndDate = contract.EndDate.AddMonths(3);

        await contracts.RenewAsync(contract.Id, new RenewContractRequest(newEndDate));
        var renewedQr = await gate.GetMyAccessCodeAsync(student.Id);

        Assert.True(renewedQr.ExpiresAtUtc > originalQr.ExpiresAtUtc);
        Assert.NotEqual(originalQr.Token, renewedQr.Token);

        // Move clock past original end date, but inside renewed period
        clock.UtcNow = originalQr.ExpiresAtUtc.AddDays(5);

        var oldScan = await gate.ScanAsync(new GateScanRequest(originalQr.Token));
        Assert.False(oldScan.Granted);
        Assert.Contains("expired", oldScan.Reason, StringComparison.OrdinalIgnoreCase);

        var newScan = await gate.ScanAsync(new GateScanRequest(renewedQr.Token));
        Assert.True(newScan.Granted);
        Assert.Equal("SV001", newScan.StudentCode);
    }

    [Fact]
    public async Task TerminateContract_RevokesGateAccessCodeImmediately()
    {
        var (db, clock, contracts, gate, _) = CreateSyncedScope();
        using var _ = db;
        var (_, _, contract) = await SeedActiveContractAsync(db, clock, contracts, months: 3);

        var codeBefore = await db.GateAccessCodes.SingleAsync(g => g.ContractId == contract.Id);
        Assert.False(codeBefore.IsRevoked);

        await contracts.TerminateAsync(contract.Id);

        var codeAfter = await db.GateAccessCodes.SingleAsync(g => g.ContractId == contract.Id);
        Assert.True(codeAfter.IsRevoked);
        Assert.NotNull(codeAfter.RevokedAtUtc);

        var scan = await gate.ScanAsync(new GateScanRequest(codeAfter.Token));
        Assert.False(scan.Granted);
    }

    [Fact]
    public async Task Scan_FailedAttempts_LogWarningsViaILogger()
    {
        var f = new TestFixture();
        var logger = new RecordingLogger<GateService>();
        var gate = new GateService(f.Db, f.Clock, f.Qr, logger);

        var room = await f.AddRoomAsync(capacity: 2, number: "A101");
        var student = await f.AddStudentAsync("SV001");
        var contract = await f.AssignAsync(student.Id, room.Id, months: 1);
        var qr = await f.Contracts.GetQrTokenAsync(contract.Id, student.Id);

        // Valid scan logs Information
        var ok = await gate.ScanAsync(new GateScanRequest(qr.Token));
        Assert.True(ok.Granted);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("SV001"));

        // Malformed scan logs Warning
        var malformed = await gate.ScanAsync(new GateScanRequest("not-a-valid-token"));
        Assert.False(malformed.Granted);

        // Expired scan logs Warning
        f.Clock.UtcNow = qr.ExpiresAtUtc.AddHours(2);
        var expired = await gate.ScanAsync(new GateScanRequest(qr.Token));
        Assert.False(expired.Granted);

        var warnings = logger.Entries.Where(e => e.Level == LogLevel.Warning).ToList();
        Assert.Equal(2, warnings.Count);
        Assert.Contains(warnings, w => w.Message.Contains("malformed", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(warnings, w => w.Message.Contains("expired", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task GetMyAccessCode_ReturnsActiveQrAndEnforcesOwnership()
    {
        var f = new TestFixture();
        var room = await f.AddRoomAsync(capacity: 2, number: "A105");
        var studentA = await f.AddStudentAsync("SV001");
        var studentB = await f.AddStudentAsync("SV002");
        var contract = await f.AssignAsync(studentA.Id, room.Id, months: 6);

        var myQr = await f.Gate.GetMyAccessCodeAsync(studentA.Id);
        Assert.Equal(contract.Id, myQr.ContractId);
        Assert.Equal("SV001", myQr.StudentCode);
        Assert.Equal("A105", myQr.RoomNumber);
        Assert.False(myQr.IsRevoked);

        await Assert.ThrowsAsync<NotFoundException>(() => f.Gate.GetMyAccessCodeAsync(studentB.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Gate.GetAccessCodeAsync(contract.Id, studentB.Id));
    }
}
