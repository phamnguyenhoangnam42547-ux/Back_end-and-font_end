using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DormHub.Application.Dtos;
using DormHub.Domain;
using DormHub.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DormHub.Tests;

/// <summary>
/// Integration tests for billing, meter readings, simulated payment, dashboard and gate history
/// going through the full HTTP pipeline (<see cref="WebApplicationFactory{TEntryPoint}"/>).
/// </summary>
public class BillingIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed class DormHubApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbName = $"DormHubIntegrationTests-{Guid.NewGuid()}";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                var toRemove = services
                    .Where(d => d.ServiceType == typeof(DbContextOptions<AppDbContext>)
                             || d.ServiceType == typeof(DbContextOptions)
                             || (d.ServiceType.FullName?.Contains("DbContextOptionsConfiguration", StringComparison.Ordinal) ?? false))
                    .ToList();
                foreach (var descriptor in toRemove)
                    services.Remove(descriptor);

                services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(_dbName));
            });
        }
    }

    private static async Task<string> LoginAsync(HttpClient client, string username, string password)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password));
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        Assert.NotNull(body);
        return body!.AccessToken;
    }

    private static HttpRequestMessage Authed(HttpMethod method, string url, string token, object? payload = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (payload is not null)
            request.Content = JsonContent.Create(payload);
        return request;
    }

    private static async Task<RoomDto> CreateRoomWithResidentsAsync(
        HttpClient client,
        string adminToken,
        string managerToken,
        string roomNumber,
        decimal monthlyPrice,
        params string[] studentCodes)
    {
        using var buildingsReq = Authed(HttpMethod.Get, "/api/buildings", adminToken);
        var buildingsRes = await client.SendAsync(buildingsReq);
        buildingsRes.EnsureSuccessStatusCode();
        var buildings = await buildingsRes.Content.ReadFromJsonAsync<List<BuildingDto>>(JsonOptions);
        Assert.NotNull(buildings);
        var buildingId = buildings![0].Id;

        using var roomReq = Authed(HttpMethod.Post, "/api/rooms", adminToken,
            new CreateRoomRequest(buildingId, roomNumber, Math.Max(studentCodes.Length, 2), monthlyPrice));
        var roomRes = await client.SendAsync(roomReq);
        roomRes.EnsureSuccessStatusCode();
        var room = await roomRes.Content.ReadFromJsonAsync<RoomDto>(JsonOptions);
        Assert.NotNull(room);

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        foreach (var code in studentCodes)
        {
            using var studentReq = Authed(HttpMethod.Post, "/api/students", managerToken,
                new CreateStudentRequest(code, $"Student {code}", null, null, DbSeeder.StudentPassword));
            var studentRes = await client.SendAsync(studentReq);
            studentRes.EnsureSuccessStatusCode();
            var student = await studentRes.Content.ReadFromJsonAsync<StudentDto>(JsonOptions);
            Assert.NotNull(student);

            using var contractReq = Authed(HttpMethod.Post, "/api/contracts", managerToken,
                new CreateContractRequest(student!.Id, room!.Id, today.AddDays(-5), today.AddMonths(3)));
            var contractRes = await client.SendAsync(contractReq);
            contractRes.EnsureSuccessStatusCode();
        }

        return room!;
    }

    [Fact]
    public async Task GenerateAndPayInvoices_ViaApi_SplitsBillAndEnforcesPermissions()
    {
        using var factory = new DormHubApiFactory();
        using var client = factory.CreateClient();

        // Unauthenticated requests are rejected with 401
        var unauthRes = await client.GetAsync("/api/invoices");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthRes.StatusCode);

        var adminToken = await LoginAsync(client, "admin", DbSeeder.AdminPassword);
        var managerToken = await LoginAsync(client, "manager", DbSeeder.ManagerPassword);
        var room = await CreateRoomWithResidentsAsync(client, adminToken, managerToken,
            "INT-101", 300_000m, "INT001", "INT002");

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var generateRequest = new GenerateInvoicesRequest(room.Id, today.Month, today.Year, 150m, 3m);

        // Preview before creating invoices
        using var previewReq = Authed(HttpMethod.Post, "/api/invoices/preview", managerToken, generateRequest);
        var previewRes = await client.SendAsync(previewReq);
        Assert.Equal(HttpStatusCode.OK, previewRes.StatusCode);
        var preview = await previewRes.Content.ReadFromJsonAsync<BillPreviewDto>(JsonOptions);
        Assert.NotNull(preview);
        Assert.Equal(2, preview!.ResidentCount);
        Assert.False(preview.AlreadyInvoiced);
        Assert.Equal(375_000m, preview.ElectricTotal);
        Assert.Equal(30_000m, preview.WaterTotal);

        // Generate invoices for both residents
        using var genReq = Authed(HttpMethod.Post, "/api/invoices/generate", managerToken, generateRequest);
        var genRes = await client.SendAsync(genReq);
        Assert.Equal(HttpStatusCode.OK, genRes.StatusCode);
        var invoices = await genRes.Content.ReadFromJsonAsync<List<InvoiceDto>>(JsonOptions);
        Assert.NotNull(invoices);
        Assert.Equal(2, invoices!.Count);
        Assert.All(invoices, inv =>
        {
            Assert.Equal(187_500m, inv.ElectricAmount);
            Assert.Equal(15_000m, inv.WaterAmount);
            Assert.Equal(300_000m, inv.RoomFee);
            Assert.Equal(502_500m, inv.TotalAmount);
            Assert.Equal(InvoiceStatus.Unpaid, inv.Status);
        });

        var firstInvoice = invoices.Single(i => i.StudentCode == "INT001");
        var secondInvoice = invoices.Single(i => i.StudentCode == "INT002");

        // Pay the first invoice
        using var payReq = Authed(HttpMethod.Post, $"/api/invoices/{firstInvoice.Id}/pay", managerToken);
        var payRes = await client.SendAsync(payReq);
        Assert.Equal(HttpStatusCode.OK, payRes.StatusCode);
        var paid = await payRes.Content.ReadFromJsonAsync<InvoiceDto>(JsonOptions);
        Assert.NotNull(paid);
        Assert.Equal(InvoiceStatus.Paid, paid!.Status);
        Assert.NotNull(paid.PaidAtUtc);

        // Paying the same invoice twice returns 409 Conflict
        using var dupPayReq = Authed(HttpMethod.Post, $"/api/invoices/{firstInvoice.Id}/pay", managerToken);
        var dupPayRes = await client.SendAsync(dupPayReq);
        Assert.Equal(HttpStatusCode.Conflict, dupPayRes.StatusCode);

        // Student sees only their own paid invoice and cannot generate/collect payments (403 Forbidden)
        var studentToken = await LoginAsync(client, "INT001", DbSeeder.StudentPassword);
        using var myReq = Authed(HttpMethod.Get, "/api/me/invoices", studentToken);
        var myRes = await client.SendAsync(myReq);
        Assert.Equal(HttpStatusCode.OK, myRes.StatusCode);
        var myInvoices = await myRes.Content.ReadFromJsonAsync<List<InvoiceDto>>(JsonOptions);
        Assert.NotNull(myInvoices);
        var onlyMine = Assert.Single(myInvoices!);
        Assert.Equal(firstInvoice.Id, onlyMine.Id);
        Assert.Equal(InvoiceStatus.Paid, onlyMine.Status);

        using var forbiddenPayReq = Authed(HttpMethod.Post, $"/api/invoices/{secondInvoice.Id}/pay", studentToken);
        var forbiddenPayRes = await client.SendAsync(forbiddenPayReq);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenPayRes.StatusCode);

        using var forbiddenGenReq = Authed(HttpMethod.Post, "/api/invoices/generate", studentToken, generateRequest);
        var forbiddenGenRes = await client.SendAsync(forbiddenGenReq);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenGenRes.StatusCode);
    }

    [Fact]
    public async Task RecordReading_ThenGenerateWithoutReadings_AndQueryDashboardAndGateLogs()
    {
        using var factory = new DormHubApiFactory();
        using var client = factory.CreateClient();

        var adminToken = await LoginAsync(client, "admin", DbSeeder.AdminPassword);
        var managerToken = await LoginAsync(client, "manager", DbSeeder.ManagerPassword);
        var room = await CreateRoomWithResidentsAsync(client, adminToken, managerToken,
            "INT-102", 320_000m, "INT003");

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

        // Record meter readings first
        using var readingReq = Authed(HttpMethod.Post, "/api/readings", managerToken,
            new RecordReadingRequest(room.Id, today.Month, today.Year, 100m, 10m));
        var readingRes = await client.SendAsync(readingReq);
        Assert.Equal(HttpStatusCode.OK, readingRes.StatusCode);
        var reading = await readingRes.Content.ReadFromJsonAsync<UtilityReadingDto>(JsonOptions);
        Assert.NotNull(reading);
        Assert.Equal(100m, reading!.ElectricUsage);
        Assert.Equal(10m, reading.WaterUsage);

        // Generate invoice omitting readings (uses recorded reading)
        using var genReq = Authed(HttpMethod.Post, "/api/invoices/generate", managerToken,
            new GenerateInvoicesRequest(room.Id, today.Month, today.Year, null, null));
        var genRes = await client.SendAsync(genReq);
        Assert.Equal(HttpStatusCode.OK, genRes.StatusCode);
        var invoices = await genRes.Content.ReadFromJsonAsync<List<InvoiceDto>>(JsonOptions);
        Assert.NotNull(invoices);
        var created = Assert.Single(invoices!);
        // 100 kWh = 225,000 ; 10 m3 = 100,000 ; room = 320,000 => 645,000
        Assert.Equal(645_000m, created.TotalAmount);

        // Dashboard and gate logs endpoints respond with 200 for manager and 403 for student
        using var dashReq = Authed(HttpMethod.Get, $"/api/dashboard?year={today.Year}", managerToken);
        var dashRes = await client.SendAsync(dashReq);
        Assert.Equal(HttpStatusCode.OK, dashRes.StatusCode);
        var dashboard = await dashRes.Content.ReadFromJsonAsync<DashboardDto>(JsonOptions);
        Assert.NotNull(dashboard);
        Assert.True(dashboard!.UnpaidInvoices >= 1);

        using var logsReq = Authed(HttpMethod.Get, "/api/gate/logs", managerToken);
        var logsRes = await client.SendAsync(logsReq);
        Assert.Equal(HttpStatusCode.OK, logsRes.StatusCode);

        var studentToken = await LoginAsync(client, "INT003", DbSeeder.StudentPassword);
        using var studentDashReq = Authed(HttpMethod.Get, "/api/dashboard", studentToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(studentDashReq)).StatusCode);

        using var studentLogsReq = Authed(HttpMethod.Get, "/api/gate/logs", studentToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(studentLogsReq)).StatusCode);
    }

    [Fact]
    public async Task GenerateInvoices_EmptyRoomOrDuplicateMonth_Returns409Conflict()
    {
        using var factory = new DormHubApiFactory();
        using var client = factory.CreateClient();

        var adminToken = await LoginAsync(client, "admin", DbSeeder.AdminPassword);
        var managerToken = await LoginAsync(client, "manager", DbSeeder.ManagerPassword);

        var emptyRoom = await CreateRoomWithResidentsAsync(client, adminToken, managerToken,
            "INT-EMPTY", 300_000m);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

        using var emptyReq = Authed(HttpMethod.Post, "/api/invoices/generate", managerToken,
            new GenerateInvoicesRequest(emptyRoom.Id, today.Month, today.Year, 50m, 2m));
        var emptyRes = await client.SendAsync(emptyReq);
        Assert.Equal(HttpStatusCode.Conflict, emptyRes.StatusCode);

        var occupiedRoom = await CreateRoomWithResidentsAsync(client, adminToken, managerToken,
            "INT-OCC", 300_000m, "INT004");
        var validPayload = new GenerateInvoicesRequest(occupiedRoom.Id, today.Month, today.Year, 50m, 2m);

        using var firstGenReq = Authed(HttpMethod.Post, "/api/invoices/generate", managerToken, validPayload);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(firstGenReq)).StatusCode);

        using var dupGenReq = Authed(HttpMethod.Post, "/api/invoices/generate", managerToken, validPayload);
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(dupGenReq)).StatusCode);
    }

    [Fact]
    public async Task PreviewAndGenerateInvoices_ViaApi_UseContractPriceNotLaterRoomPriceChanges()
    {
        using var factory = new DormHubApiFactory();
        using var client = factory.CreateClient();

        var adminToken = await LoginAsync(client, "admin", DbSeeder.AdminPassword);
        var managerToken = await LoginAsync(client, "manager", DbSeeder.ManagerPassword);
        var room = await CreateRoomWithResidentsAsync(client, adminToken, managerToken,
            "INT-PRICE", 300_000m, "INT005");

        // Admin raises the room's monthly price; INT005 keeps 300,000 in their contract,
        // while INT006 signs a new contract at 400,000.
        using var patchReq = Authed(HttpMethod.Patch, $"/api/rooms/{room.Id}", adminToken,
            new UpdateRoomRequest(null, null, 400_000m));
        var patchRes = await client.SendAsync(patchReq);
        Assert.Equal(HttpStatusCode.OK, patchRes.StatusCode);

        using var s2Req = Authed(HttpMethod.Post, "/api/students", managerToken,
            new CreateStudentRequest("INT006", "Student INT006", null, null, DbSeeder.StudentPassword));
        var s2Res = await client.SendAsync(s2Req);
        s2Res.EnsureSuccessStatusCode();
        var s2 = await s2Res.Content.ReadFromJsonAsync<StudentDto>(JsonOptions);

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        using var c2Req = Authed(HttpMethod.Post, "/api/contracts", managerToken,
            new CreateContractRequest(s2!.Id, room.Id, today.AddDays(-1), today.AddMonths(3)));
        var c2Res = await client.SendAsync(c2Req);
        c2Res.EnsureSuccessStatusCode();

        // 100 kWh = 225,000 (112,500 each) ; 2 m3 = 20,000 (10,000 each)
        var reqPayload = new GenerateInvoicesRequest(room.Id, today.Month, today.Year, 100m, 2m);
        using var previewReq = Authed(HttpMethod.Post, "/api/invoices/preview", managerToken, reqPayload);
        var previewRes = await client.SendAsync(previewReq);
        Assert.Equal(HttpStatusCode.OK, previewRes.StatusCode);
        var preview = await previewRes.Content.ReadFromJsonAsync<BillPreviewDto>(JsonOptions);
        Assert.NotNull(preview);
        Assert.Equal(300_000m, preview!.Shares.Single(s => s.StudentCode == "INT005").RoomFee);
        Assert.Equal(400_000m, preview.Shares.Single(s => s.StudentCode == "INT006").RoomFee);

        using var genReq = Authed(HttpMethod.Post, "/api/invoices/generate", managerToken, reqPayload);
        var genRes = await client.SendAsync(genReq);
        Assert.Equal(HttpStatusCode.OK, genRes.StatusCode);
        var invoices = await genRes.Content.ReadFromJsonAsync<List<InvoiceDto>>(JsonOptions);
        Assert.NotNull(invoices);
        var inv1 = invoices!.Single(i => i.StudentCode == "INT005");
        var inv2 = invoices.Single(i => i.StudentCode == "INT006");
        Assert.Equal((300_000m, 422_500m), (inv1.RoomFee, inv1.TotalAmount));
        Assert.Equal((400_000m, 522_500m), (inv2.RoomFee, inv2.TotalAmount));
    }

    [Fact]
    public async Task GenerateInvoices_SkipsResidentAlreadyInvoicedInPreviousRoom_ViaApi()
    {
        using var factory = new DormHubApiFactory();
        using var client = factory.CreateClient();

        var adminToken = await LoginAsync(client, "admin", DbSeeder.AdminPassword);
        var managerToken = await LoginAsync(client, "manager", DbSeeder.ManagerPassword);
        var room1 = await CreateRoomWithResidentsAsync(client, adminToken, managerToken,
            "INT-T1", 300_000m, "INT007");
        var room2 = await CreateRoomWithResidentsAsync(client, adminToken, managerToken,
            "INT-T2", 350_000m, "INT008");

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

        // Bill room1 (INT007) for this month
        using var r1GenReq = Authed(HttpMethod.Post, "/api/invoices/generate", managerToken,
            new GenerateInvoicesRequest(room1.Id, today.Month, today.Year, 50m, 2m));
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(r1GenReq)).StatusCode);

        // Transfer INT007 to room2
        using var contractsReq = Authed(HttpMethod.Get, "/api/contracts", managerToken);
        var contractsRes = await client.SendAsync(contractsReq);
        contractsRes.EnsureSuccessStatusCode();
        var allContracts = await contractsRes.Content.ReadFromJsonAsync<List<ContractDto>>(JsonOptions);
        var lanContract = allContracts!.Single(c => c.StudentCode == "INT007");

        using var transferReq = Authed(HttpMethod.Post, "/api/rooms/transfer", managerToken,
            new TransferRoomRequest(lanContract.Id, room2.Id));
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(transferReq)).StatusCode);

        // Preview & generate room2: INT007 is skipped, INT008 receives room2's bill
        var r2Payload = new GenerateInvoicesRequest(room2.Id, today.Month, today.Year, 60m, 3m);
        using var r2PreviewReq = Authed(HttpMethod.Post, "/api/invoices/preview", managerToken, r2Payload);
        var r2PreviewRes = await client.SendAsync(r2PreviewReq);
        Assert.Equal(HttpStatusCode.OK, r2PreviewRes.StatusCode);
        var r2Preview = await r2PreviewRes.Content.ReadFromJsonAsync<BillPreviewDto>(JsonOptions);
        Assert.False(r2Preview!.AlreadyInvoiced);
        Assert.Equal(1, r2Preview.ResidentCount);
        var onlyShare = Assert.Single(r2Preview.Shares);
        Assert.Equal("INT008", onlyShare.StudentCode);

        using var r2GenReq = Authed(HttpMethod.Post, "/api/invoices/generate", managerToken, r2Payload);
        var r2GenRes = await client.SendAsync(r2GenReq);
        Assert.Equal(HttpStatusCode.OK, r2GenRes.StatusCode);
        var r2Invoices = await r2GenRes.Content.ReadFromJsonAsync<List<InvoiceDto>>(JsonOptions);
        Assert.NotNull(r2Invoices);
        var hoaInvoice = Assert.Single(r2Invoices!);
        Assert.Equal("INT008", hoaInvoice.StudentCode);
        // 60 kWh = 125,000 ; 3 m3 = 30,000 ; room2 fee = 350,000 -> 505,000
        Assert.Equal(505_000m, hoaInvoice.TotalAmount);
    }
}
