using DormHub.Application.Dtos;
using DormHub.Application.Services;
using DormHub.Domain.Common;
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

    [Fact]
    public async Task RenewContract_UpdatesQrExpiry_AndAllowsAccessDuringExtendedPeriod()
    {
        var f = new TestFixture();
        var room = await f.AddRoomAsync(capacity: 2, number: "A101");
        var student = await f.AddStudentAsync("SV001");
        var contract = await f.AssignAsync(student.Id, room.Id, months: 2);

        var originalQr = await f.Contracts.GetQrTokenAsync(contract.Id, student.Id);
        var newEndDate = contract.EndDate.AddMonths(3);

        await f.Contracts.RenewAsync(contract.Id, new RenewContractRequest(newEndDate));
        var renewedQr = await f.Contracts.GetQrTokenAsync(contract.Id, student.Id);

        Assert.True(renewedQr.ExpiresAtUtc > originalQr.ExpiresAtUtc);
        Assert.NotEqual(originalQr.Token, renewedQr.Token);

        // Move clock past original end date, but inside renewed period
        f.Clock.UtcNow = originalQr.ExpiresAtUtc.AddDays(5);

        var oldScan = await f.Gate.ScanAsync(new GateScanRequest(originalQr.Token));
        Assert.False(oldScan.Granted);
        Assert.Contains("expired", oldScan.Reason, StringComparison.OrdinalIgnoreCase);

        var newScan = await f.Gate.ScanAsync(new GateScanRequest(renewedQr.Token));
        Assert.True(newScan.Granted);
        Assert.Equal("SV001", newScan.StudentCode);
    }

    [Fact]
    public async Task TerminateContract_RevokesGateAccessCodeImmediately()
    {
        var f = new TestFixture();
        var room = await f.AddRoomAsync(capacity: 2, number: "A101");
        var student = await f.AddStudentAsync("SV001");
        var contract = await f.AssignAsync(student.Id, room.Id, months: 3);

        var codeBefore = await f.Db.GateAccessCodes.SingleAsync(g => g.ContractId == contract.Id);
        Assert.False(codeBefore.IsRevoked);

        await f.Contracts.TerminateAsync(contract.Id);

        var codeAfter = await f.Db.GateAccessCodes.SingleAsync(g => g.ContractId == contract.Id);
        Assert.True(codeAfter.IsRevoked);
        Assert.NotNull(codeAfter.RevokedAtUtc);

        var scan = await f.Gate.ScanAsync(new GateScanRequest(codeAfter.Token));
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
