using DormHub.Application.Abstractions;
using DormHub.Application.Services;
using DormHub.Domain;
using DormHub.Domain.Common;
using DormHub.Domain.Entities;
using DormHub.Infrastructure.Persistence;
using DormHub.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DormHub.Tests;

/// <summary>
/// Hai người cùng sửa một hợp đồng: người lưu sau phải nhận lỗi xung đột (409), không được ghi đè.
/// Dùng hai DbContext trên cùng một kho in-memory để mô phỏng hai request đồng thời.
/// </summary>
public class ContractConcurrencyTests
{
    [Fact]
    public async Task StaleContractUpdate_IsRejectedAsConflict_AndDoesNotOverwrite()
    {
        var clock = new FakeClock();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var qr = new HmacQrTokenService(Options.Create(new QrOptions { Secret = "unit-test-qr-secret-0123456789abcdef" }));

        Guid contractId;
        await using (var seed = new AppDbContext(options))
        {
            var building = new Building("Block A", null);
            var room = new Room(building.Id, "A101", 2, 300_000m);
            var student = new Student("SV001", "Student SV001", null, null);
            seed.Buildings.Add(building);
            seed.Rooms.Add(room);
            seed.Students.Add(student);

            var today = ((IClock)clock).Today;
            var contract = Contract.Create(student.Id, room.Id, today.AddDays(1), today.AddMonths(6), today,
                Contract.FormatNumber(today.Year, 1), room.MonthlyPrice);
            seed.Contracts.Add(contract);
            await seed.SaveChangesAsync();
            contractId = contract.Id;
        }

        await using var dbA = new AppDbContext(options);
        await using var dbB = new AppDbContext(options);
        var serviceA = new ContractService(dbA, clock, qr, new FakeQrRenderer());
        var serviceB = new ContractService(dbB, clock, qr, new FakeQrRenderer());

        // B nạp hợp đồng trước khi A sửa: bản B đang giữ là bản cũ (chờ nhân viên xác nhận).
        await dbB.Contracts.SingleAsync(c => c.Id == contractId);

        // A xác nhận và lưu thành công.
        await serviceA.ConfirmByStaffAsync(contractId);

        // B xác nhận bằng bản cũ: phải bị từ chối với thông báo xung đột, không được ghi đè.
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => serviceB.ConfirmByStaffAsync(contractId));
        Assert.Contains("tải lại", ex.Message);

        await using var check = new AppDbContext(options);
        var stored = await check.Contracts.SingleAsync(c => c.Id == contractId);
        Assert.Equal(ContractStatus.PendingStudentConfirmation, stored.Status);
    }
}
