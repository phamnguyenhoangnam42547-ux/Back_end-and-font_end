using DormHub.Application.Abstractions;
using DormHub.Application.Dtos;
using DormHub.Domain;
using Microsoft.EntityFrameworkCore;

namespace DormHub.Application.Services;

/// <summary>Overview figures for the admin dashboard: rooms, residents, revenue and unpaid invoices.</summary>
public class DashboardService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public DashboardService(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<DashboardDto> GetAsync(int? year, CancellationToken ct = default)
    {
        var today = _clock.Today;
        var reportYear = year ?? today.Year;

        // Rooms and beds. A room counts as vacant when it is available and has at least one free bed.
        var rooms = await _db.Rooms.Select(r => new { r.Id, r.Capacity, r.Status }).ToListAsync(ct);
        var occupancy = await _db.Contracts
            .Where(c => (c.Status == ContractStatus.Active
                         || c.Status == ContractStatus.PendingStaffConfirmation
                         || c.Status == ContractStatus.PendingStudentConfirmation)
                        && c.EndDate >= today)
            .GroupBy(c => c.RoomId)
            .Select(g => new { RoomId = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var occupiedByRoom = occupancy.ToDictionary(x => x.RoomId, x => x.Count);
        Func<Guid, int> occupiedOf = id => occupiedByRoom.TryGetValue(id, out var n) ? n : 0;

        var totalBeds = rooms.Sum(r => r.Capacity);
        var occupiedBeds = rooms.Sum(r => occupiedOf(r.Id));
        var vacantRooms = rooms.Count(r => r.Status == RoomStatus.Available && occupiedOf(r.Id) < r.Capacity);

        var studentCount = await _db.Students.CountAsync(ct);
        var activeContracts = await _db.Contracts.CountAsync(
            c => c.Status == ContractStatus.Active && c.EndDate >= today, ct);

        // Money.
        var totalRevenue = await _db.Invoices
            .Where(i => i.Status == InvoiceStatus.Paid)
            .SumAsync(i => i.TotalAmount, ct);

        var unpaid = _db.Invoices.Where(i => i.Status == InvoiceStatus.Unpaid);
        var unpaidCount = await unpaid.CountAsync(ct);
        var unpaidAmount = await unpaid.SumAsync(i => i.TotalAmount, ct);
        var overdueCount = await unpaid.CountAsync(i => i.DueDate < today, ct);

        var yearRows = await _db.Invoices
            .Where(i => i.Year == reportYear)
            .Select(i => new { i.Month, i.TotalAmount, i.Status })
            .ToListAsync(ct);
        var monthly = Enumerable.Range(1, 12)
            .Select(m => new MonthlyRevenueDto(
                m,
                yearRows.Where(r => r.Month == m).Sum(r => r.TotalAmount),
                yearRows.Where(r => r.Month == m && r.Status == InvoiceStatus.Paid).Sum(r => r.TotalAmount)))
            .ToList();

        return new DashboardDto(reportYear, rooms.Count, vacantRooms, totalBeds, occupiedBeds,
            studentCount, activeContracts, totalRevenue, monthly.Sum(m => m.Collected),
            unpaidCount, unpaidAmount, overdueCount, monthly);
    }
}
