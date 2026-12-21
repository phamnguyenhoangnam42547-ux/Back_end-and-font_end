using DormHub.Application.Abstractions;
using DormHub.Application.Dtos;
using DormHub.Domain;
using DormHub.Domain.Common;
using DormHub.Domain.Entities;
using DormHub.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DormHub.Application.Services;

/// <summary>
/// Utility billing: meter readings, pricing, splitting the room bill between residents,
/// invoices and (simulated) payment.
/// </summary>
public class BillingService
{
    private const int PaymentGraceDays = 15;

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly ILogger<BillingService> _logger;

    public BillingService(IAppDbContext db, IClock clock, ILogger<BillingService> logger)
    {
        _db = db;
        _clock = clock;
        _logger = logger;
    }

    // ------------------------------------------------------------------
    // Meter readings
    // ------------------------------------------------------------------

    /// <summary>
    /// Records the electricity and water meter readings of a room for a month.
    /// Readings are cumulative, so they can never be lower than the previous ones.
    /// </summary>
    public async Task<UtilityReadingDto> RecordReadingAsync(RecordReadingRequest request, CancellationToken ct = default)
    {
        ValidatePeriod(request.Month, request.Year);
        var room = await FindRoomAsync(request.RoomId, ct);

        if (await _db.UtilityReadings.AnyAsync(
                u => u.RoomId == room.Id && u.Month == request.Month && u.Year == request.Year, ct))
            throw new BusinessRuleException(
                $"A reading for room {room.Number} in {request.Month}/{request.Year} is already recorded.");
        await EnsureNoLaterReadingAsync(room.Id, request.Month, request.Year, ct);

        var reading = UtilityReading.Create(room.Id, request.Month, request.Year,
            room.LastElectricReading, room.LastWaterReading,
            request.ElectricReading, request.WaterReading, _clock.UtcNow);
        room.RecordReadings(request.ElectricReading, request.WaterReading);

        _db.UtilityReadings.Add(reading);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Recorded meter reading for room {Room} {Month}/{Year}: electric {Electric} kWh, water {Water} m3",
            RoomLabel(room), reading.Month, reading.Year, reading.ElectricUsage, reading.WaterUsage);

