using DormHub.Application.Dtos;
using DormHub.Application.Services;
using DormHub.Domain;
using DormHub.Domain.Common;
using Microsoft.Extensions.Logging;

namespace DormHub.Tests;

/// <summary>Collects formatted log messages so tests can check what a service logged.</summary>
public class ListLogger<T> : ILogger<T>
{
    public List<string> Messages { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        Messages.Add(formatter(state, exception));
}

/// <summary>Pricing, splitting the room bill between residents, meter readings and payment.</summary>
public class BillingServiceTests
{
    private readonly TestFixture _f = new();

    private async Task<(Guid RoomId, List<ContractDto> Contracts)> RoomWithResidentsAsync(int residents,
        decimal roomFee = 300_000m, string number = "A101")
    {
        var room = await _f.AddRoomAsync(residents, roomFee, number);
        var contracts = new List<ContractDto>();
        for (var i = 1; i <= residents; i++)
        {
            var student = await _f.AddStudentAsync($"{number}-SV{i:000}");
            contracts.Add(await _f.AssignAsync(student.Id, room.Id));
        }
        return (room.Id, contracts);
    }

    private GenerateInvoicesRequest Request(Guid roomId, decimal? electric, decimal? water, int monthOffset = 0)
    {
        var period = _f.Today.AddMonths(monthOffset);
        return new GenerateInvoicesRequest(roomId, period.Month, period.Year, electric, water);
    }

    // ---- pricing and splitting ----

    [Fact]
    public async Task Generate_ThreeResidents_SplitsTieredRoomBillEvenly()
    {
        var (roomId, _) = await RoomWithResidentsAsync(3);

        // 150 kWh: 50*2,000 + 50*2,500 + 50*3,000 = 375,000 ; 3 m3 = 30,000
        var invoices = await _f.Invoices.GenerateForRoomAsync(Request(roomId, 150, 3));

        Assert.Equal(3, invoices.Count);
        Assert.All(invoices, i =>
        {
            Assert.Equal(50m, i.ElectricKwh);
            Assert.Equal(1m, i.WaterM3);
            Assert.Equal(125_000m, i.ElectricAmount);
            Assert.Equal(10_000m, i.WaterAmount);
            Assert.Equal(300_000m, i.RoomFee);
            Assert.Equal(435_000m, i.TotalAmount);
        });
    }

    [Fact]
    public async Task Generate_TerminatedResident_DoesNotShareTheBill()
    {
        var (roomId, contracts) = await RoomWithResidentsAsync(2);
        await _f.Contracts.TerminateAsync(contracts[1].Id);

        // 60 kWh: 50*2,000 + 10*2,500 = 125,000 ; 2 m3 = 20,000 ; one resident pays it all
        var invoices = await _f.Invoices.GenerateForRoomAsync(Request(roomId, 60, 2));

        var only = Assert.Single(invoices);
        Assert.Equal(contracts[0].Id, only.ContractId);
        Assert.Equal(125_000m, only.ElectricAmount);
        Assert.Equal(20_000m, only.WaterAmount);
        Assert.Equal(445_000m, only.TotalAmount);
    }

    [Fact]
    public async Task Generate_UnevenAmount_RoundsEachShareToWholeDong()
    {
        var (roomId, _) = await RoomWithResidentsAsync(3);

        // 51 kWh: 50*2,000 + 1*2,500 = 102,500 ; 102,500 / 3 = 34,166.67
        var invoices = await _f.Invoices.GenerateForRoomAsync(Request(roomId, 51, 0));

        Assert.All(invoices, i =>
        {
            Assert.Equal(34_167m, i.ElectricAmount);
            Assert.Equal(0m, i.WaterAmount);
        });
    }

