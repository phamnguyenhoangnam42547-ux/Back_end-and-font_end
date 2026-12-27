using System.Data;
using System.Data.Common;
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
        var useTransaction = _db.Database.IsRelational();
        var tx = useTransaction ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        try
        {
            var room = await FindRoomAsync(request.RoomId, ct);

            if (await _db.UtilityReadings.AnyAsync(
                    u => u.RoomId == room.Id && u.Month == request.Month && u.Year == request.Year, ct))
                throw new BusinessRuleException(
                    $"Đã ghi nhận chỉ số của phòng {room.Number} tháng {request.Month}/{request.Year}.");
            await EnsureNoLaterReadingAsync(room.Id, request.Month, request.Year, ct);

            var reading = UtilityReading.Create(room.Id, request.Month, request.Year,
                room.LastElectricReading, room.LastWaterReading,
                request.ElectricReading, request.WaterReading, _clock.UtcNow);
            room.RecordReadings(request.ElectricReading, request.WaterReading);

            _db.UtilityReadings.Add(reading);
            await SaveBillingChangesAsync(ct);

            if (tx is not null)
                await tx.CommitAsync(ct);

            _logger.LogInformation(
                "Recorded meter reading for room {Room} {Month}/{Year}: electric {Electric} kWh, water {Water} m3",
                RoomLabel(room), reading.Month, reading.Year, reading.ElectricUsage, reading.WaterUsage);

            return new UtilityReadingDto(reading.Id, reading.RoomId, room.Building?.Name ?? string.Empty, room.Number,
                reading.Month, reading.Year, reading.PreviousElectric, reading.PreviousWater,
                reading.ElectricReading, reading.WaterReading, reading.ElectricUsage, reading.WaterUsage,
                reading.RecordedAtUtc);
        }
        finally
        {
            if (tx is not null)
                await tx.DisposeAsync();
        }
    }

    /// <summary>Deletes the latest un-invoiced meter reading of a room and reverts its last meter values.</summary>
    public async Task DeleteReadingAsync(Guid id, CancellationToken ct = default)
    {
        var useTransaction = _db.Database.IsRelational();
        var tx = useTransaction ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        try
        {
            var reading = await _db.UtilityReadings.FirstOrDefaultAsync(u => u.Id == id, ct)
                          ?? throw new NotFoundException("Không tìm thấy chỉ số điện nước.");

            if (reading.IsInvoiced)
                throw new BusinessRuleException("Không thể xóa chỉ số đã được lập hóa đơn.");

            var hasLater = await _db.UtilityReadings.AnyAsync(
                u => u.RoomId == reading.RoomId
                     && (u.Year > reading.Year || (u.Year == reading.Year && u.Month > reading.Month)), ct);
            if (hasLater)
                throw new BusinessRuleException("Chỉ có thể xóa chỉ số của tháng ghi gần nhất.");

            var room = await FindRoomAsync(reading.RoomId, ct);
            room.RevertReadings(reading.PreviousElectric, reading.PreviousWater);
            _db.UtilityReadings.Remove(reading);

            await SaveBillingChangesAsync(ct);
            if (tx is not null)
                await tx.CommitAsync(ct);

            _logger.LogInformation("Deleted meter reading {ReadingId} for room {Room} {Month}/{Year}",
                reading.Id, RoomLabel(room), reading.Month, reading.Year);
        }
        finally
        {
            if (tx is not null)
                await tx.DisposeAsync();
        }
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
    /// Prices the room's consumption for a month and shows what every resident would pay,
    /// without saving anything.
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
            .OrderBy(c => c.StudentCode)
            .Select(r => new BillShareDto(r.StudentCode, r.StudentName, kwhShare, m3Share, electricShare, waterShare, r.MonthlyPrice,
                electricShare + waterShare + r.MonthlyPrice))
            .ToList();

        return new BillPreviewDto(bill.Room.Id, bill.Room.Building?.Name ?? string.Empty, bill.Room.Number,
            bill.Month, bill.Year, bill.PreviousElectric, bill.PreviousWater, bill.NewElectric, bill.NewWater,
            bill.Kwh, bill.M3, electricTotal, waterTotal, count, bill.AlreadyInvoiced, shares);
    }

    /// <summary>
    /// Reads the room meters for a month, prices the whole room's consumption
    /// (progressive electricity tiers + water) and splits it equally among the residents
    /// whose contracts overlap that month. One invoice per resident per month.
    /// </summary>
    public async Task<List<InvoiceDto>> GenerateForRoomAsync(GenerateInvoicesRequest request, CancellationToken ct = default)
    {
        var useTransaction = _db.Database.IsRelational();
        var tx = useTransaction ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
        try
        {
            var bill = await ResolveAsync(request, forGeneration: true, ct);

            var electricTotal = BillingCalculator.ElectricityAmount(bill.Kwh);
            var waterTotal = BillingCalculator.WaterAmount(bill.M3);
            var count = bill.Contracts.Count;
            var due = _clock.Today.AddDays(PaymentGraceDays);

            var invoices = bill.Contracts.Select(contract => Invoice.Create(
                contract.Id, bill.Month, bill.Year,
                Math.Round(bill.Kwh / count, 2), Math.Round(bill.M3 / count, 2),
                Math.Round(electricTotal / count, 0), Math.Round(waterTotal / count, 0),
                contract.MonthlyPrice, due)).ToList();

            if (bill.Existing is null)
            {
                // The readings came with the request: keep them as the room's reading for the month.
                bill.Room.RecordReadings(bill.NewElectric, bill.NewWater);
                var reading = UtilityReading.Create(bill.Room.Id, bill.Month, bill.Year,
                    bill.PreviousElectric, bill.PreviousWater, bill.NewElectric, bill.NewWater, _clock.UtcNow);
                reading.MarkInvoiced();
                _db.UtilityReadings.Add(reading);
            }
            else
            {
                bill.Existing.MarkInvoiced();
            }

            _db.Invoices.AddRange(invoices);
            await SaveBillingChangesAsync(ct);

            if (tx is not null)
                await tx.CommitAsync(ct);

            _logger.LogInformation(
                "Created {Count} invoice(s) for room {Room} {Month}/{Year}: {Kwh} kWh, {M3} m3, room bill {Total} VND",
                invoices.Count, RoomLabel(bill.Room), bill.Month, bill.Year, bill.Kwh, bill.M3,
                electricTotal + waterTotal);

            var createdIds = invoices.Select(x => x.Id).ToList();
            return await _db.Invoices.Where(i => createdIds.Contains(i.Id))
                .OrderBy(i => i.Contract!.Student!.StudentCode)
                .Select(Projection).ToListAsync(ct);
        }
        finally
        {
            if (tx is not null)
                await tx.DisposeAsync();
        }
    }

    public async Task<List<InvoiceDto>> ListAsync(int? month, int? year, InvoiceStatus? status, Guid? studentId,
        CancellationToken ct = default) =>
        await BuildInvoiceListQuery(month, year, status, studentId)
            .OrderByDescending(i => i.Year)
            .ThenByDescending(i => i.Month)
            .ThenBy(i => i.Contract!.Student!.StudentCode)
            .Select(Projection).ToListAsync(ct);

    public async Task<PagedResult<InvoiceDto>> ListPagedAsync(
        int? month,
        int? year,
        InvoiceStatus? status,
        Guid? studentId,
        int page,
        int pageSize,
        CancellationToken ct = default) =>
        await BuildInvoiceListQuery(month, year, status, studentId)
            .OrderByDescending(i => i.Year)
            .ThenByDescending(i => i.Month)
            .ThenBy(i => i.Contract!.Student!.StudentCode)
            .Select(Projection)
            .ToPagedResultAsync(page, pageSize, ct);

    private IQueryable<Invoice> BuildInvoiceListQuery(
        int? month, int? year, InvoiceStatus? status, Guid? studentId)
    {
        var query = _db.Invoices.AsQueryable();
        if (month is not null) query = query.Where(i => i.Month == month);
        if (year is not null) query = query.Where(i => i.Year == year);
        if (status is not null) query = query.Where(i => i.Status == status);
        if (studentId is not null) query = query.Where(i => i.Contract!.StudentId == studentId);
        return query;
    }

    public async Task<InvoiceDto> GetAsync(Guid id, Guid? requesterStudentId, CancellationToken ct = default)
    {
        var invoice = await _db.Invoices.Include(i => i.Contract).FirstOrDefaultAsync(i => i.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy hóa đơn.");
        if (requesterStudentId is not null && invoice.Contract!.StudentId != requesterStudentId)
            throw new ForbiddenException("Bạn chỉ có thể xem hóa đơn của chính mình.");

        return await _db.Invoices.Where(i => i.Id == id).Select(Projection).FirstAsync(ct);
    }

    /// <summary>Simulated payment: the cash desk marks the invoice as collected (no payment gateway).</summary>
    public async Task<InvoiceDto> PayAsync(Guid id, CancellationToken ct = default)
    {
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == id, ct)
            ?? throw new NotFoundException("Không tìm thấy hóa đơn.");
        invoice.MarkPaid(_clock.UtcNow);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation("Invoice {InvoiceId} ({Month}/{Year}) marked as paid: {Amount} VND",
            invoice.Id, invoice.Month, invoice.Year, invoice.TotalAmount);

        return await _db.Invoices.Where(i => i.Id == id).Select(Projection).FirstAsync(ct);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private sealed record BillContract(Guid Id, string StudentCode, string StudentName, decimal MonthlyPrice);

    private sealed record RoomBill(Room Room, int Month, int Year, List<BillContract> Contracts, bool AlreadyInvoiced,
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
            .Where(c => c.RoomId == room.Id
                        && (c.Status == ContractStatus.Active || c.Status == ContractStatus.Expired)
                        && c.StartDate <= lastDay && c.EndDate >= firstDay)
            .Select(c => new BillContract(c.Id, c.Student!.StudentCode, c.Student.FullName, c.MonthlyPrice))
            .ToListAsync(ct);
        if (contracts.Count == 0)
            throw new BusinessRuleException("Không có sinh viên nào ở phòng này trong tháng đã chọn.");

        var contractIds = contracts.Select(c => c.Id).ToList();
        var existing = await _db.UtilityReadings.FirstOrDefaultAsync(
            u => u.RoomId == room.Id && u.Month == request.Month && u.Year == request.Year, ct);

        var invoicedIds = await _db.Invoices
            .Where(i => contractIds.Contains(i.ContractId)
                        && i.Month == request.Month && i.Year == request.Year)
            .Select(i => i.ContractId)
            .ToListAsync(ct);

        var roomAlreadyInvoiced = existing?.IsInvoiced ?? false;
        var billableContracts = contracts.Where(c => !invoicedIds.Contains(c.Id)).ToList();
        var invoiced = roomAlreadyInvoiced || billableContracts.Count == 0;
        if (invoiced && forGeneration)
            throw new BusinessRuleException($"Hóa đơn của phòng {room.Number} tháng {request.Month}/{request.Year} đã tồn tại.");

        // For Preview on an already-invoiced room, keep original list to avoid dividing by zero.
        var targetContracts = billableContracts.Count > 0 ? billableContracts : contracts;

        if (existing is not null)
        {
            if ((request.ElectricReading is not null && request.ElectricReading != existing.ElectricReading)
                || (request.WaterReading is not null && request.WaterReading != existing.WaterReading))
                throw new BusinessRuleException(
                    "Chỉ số đã nhập khác với chỉ số đã ghi nhận trong tháng này.");

            return new RoomBill(room, request.Month, request.Year, targetContracts, invoiced, existing,
                existing.PreviousElectric, existing.PreviousWater, existing.ElectricReading, existing.WaterReading);
        }

        if (request.ElectricReading is null || request.WaterReading is null)
            throw new BusinessRuleException("Cần nhập chỉ số điện và nước cho tháng này.");
        await EnsureNoLaterReadingAsync(room.Id, request.Month, request.Year, ct);

        var newElectric = request.ElectricReading.Value;
        var newWater = request.WaterReading.Value;
        if (newElectric < room.LastElectricReading || newWater < room.LastWaterReading)
            throw new BusinessRuleException("Chỉ số mới không được thấp hơn chỉ số trước đó.");

        return new RoomBill(room, request.Month, request.Year, targetContracts, invoiced, null,
            room.LastElectricReading, room.LastWaterReading, newElectric, newWater);
    }

    private async Task<Room> FindRoomAsync(Guid roomId, CancellationToken ct) =>
        await _db.Rooms.Include(r => r.Building).FirstOrDefaultAsync(r => r.Id == roomId, ct)
        ?? throw new NotFoundException("Không tìm thấy phòng.");

    private async Task EnsureNoLaterReadingAsync(Guid roomId, int month, int year, CancellationToken ct)
    {
        var hasLater = await _db.UtilityReadings.AnyAsync(
            u => u.RoomId == roomId && (u.Year > year || (u.Year == year && u.Month > month)), ct);
        if (hasLater)
            throw new BusinessRuleException("Phòng này đã có chỉ số của tháng sau.");
    }

    private async Task SaveBillingChangesAsync(CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is DbUpdateConcurrencyException
                                   || ex.GetBaseException() is DbException { SqlState: "40001" or "23505" })
        {
            throw new BusinessRuleException(
                "Chỉ số hoặc hóa đơn của phòng này vừa được người khác cập nhật. Hãy tải lại và thử lại.");
        }
    }

    private void ValidatePeriod(int month, int year)
    {
        if (month is < 1 or > 12)
            throw new BusinessRuleException("Tháng phải từ 1 đến 12.");
        if (year is < 2000 or > 2100)
            throw new BusinessRuleException("Năm nằm ngoài phạm vi hỗ trợ.");

        var maxAllowed = new DateOnly(_clock.Today.Year, _clock.Today.Month, 1).AddMonths(1);
        var requested = new DateOnly(year, month, 1);
        if (requested > maxAllowed)
            throw new BusinessRuleException("Không thể ghi chỉ số hoặc lập hóa đơn quá xa trong tương lai.");
    }

    private static string RoomLabel(Room room) => $"{room.Building?.Name}-{room.Number}";

    private static readonly System.Linq.Expressions.Expression<Func<Invoice, InvoiceDto>> Projection = i =>
        new InvoiceDto(i.Id, i.ContractId, i.Contract!.Student!.StudentCode, i.Contract.Student.FullName,
            i.Contract.Room!.Building!.Name, i.Contract.Room.Number, i.Month, i.Year,
            i.ElectricKwh, i.WaterM3, i.ElectricAmount, i.WaterAmount, i.RoomFee, i.TotalAmount,
            i.Status, i.DueDate, i.PaidAtUtc);
}