        return new UtilityReadingDto(reading.Id, reading.RoomId, room.Building?.Name ?? string.Empty, room.Number,
            reading.Month, reading.Year, reading.PreviousElectric, reading.PreviousWater,
            reading.ElectricReading, reading.WaterReading, reading.ElectricUsage, reading.WaterUsage,
            reading.RecordedAtUtc);
    }

    public async Task<List<UtilityReadingDto>> ListReadingsAsync(Guid? roomId, int? year, CancellationToken ct = default)
    {
        var query = _db.UtilityReadings.AsQueryable();
        if (roomId is not null) query = query.Where(u => u.RoomId == roomId);
        if (year is not null) query = query.Where(u => u.Year == year);

        return await query
            .OrderByDescending(u => u.Year).ThenByDescending(u => u.Month).ThenBy(u => u.Room!.Number)
            .Select(u => new UtilityReadingDto(u.Id, u.RoomId, u.Room!.Building!.Name, u.Room.Number,
                u.Month, u.Year, u.PreviousElectric, u.PreviousWater, u.ElectricReading, u.WaterReading,
                u.ElectricReading - u.PreviousElectric, u.WaterReading - u.PreviousWater, u.RecordedAtUtc))
            .ToListAsync(ct);
    }

    // ------------------------------------------------------------------
    // Pricing and invoices
    // ------------------------------------------------------------------

    /// <summary>
    /// Prices the room's consumption for a month and shows what every resident would pay
    /// (utilities split evenly plus each resident's signed contract room fee), without saving anything.
    /// </summary>
    public async Task<BillPreviewDto> PreviewAsync(GenerateInvoicesRequest request, CancellationToken ct = default)
    {
        var bill = await ResolveAsync(request, forGeneration: false, ct);
        var electricTotal = BillingCalculator.ElectricityAmount(bill.Kwh);
        var waterTotal = BillingCalculator.WaterAmount(bill.M3);
        var count = bill.Contracts.Count;

        var electricShare = Math.Round(electricTotal / count, 0);
        var waterShare = Math.Round(waterTotal / count, 0);
        var kwhShare = Math.Round(bill.Kwh / count, 2);
        var m3Share = Math.Round(bill.M3 / count, 2);

        var shares = bill.Contracts
            .Select(c => new BillShareDto(c.StudentCode, c.StudentName, kwhShare, m3Share, electricShare, waterShare,
                c.MonthlyPrice, electricShare + waterShare + c.MonthlyPrice))
            .ToList();

        return new BillPreviewDto(bill.Room.Id, bill.Room.Building?.Name ?? string.Empty, bill.Room.Number,
            bill.Month, bill.Year, bill.PreviousElectric, bill.PreviousWater, bill.NewElectric, bill.NewWater,
            bill.Kwh, bill.M3, electricTotal, waterTotal, count, bill.AlreadyInvoiced, shares);
    }

    /// <summary>
    /// Reads the room meters for a month, prices the whole room's consumption
    /// (progressive electricity tiers + water) and splits it equally among the residents
    /// whose contracts overlap that month and do not yet have an invoice for the month,
    /// charging each resident's contract room fee. One invoice per resident per month.
    /// </summary>
    public async Task<List<InvoiceDto>> GenerateForRoomAsync(GenerateInvoicesRequest request, CancellationToken ct = default)
    {
        var bill = await ResolveAsync(request, forGeneration: true, ct);

        var electricTotal = BillingCalculator.ElectricityAmount(bill.Kwh);
        var waterTotal = BillingCalculator.WaterAmount(bill.M3);
        var count = bill.Contracts.Count;
        var due = _clock.Today.AddDays(PaymentGraceDays);

        var invoices = bill.Contracts.Select(c => Invoice.Create(
            c.Id, bill.Month, bill.Year,
            Math.Round(bill.Kwh / count, 2), Math.Round(bill.M3 / count, 2),
            Math.Round(electricTotal / count, 0), Math.Round(waterTotal / count, 0),
            c.MonthlyPrice, due)).ToList();

        if (bill.Existing is null)
        {
            // The readings came with the request: keep them as the room's reading for the month.
            bill.Room.RecordReadings(bill.NewElectric, bill.NewWater);
            _db.UtilityReadings.Add(UtilityReading.Create(bill.Room.Id, bill.Month, bill.Year,
                bill.PreviousElectric, bill.PreviousWater, bill.NewElectric, bill.NewWater, _clock.UtcNow));
        }

        _db.Invoices.AddRange(invoices);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Created {Count} invoice(s) for room {Room} {Month}/{Year}: {Kwh} kWh, {M3} m3, room bill {Total} VND",
            invoices.Count, RoomLabel(bill.Room), bill.Month, bill.Year, bill.Kwh, bill.M3,
            electricTotal + waterTotal);

        var createdIds = invoices.Select(x => x.Id).ToList();
        return await _db.Invoices.Where(i => createdIds.Contains(i.Id))
            .OrderBy(i => i.Contract!.Student!.StudentCode)
            .Select(Projection).ToListAsync(ct);
    }

    public async Task<List<InvoiceDto>> ListAsync(int? month, int? year, InvoiceStatus? status, Guid? studentId,
        CancellationToken ct = default)
    {
        var query = _db.Invoices.AsQueryable();
        if (month is not null) query = query.Where(i => i.Month == month);
        if (year is not null) query = query.Where(i => i.Year == year);
        if (status is not null) query = query.Where(i => i.Status == status);
        if (studentId is not null) query = query.Where(i => i.Contract!.StudentId == studentId);

        return await query
            .OrderByDescending(i => i.Year)
            .ThenByDescending(i => i.Month)
            .ThenBy(i => i.Contract!.Student!.StudentCode)
            .Select(Projection).ToListAsync(ct);
    }

    public async Task<InvoiceDto> GetAsync(Guid id, Guid? requesterStudentId, CancellationToken ct = default)
    {
        var invoice = await _db.Invoices.Include(i => i.Contract).FirstOrDefaultAsync(i => i.Id == id, ct)
            ?? throw new NotFoundException("Invoice not found.");
        if (requesterStudentId is not null && invoice.Contract!.StudentId != requesterStudentId)
            throw new ForbiddenException("You can only view your own invoices.");

        return await _db.Invoices.Where(i => i.Id == id).Select(Projection).FirstAsync(ct);
    }

    /// <summary>Simulated payment: the cash desk marks the invoice as collected (no payment gateway).</summary>
    public async Task<InvoiceDto> PayAsync(Guid id, CancellationToken ct = default)
    {
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == id, ct)
            ?? throw new NotFoundException("Invoice not found.");
        invoice.MarkPaid(_clock.UtcNow);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation("Invoice {InvoiceId} ({Month}/{Year}) marked as paid: {Amount} VND",
            invoice.Id, invoice.Month, invoice.Year, invoice.TotalAmount);

        return await _db.Invoices.Where(i => i.Id == id).Select(Projection).FirstAsync(ct);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private sealed record ResidentContract(Guid Id, string StudentCode, string StudentName, decimal MonthlyPrice);

    private sealed record RoomBill(Room Room, int Month, int Year, List<ResidentContract> Contracts, bool AlreadyInvoiced,
        UtilityReading? Existing, decimal PreviousElectric, decimal PreviousWater,
        decimal NewElectric, decimal NewWater)
    {
        public decimal Kwh => NewElectric - PreviousElectric;
        public decimal M3 => NewWater - PreviousWater;
    }

    /// <summary>
    /// Works out who lived in the room during the month and which meter readings apply:
    /// the reading already recorded for the month, or the one that came with the request.
    /// </summary>
    private async Task<RoomBill> ResolveAsync(GenerateInvoicesRequest request, bool forGeneration, CancellationToken ct)
    {
        ValidatePeriod(request.Month, request.Year);
        var room = await FindRoomAsync(request.RoomId, ct);

        var firstDay = new DateOnly(request.Year, request.Month, 1);
        var lastDay = firstDay.AddMonths(1).AddDays(-1);

        var contracts = await _db.Contracts
            .Where(c => c.RoomId == room.Id && c.Status != ContractStatus.Terminated
                        && c.StartDate <= lastDay && c.EndDate >= firstDay)
            .OrderBy(c => c.Student!.StudentCode)
            .Select(c => new ResidentContract(c.Id, c.Student!.StudentCode, c.Student.FullName, c.MonthlyPrice))
            .ToListAsync(ct);
        if (contracts.Count == 0)
            throw new BusinessRuleException("No resident lived in this room during the selected month.");

        var contractIds = contracts.Select(c => c.Id).ToList();
        var invoicedIds = await _db.Invoices
            .Where(i => contractIds.Contains(i.ContractId)
                        && i.Month == request.Month && i.Year == request.Year)
            .Select(i => i.ContractId)
            .ToListAsync(ct);

        // Residents who already have an invoice for this month (for instance from an earlier room
        // before transferring) are skipped so remaining residents can still be billed.
        var uninvoiced = contracts.Where(c => !invoicedIds.Contains(c.Id)).ToList();
        var alreadyInvoiced = uninvoiced.Count == 0;
        if (alreadyInvoiced && forGeneration)
            throw new BusinessRuleException($"Invoices for room {room.Number} in {request.Month}/{request.Year} already exist.");

        var billContracts = alreadyInvoiced ? contracts : uninvoiced;

        var existing = await _db.UtilityReadings.FirstOrDefaultAsync(
            u => u.RoomId == room.Id && u.Month == request.Month && u.Year == request.Year, ct);
        if (existing is not null)
        {
            if ((request.ElectricReading is not null && request.ElectricReading != existing.ElectricReading)
                || (request.WaterReading is not null && request.WaterReading != existing.WaterReading))
                throw new BusinessRuleException(
                    "The submitted readings differ from the readings already recorded for this month.");

            return new RoomBill(room, request.Month, request.Year, billContracts, alreadyInvoiced, existing,
                existing.PreviousElectric, existing.PreviousWater, existing.ElectricReading, existing.WaterReading);
        }

        if (request.ElectricReading is null || request.WaterReading is null)
            throw new BusinessRuleException("Electric and water readings are required for this month.");
        await EnsureNoLaterReadingAsync(room.Id, request.Month, request.Year, ct);

        var newElectric = request.ElectricReading.Value;
        var newWater = request.WaterReading.Value;
        if (newElectric < room.LastElectricReading || newWater < room.LastWaterReading)
            throw new BusinessRuleException("New meter readings cannot be lower than the previous readings.");

        return new RoomBill(room, request.Month, request.Year, billContracts, alreadyInvoiced, null,
            room.LastElectricReading, room.LastWaterReading, newElectric, newWater);
    }

    private async Task<Room> FindRoomAsync(Guid roomId, CancellationToken ct) =>
        await _db.Rooms.Include(r => r.Building).FirstOrDefaultAsync(r => r.Id == roomId, ct)
        ?? throw new NotFoundException("Room not found.");

    private async Task EnsureNoLaterReadingAsync(Guid roomId, int month, int year, CancellationToken ct)
    {
        var hasLater = await _db.UtilityReadings.AnyAsync(
            u => u.RoomId == roomId && (u.Year > year || (u.Year == year && u.Month > month)), ct);
        if (hasLater)
            throw new BusinessRuleException("A reading for a later month has already been recorded for this room.");
    }

    private static void ValidatePeriod(int month, int year)
    {
        if (month is < 1 or > 12)
            throw new BusinessRuleException("Month must be between 1 and 12.");
        if (year is < 2000 or > 2100)
            throw new BusinessRuleException("Year is out of the supported range.");
    }

    private static string RoomLabel(Room room) => $"{room.Building?.Name}-{room.Number}";

    private static readonly System.Linq.Expressions.Expression<Func<Invoice, InvoiceDto>> Projection = i =>
        new InvoiceDto(i.Id, i.ContractId, i.Contract!.Student!.StudentCode, i.Contract.Student.FullName,
            i.Contract.Room!.Building!.Name, i.Contract.Room.Number, i.Month, i.Year,
            i.ElectricKwh, i.WaterM3, i.ElectricAmount, i.WaterAmount, i.RoomFee, i.TotalAmount,
            i.Status, i.DueDate, i.PaidAtUtc);
}