    [Fact]
    public async Task Preview_ReturnsEachSharesWithoutSavingAnything()
    {
        var (roomId, _) = await RoomWithResidentsAsync(2);

        var preview = await _f.Invoices.PreviewAsync(Request(roomId, 120, 4));

        Assert.Equal(2, preview.ResidentCount);
        Assert.Equal(120m, preview.ElectricKwh);
        Assert.Equal(285_000m, preview.ElectricTotal);
        Assert.Equal(40_000m, preview.WaterTotal);
        Assert.False(preview.AlreadyInvoiced);
        Assert.Equal(2, preview.Shares.Count);
        Assert.All(preview.Shares, s => Assert.Equal(462_500m, s.TotalAmount));

        Assert.Empty(await _f.Invoices.ListAsync(null, null, null, null));
        Assert.Empty(await _f.Invoices.ListReadingsAsync(null, null));
        var room = await _f.Db.Rooms.FindAsync(roomId);
        Assert.Equal(0m, room!.LastElectricReading);
        Assert.Equal(0m, room.LastWaterReading);
    }

    [Fact]
    public async Task Preview_FlagsAMonthThatIsAlreadyInvoiced()
    {
        var (roomId, _) = await RoomWithResidentsAsync(2);
        await _f.Invoices.GenerateForRoomAsync(Request(roomId, 100, 5));

        var preview = await _f.Invoices.PreviewAsync(Request(roomId, 100, 5));

        Assert.True(preview.AlreadyInvoiced);
    }

    [Fact]
    public async Task PreviewAndGenerate_UseContractMonthlyPrice_WhenRoomPriceChangesLater()
    {
        var room = await _f.AddRoomAsync(capacity: 2, price: 300_000m, number: "A201");
        var s1 = await _f.AddStudentAsync("SV101");
        await _f.AssignAsync(s1.Id, room.Id);

        // Room price increases later; existing resident keeps signed price (300,000),
        // new resident signs at the updated room price (380,000).
        await _f.Rooms.UpdateAsync(room.Id, new UpdateRoomRequest(null, null, 380_000m));
        var s2 = await _f.AddStudentAsync("SV102");
        await _f.AssignAsync(s2.Id, room.Id);

        // 100 kWh = 225,000 -> 112,500 each ; 4 m3 = 40,000 -> 20,000 each
        var preview = await _f.Invoices.PreviewAsync(Request(room.Id, 100, 4));
        Assert.Equal(2, preview.Shares.Count);
        var share1 = preview.Shares.Single(s => s.StudentCode == "SV101");
        var share2 = preview.Shares.Single(s => s.StudentCode == "SV102");
        Assert.Equal(300_000m, share1.RoomFee);
        Assert.Equal(432_500m, share1.TotalAmount);
        Assert.Equal(380_000m, share2.RoomFee);
        Assert.Equal(512_500m, share2.TotalAmount);

        var invoices = await _f.Invoices.GenerateForRoomAsync(Request(room.Id, 100, 4));
        var inv1 = invoices.Single(i => i.StudentCode == "SV101");
        var inv2 = invoices.Single(i => i.StudentCode == "SV102");
        Assert.Equal(300_000m, inv1.RoomFee);
        Assert.Equal(432_500m, inv1.TotalAmount);
        Assert.Equal(380_000m, inv2.RoomFee);
        Assert.Equal(512_500m, inv2.TotalAmount);
    }

    [Fact]
    public async Task Generate_AfterRoomTransfer_UsesUpdatedContractMonthlyPrice()
    {
        var room1 = await _f.AddRoomAsync(capacity: 2, price: 300_000m, number: "A202");
        var room2 = await _f.AddRoomAsync(capacity: 2, price: 420_000m, number: "A203");
        var student = await _f.AddStudentAsync("SV103");
        var contract = await _f.AssignAsync(student.Id, room1.Id);

        await _f.Rooms.TransferRoomAsync(new TransferRoomRequest(contract.Id, room2.Id));

        // 50 kWh = 100,000 ; 2 m3 = 20,000 ; transferred contract fee = 420,000 -> 540,000
        var invoices = await _f.Invoices.GenerateForRoomAsync(Request(room2.Id, 50, 2));
        var only = Assert.Single(invoices);
        Assert.Equal(420_000m, only.RoomFee);
        Assert.Equal(540_000m, only.TotalAmount);
    }

