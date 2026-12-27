using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DormHub.Application.Dtos;
using DormHub.Application.Services;
using DormHub.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DormHub.Tests;

public class PaginationTests
{
    [Fact]
    public void Normalize_ClampsInvalidPageAndOversizedPageSize()
    {
        Assert.Equal((1, PaginationExtensions.DefaultPageSize), PaginationExtensions.Normalize(0, 0));
        Assert.Equal((1, PaginationExtensions.DefaultPageSize), PaginationExtensions.Normalize(-5, -10));
        Assert.Equal((3, PaginationExtensions.MaxPageSize), PaginationExtensions.Normalize(3, 999));
        Assert.Equal((2, 10), PaginationExtensions.Normalize(2, 10));
    }

    [Fact]
    public async Task Services_ListPaged_ReturnsCorrectSliceAndTotals()
    {
        var f = new TestFixture();
        for (var i = 1; i <= 5; i++)
        {
            var room = await f.AddRoomAsync(2, number: $"A10{i}");
            var student = await f.Students.CreateAsync(new CreateStudentRequest($"SV00{i}", $"Student {i}", null, null, "secret1"));
            await f.AssignAsync(student.Id, room.Id);
        }

        var page1 = await f.Students.ListPagedAsync(null, 1, 2);
        Assert.Equal(5, page1.TotalCount);
        Assert.Equal(3, page1.TotalPages);
        Assert.Equal(2, page1.Items.Count);
        Assert.Equal("SV001", page1.Items[0].StudentCode);
        Assert.Equal("A101", page1.Items[0].RoomNumber);

        var page3 = await f.Students.ListPagedAsync(null, 3, 2);
        Assert.Single(page3.Items);
        Assert.Equal("SV005", page3.Items[0].StudentCode);

        var pagedRooms = await f.Rooms.ListPagedAsync(false, null, 2, 2);
        Assert.Equal(5, pagedRooms.TotalCount);
        Assert.Equal(3, pagedRooms.TotalPages);
        Assert.Equal(2, pagedRooms.Items.Count);

        var pagedContracts = await f.Contracts.ListPagedAsync(null, null, 1, 3);
        Assert.Equal(5, pagedContracts.TotalCount);
        Assert.Equal(2, pagedContracts.TotalPages);
        Assert.Equal(3, pagedContracts.Items.Count);
    }

    private sealed class ApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbName = $"PaginationTests-{Guid.NewGuid()}";

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.ConfigureServices(services =>
            {
                foreach (var descriptor in services
                             .Where(d => d.ServiceType == typeof(DbContextOptions<AppDbContext>)
                                      || d.ServiceType == typeof(DbContextOptions)
                                      || (d.ServiceType.FullName?.Contains("DbContextOptionsConfiguration", StringComparison.Ordinal) ?? false))
                             .ToList())
                {
                    services.Remove(descriptor);
                }
                services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(_dbName));
            });
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task HttpEndpoints_Paged_ReturnExpectedResultsAndEnforceAuth()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/students/paged")).StatusCode);

        var loginRes = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("manager", DbSeeder.ManagerPassword));
        loginRes.EnsureSuccessStatusCode();
        var token = (await loginRes.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions))!.AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var students = await client.GetFromJsonAsync<PagedResult<StudentDto>>("/api/students/paged?page=1&pageSize=2", JsonOptions);
        Assert.Equal(3, students!.TotalCount);
        Assert.Equal(2, students.TotalPages);
        Assert.Equal(2, students.Items.Count);

        var rooms = await client.GetFromJsonAsync<PagedResult<RoomDto>>("/api/rooms/paged?page=1&pageSize=2", JsonOptions);
        Assert.Equal(5, rooms!.TotalCount);
        Assert.Equal(3, rooms.TotalPages);

        var contracts = await client.GetFromJsonAsync<PagedResult<ContractDto>>("/api/contracts/paged?page=1&pageSize=1", JsonOptions);
        Assert.Equal(2, contracts!.TotalCount);
        Assert.Equal(2, contracts.TotalPages);
        Assert.Single(contracts.Items);

        var invoices = await client.GetFromJsonAsync<PagedResult<InvoiceDto>>("/api/invoices/paged?page=1&pageSize=10", JsonOptions);
        Assert.Equal(0, invoices!.TotalCount);
        Assert.Equal(0, invoices.TotalPages);

        var apps = await client.GetFromJsonAsync<PagedResult<ApplicationDto>>("/api/applications/paged?page=1&pageSize=10", JsonOptions);
        Assert.Equal(0, apps!.TotalCount);
        Assert.Equal(0, apps.TotalPages);
    }
}