    [Fact]
    public async Task GenerateAndPreview_SkipResidentAlreadyInvoicedInPreviousRoom()
    {
        var room1 = await _f.AddRoomAsync(capacity: 2, price: 300_000m, number: "A101");
        var room2 = await _f.AddRoomAsync(capacity: 3, price: 350_000m, number: "A102");
        var lan = await _f.AddStudentAsync("SV201");
        var hoa = await _f.AddStudentAsync("SV202");
        var minh = await _f.AddStudentAsync("SV203");

        var lanContract = await _f.AssignAsync(lan.Id, room1.Id);
        await _f.AssignAsync(hoa.Id, room2.Id);
        await _f.AssignAsync(minh.Id, room2.Id);

        // Lan is billed for the current month in A101, then transfers to A102.
        await _f.Invoices.GenerateForRoomAsync(Request(room1.Id, 100, 4));
        await _f.Rooms.TransferRoomAsync(new TransferRoomRequest(lanContract.Id, room2.Id));

        // Generating A102 for the same month skips Lan and splits 120 kWh (285,000) + 6 m3 (60,000)
        // between Hoa and Minh only.
        var preview = await _f.Invoices.PreviewAsync(Request(room2.Id, 120, 6));
        Assert.False(preview.AlreadyInvoiced);
        Assert.Equal(2, preview.ResidentCount);
        Assert.Equal(new[] { "SV202", "SV203" }, preview.Shares.Select(s => s.StudentCode));
        Assert.All(preview.Shares, s =>
        {
            Assert.Equal(142_500m, s.ElectricAmount);
            Assert.Equal(30_000m, s.WaterAmount);
            Assert.Equal(350_000m, s.RoomFee);
            Assert.Equal(522_500m, s.TotalAmount);
        });

        var created = await _f.Invoices.GenerateForRoomAsync(Request(room2.Id, 120, 6));
        Assert.Equal(new[] { "SV202", "SV203" }, created.Select(i => i.StudentCode));
        Assert.All(created, i => Assert.Equal(522_500m, i.TotalAmount));

        // Lan keeps only her original invoice from A101; a second run for A102 is rejected.
        Assert.Single(await _f.Invoices.ListAsync(null, null, null, lan.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _f.Invoices.GenerateForRoomAsync(Request(room2.Id, 120, 6)));
    }

    // ---- meter readings ----

    [Fact]
    public async Task RecordReading_ThenGenerateWithoutReadings_UsesTheRecordedConsumption()
    {
        var (roomId, _) = await RoomWithResidentsAsync(2);
        var reading = await _f.Invoices.RecordReadingAsync(
            new RecordReadingRequest(roomId, _f.Today.Month, _f.Today.Year, 100, 10));
        Assert.Equal(100m, reading.ElectricUsage);
        Assert.Equal(10m, reading.WaterUsage);

        // 100 kWh: 50*2,000 + 50*2,500 = 225,000
        var invoices = await _f.Invoices.GenerateForRoomAsync(Request(roomId, null, null));

        Assert.Equal(2, invoices.Count);
        Assert.All(invoices, i =>
        {
            Assert.Equal(50m, i.ElectricKwh);
            Assert.Equal(112_500m, i.ElectricAmount);
        });
    }

    [Fact]
    public async Task Generate_WithReadings_AlsoStoresThemInTheReadingHistory()
    {
        var (roomId, _) = await RoomWithResidentsAsync(2);

        await _f.Invoices.GenerateForRoomAsync(Request(roomId, 100, 10));

        var history = await _f.Invoices.ListReadingsAsync(roomId, null);
        var reading = Assert.Single(history);
        Assert.Equal(100m, reading.ElectricReading);
        Assert.Equal(0m, reading.PreviousElectric);
        Assert.Equal("A101", reading.RoomNumber);
    }

    [Fact]
    public async Task RecordReading_DuplicateLowerOrEarlierReading_IsRejected()
    {
        var room = await _f.AddRoomAsync();
        var today = _f.Today;
        await _f.Invoices.RecordReadingAsync(new RecordReadingRequest(room.Id, today.Month, today.Year, 100, 10));

        // same month twice
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _f.Invoices.RecordReadingAsync(new RecordReadingRequest(room.Id, today.Month, today.Year, 120, 12)));

        // next month, but the meter went backwards
        var next = today.AddMonths(1);
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _f.Invoices.RecordReadingAsync(new RecordReadingRequest(room.Id, next.Month, next.Year, 90, 10)));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _f.Invoices.RecordReadingAsync(new RecordReadingRequest(room.Id, next.Month, next.Year, 120, 9)));

        // a month before the latest reading
        await _f.Invoices.RecordReadingAsync(new RecordReadingRequest(room.Id, next.Month, next.Year, 150, 12));
        var earlier = today.AddMonths(-1);
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _f.Invoices.RecordReadingAsync(new RecordReadingRequest(room.Id, earlier.Month, earlier.Year, 160, 13)));
    }

    [Fact]
    public async Task RecordReading_UnknownRoomOrBadMonth_IsRejected()
    {
        var room = await _f.AddRoomAsync();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            _f.Invoices.RecordReadingAsync(new RecordReadingRequest(Guid.NewGuid(), 1, 2026, 10, 1)));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _f.Invoices.RecordReadingAsync(new RecordReadingRequest(room.Id, 13, 2026, 10, 1)));
    }

    [Fact]
    public async Task Generate_WithoutReadings_WhenNothingWasRecorded_IsRejected()
    {
        var (roomId, _) = await RoomWithResidentsAsync(2);

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _f.Invoices.GenerateForRoomAsync(Request(roomId, null, null)));
    }

    [Fact]
    public async Task Generate_ReadingsThatDifferFromTheRecordedOnes_AreRejected()
    {
        var (roomId, _) = await RoomWithResidentsAsync(2);
        await _f.Invoices.RecordReadingAsync(
            new RecordReadingRequest(roomId, _f.Today.Month, _f.Today.Year, 100, 10));

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _f.Invoices.GenerateForRoomAsync(Request(roomId, 120, 10)));
    }

    [Fact]
    public async Task ListReadings_FiltersByRoomAndYear()
    {
        var roomA = await _f.AddRoomAsync(number: "A101");
        var roomB = await _f.AddRoomAsync(number: "A102");
        var today = _f.Today;
        await _f.Invoices.RecordReadingAsync(new RecordReadingRequest(roomA.Id, today.Month, today.Year, 100, 10));
        await _f.Invoices.RecordReadingAsync(new RecordReadingRequest(roomB.Id, today.Month, today.Year, 80, 8));

        Assert.Equal(2, (await _f.Invoices.ListReadingsAsync(null, null)).Count);
        var onlyA = Assert.Single(await _f.Invoices.ListReadingsAsync(roomA.Id, today.Year));
        Assert.Equal("A101", onlyA.RoomNumber);
        Assert.Equal(100m, onlyA.ElectricUsage);
        Assert.Empty(await _f.Invoices.ListReadingsAsync(null, today.Year + 1));
    }

    // ---- payment and logging ----

    [Fact]
    public async Task Pay_RecordsThePaymentTimeFromTheClock()
    {
        var (roomId, _) = await RoomWithResidentsAsync(2);
        var invoices = await _f.Invoices.GenerateForRoomAsync(Request(roomId, 60, 2));

        var paid = await _f.Invoices.PayAsync(invoices[0].Id);

        Assert.Equal(InvoiceStatus.Paid, paid.Status);
        Assert.Equal(_f.Clock.UtcNow, paid.PaidAtUtc!.Value);
        var stillUnpaid = await _f.Invoices.ListAsync(null, null, InvoiceStatus.Unpaid, null);
        Assert.Single(stillUnpaid);
    }

    [Fact]
    public async Task Pay_UnknownInvoice_IsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _f.Invoices.PayAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task CreatingInvoicesAndPaying_AreLogged()
    {
        var logger = new ListLogger<BillingService>();
        var billing = new BillingService(_f.Db, _f.Clock, logger);
        var (roomId, _) = await RoomWithResidentsAsync(2);

        var invoices = await billing.GenerateForRoomAsync(Request(roomId, 120, 4));
        await billing.PayAsync(invoices[0].Id);

        Assert.Contains(logger.Messages, m => m.Contains("Created 2 invoice(s)"));
        Assert.Contains(logger.Messages, m => m.Contains("marked as paid"));
    }
}

public class DashboardServiceTests
{
    private readonly TestFixture _f = new();

    [Fact]
    public async Task Dashboard_CountsVacantRoomsBedsAndStudents()
    {
        var roomA = await _f.AddRoomAsync(2, number: "A101");      // one free bed -> vacant
        var roomB = await _f.AddRoomAsync(1, number: "A102");      // full
        var roomC = await _f.AddRoomAsync(2, number: "A103");      // under maintenance
        await _f.Rooms.UpdateAsync(roomC.Id, new UpdateRoomRequest(null, RoomStatus.Maintenance));
        var s1 = await _f.AddStudentAsync("SV001");
        var s2 = await _f.AddStudentAsync("SV002");
        await _f.AddStudentAsync("SV003");                          // no contract
        await _f.AssignAsync(s1.Id, roomA.Id);
        await _f.AssignAsync(s2.Id, roomB.Id);

        var dashboard = await _f.Dashboard.GetAsync(null);

        Assert.Equal(3, dashboard.TotalRooms);
        Assert.Equal(1, dashboard.VacantRooms);
        Assert.Equal(5, dashboard.TotalBeds);
        Assert.Equal(2, dashboard.OccupiedBeds);
        Assert.Equal(3, dashboard.StudentCount);
        Assert.Equal(2, dashboard.ActiveContracts);
    }

    private async Task<List<InvoiceDto>> TwoInvoicesAsync()
    {
        var room = await _f.AddRoomAsync(2, 300_000m);
        var a = await _f.AddStudentAsync("SV001");
        var b = await _f.AddStudentAsync("SV002");
        await _f.AssignAsync(a.Id, room.Id);
        await _f.AssignAsync(b.Id, room.Id);
        // each resident pays 462,500
        return await _f.Invoices.GenerateForRoomAsync(
            new GenerateInvoicesRequest(room.Id, _f.Today.Month, _f.Today.Year, 120, 4));
    }

    [Fact]
    public async Task Dashboard_SumsRevenueAndUnpaidInvoices()
    {
        var invoices = await TwoInvoicesAsync();
        await _f.Invoices.PayAsync(invoices[0].Id);

        var dashboard = await _f.Dashboard.GetAsync(null);

        Assert.Equal(462_500m, dashboard.TotalRevenue);
        Assert.Equal(462_500m, dashboard.YearRevenue);
        Assert.Equal(1, dashboard.UnpaidInvoices);
        Assert.Equal(462_500m, dashboard.UnpaidAmount);
        Assert.Equal(0, dashboard.OverdueInvoices);

        Assert.Equal(12, dashboard.Monthly.Count);
        var thisMonth = dashboard.Monthly.Single(m => m.Month == _f.Today.Month);
        Assert.Equal(925_000m, thisMonth.Billed);
        Assert.Equal(462_500m, thisMonth.Collected);
    }

    [Fact]
    public async Task Dashboard_CountsOverdueInvoices()
    {
        await TwoInvoicesAsync();                                   // due 15 days after creation
        _f.Clock.UtcNow = _f.Clock.UtcNow.AddDays(20);

        var dashboard = await _f.Dashboard.GetAsync(null);

        Assert.Equal(2, dashboard.UnpaidInvoices);
        Assert.Equal(2, dashboard.OverdueInvoices);
    }

    [Fact]
    public async Task Dashboard_ForAnotherYear_HasAnEmptyMonthlySeries()
    {
        var invoices = await TwoInvoicesAsync();
        await _f.Invoices.PayAsync(invoices[0].Id);

        var dashboard = await _f.Dashboard.GetAsync(_f.Today.Year - 1);

        Assert.Equal(_f.Today.Year - 1, dashboard.Year);
        Assert.Equal(12, dashboard.Monthly.Count);
        Assert.All(dashboard.Monthly, m =>
        {
            Assert.Equal(0m, m.Billed);
            Assert.Equal(0m, m.Collected);
        });
        Assert.Equal(0m, dashboard.YearRevenue);
        Assert.Equal(462_500m, dashboard.TotalRevenue);             // all-time figure is unaffected
    }
}

/// <summary>Searching the gate history.</summary>
public class GateHistoryTests
{
    private readonly TestFixture _f = new();

    private async Task<string> TokenForNewResidentAsync(string code, string roomNumber)
    {
        var room = await _f.AddRoomAsync(2, number: roomNumber);
        var student = await _f.AddStudentAsync(code);
        var contract = await _f.AssignAsync(student.Id, room.Id, 3);
        return (await _f.Contracts.GetQrTokenAsync(contract.Id, student.Id)).Token;
    }

    [Fact]
    public async Task SearchLogs_ShowsResidentAndRoomOfAGrantedScan_NewestFirst()
    {
        var token = await TokenForNewResidentAsync("SV001", "A101");
        await _f.Gate.ScanAsync(new GateScanRequest("garbage"));
        _f.Clock.UtcNow = _f.Clock.UtcNow.AddMinutes(5);
        await _f.Gate.ScanAsync(new GateScanRequest(token));

        var logs = await _f.Gate.SearchLogsAsync(null, null, null, null, 50);

        Assert.Equal(2, logs.Count);
        Assert.True(logs[0].Granted);
        Assert.Equal("SV001", logs[0].StudentCode);
        Assert.Equal("Student SV001", logs[0].StudentName);
        Assert.Equal("Block A-A101", logs[0].Room);
        Assert.False(logs[1].Granted);
        Assert.Null(logs[1].StudentCode);
    }

    [Fact]
    public async Task SearchLogs_FiltersByResult()
    {
        var token = await TokenForNewResidentAsync("SV001", "A101");
        await _f.Gate.ScanAsync(new GateScanRequest(token));
        await _f.Gate.ScanAsync(new GateScanRequest("garbage"));

        Assert.Single(await _f.Gate.SearchLogsAsync(true, null, null, null, 50));
        Assert.Single(await _f.Gate.SearchLogsAsync(false, null, null, null, 50));
        Assert.Equal(2, (await _f.Gate.SearchLogsAsync(null, null, null, null, 50)).Count);
    }

    [Fact]
    public async Task SearchLogs_FiltersByStudentCode()
    {
        var token1 = await TokenForNewResidentAsync("SV001", "A101");
        var token2 = await TokenForNewResidentAsync("SV002", "A102");
        await _f.Gate.ScanAsync(new GateScanRequest(token1));
        await _f.Gate.ScanAsync(new GateScanRequest(token2));

        var logs = await _f.Gate.SearchLogsAsync(null, null, null, " sv002 ", 50);

        var only = Assert.Single(logs);
        Assert.Equal("SV002", only.StudentCode);
    }

    [Fact]
    public async Task SearchLogs_DateRangeUsesVietnamTime()
    {
        var token = await TokenForNewResidentAsync("SV001", "A101");
        // 18:00 UTC on 14 Nov is already 01:00 on 15 Nov in Vietnam.
        _f.Clock.UtcNow = new DateTime(2026, 11, 14, 18, 0, 0, DateTimeKind.Utc);
        await _f.Gate.ScanAsync(new GateScanRequest(token));

        var day14 = new DateOnly(2026, 11, 14);
        var day15 = new DateOnly(2026, 11, 15);

        Assert.Empty(await _f.Gate.SearchLogsAsync(null, day14, day14, null, 50));
        Assert.Single(await _f.Gate.SearchLogsAsync(null, day15, day15, null, 50));
        Assert.Single(await _f.Gate.SearchLogsAsync(null, day14, day15, null, 50));
    }
}
