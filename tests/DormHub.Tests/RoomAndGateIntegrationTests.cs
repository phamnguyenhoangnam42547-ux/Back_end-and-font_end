using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DormHub.Application.Abstractions;
using DormHub.Application.Dtos;
using DormHub.Domain;
using DormHub.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DormHub.Tests;

/// <summary>
/// Full HTTP pipeline integration tests for buildings, rooms, capacity enforcement (409),
/// room transfers, student updates, and gate QR validation/expiration.
/// </summary>
public class RoomAndGateIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed class DormHubApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbName = $"DormHubRoomGateTests-{Guid.NewGuid()}";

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

    [Fact]
    public async Task AssignToFullRoom_Returns409Conflict_AndTransferUpdatesVacancyCache()
    {
        using var factory = new DormHubApiFactory();
        using var client = factory.CreateClient();

        var adminToken = await LoginAsync(client, "admin", DbSeeder.AdminPassword);
        var managerToken = await LoginAsync(client, "manager", DbSeeder.ManagerPassword);

        // Admin creates a new building and two rooms (capacity 1 each)
        using var bReq = Authed(HttpMethod.Post, "/api/buildings", adminToken, new CreateBuildingRequest("Block T", "Khu Thu Nghiem"));
        var bRes = await client.SendAsync(bReq);
        Assert.Equal(HttpStatusCode.OK, bRes.StatusCode);
        var building = await bRes.Content.ReadFromJsonAsync<BuildingDto>(JsonOptions);
        Assert.NotNull(building);

        using var r1Req = Authed(HttpMethod.Post, "/api/rooms", adminToken, new CreateRoomRequest(building!.Id, "T101", 1, 300_000m));
        var r1 = await (await client.SendAsync(r1Req)).Content.ReadFromJsonAsync<RoomDto>(JsonOptions);
        using var r2Req = Authed(HttpMethod.Post, "/api/rooms", adminToken, new CreateRoomRequest(building.Id, "T102", 1, 320_000m));
        var r2 = await (await client.SendAsync(r2Req)).Content.ReadFromJsonAsync<RoomDto>(JsonOptions);
        Assert.NotNull(r1);
        Assert.NotNull(r2);

        // Manager cannot create rooms (403 Forbidden)
        using var forbiddenRoomReq = Authed(HttpMethod.Post, "/api/rooms", managerToken, new CreateRoomRequest(building.Id, "T103", 2, 300_000m));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(forbiddenRoomReq)).StatusCode);

        // Create two students and update one of them
        using var s1Req = Authed(HttpMethod.Post, "/api/students", managerToken,
            new CreateStudentRequest("RM001", "Le Minh", "minh@dthu.edu.vn", "0901", DbSeeder.StudentPassword));
        var s1 = await (await client.SendAsync(s1Req)).Content.ReadFromJsonAsync<StudentDto>(JsonOptions);

        using var updateS1Req = Authed(HttpMethod.Put, $"/api/students/{s1!.Id}", managerToken,
            new UpdateStudentRequest("Le Minh Tuan", "tuan@dthu.edu.vn", "0909999999"));
        var updateS1Res = await client.SendAsync(updateS1Req);
        Assert.Equal(HttpStatusCode.OK, updateS1Res.StatusCode);
        var updatedS1 = await updateS1Res.Content.ReadFromJsonAsync<StudentDto>(JsonOptions);
        Assert.Equal("Le Minh Tuan", updatedS1!.FullName);

        using var s2Req = Authed(HttpMethod.Post, "/api/students", managerToken,
            new CreateStudentRequest("RM002", "Tran Ha", null, null, DbSeeder.StudentPassword));
        var s2 = await (await client.SendAsync(s2Req)).Content.ReadFromJsonAsync<StudentDto>(JsonOptions);

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

        // Prime vacant room cache for this building
        using var vacantBeforeReq = Authed(HttpMethod.Get, $"/api/rooms?onlyWithVacancy=true&buildingId={building.Id}", managerToken);
        var vacantBefore = await (await client.SendAsync(vacantBeforeReq)).Content.ReadFromJsonAsync<List<RoomDto>>(JsonOptions);
        Assert.Equal(2, vacantBefore!.Count);

        // Assign s1 to r1 (fills r1)
        using var assign1Req = Authed(HttpMethod.Post, "/api/contracts", managerToken,
            new CreateContractRequest(s1.Id, r1!.Id, today, today.AddMonths(3)));
        var assign1Res = await client.SendAsync(assign1Req);
        Assert.Equal(HttpStatusCode.Created, assign1Res.StatusCode);
        var contract1 = await assign1Res.Content.ReadFromJsonAsync<ContractDto>(JsonOptions);
        // Confirm contract through both workflow stages before transferring.
        var s1Token = await LoginAsync(client, "RM001", DbSeeder.StudentPassword);

        using var staffConfirmReq = Authed(
            HttpMethod.Post,
            $"/api/contracts/{contract1!.Id}/staff-confirm",
            managerToken);

        var staffConfirmRes = await client.SendAsync(staffConfirmReq);
        Assert.Equal(HttpStatusCode.OK, staffConfirmRes.StatusCode);

        using var studentConfirmReq = Authed(
            HttpMethod.Post,
            $"/api/contracts/{contract1.Id}/student-confirm",
            s1Token);

        var studentConfirmRes = await client.SendAsync(studentConfirmReq);
        Assert.Equal(HttpStatusCode.OK, studentConfirmRes.StatusCode);

        // Assigning s2 into full room r1 returns 409 Conflict
        using var assignFullReq = Authed(HttpMethod.Post, "/api/contracts", managerToken,
            new CreateContractRequest(s2!.Id, r1.Id, today, today.AddMonths(3)));
        var assignFullRes = await client.SendAsync(assignFullReq);
        Assert.Equal(HttpStatusCode.Conflict, assignFullRes.StatusCode);

        // Vacant room cache was invalidated: only r2 is now vacant
        using var vacantAfterAssignReq = Authed(HttpMethod.Get, $"/api/rooms?onlyWithVacancy=true&buildingId={building.Id}", managerToken);
        var vacantAfterAssign = await (await client.SendAsync(vacantAfterAssignReq)).Content.ReadFromJsonAsync<List<RoomDto>>(JsonOptions);
        var onlyVacant = Assert.Single(vacantAfterAssign!);
        Assert.Equal(r2!.Id, onlyVacant.Id);

        // Transfer s1 from r1 to r2
        using var transferReq = Authed(HttpMethod.Post, "/api/rooms/transfer", managerToken,
            new TransferRoomRequest(contract1!.Id, r2.Id));
        var transferRes = await client.SendAsync(transferReq);
        Assert.Equal(HttpStatusCode.OK, transferRes.StatusCode);
        var transferred = await transferRes.Content.ReadFromJsonAsync<ContractDto>(JsonOptions);
        Assert.Equal(r2.Id, transferred!.RoomId);

        // Now r1 is vacant and r2 is full -> assigning s2 into r2 returns 409, into r1 succeeds
        using var assignR2Full = Authed(HttpMethod.Post, "/api/contracts", managerToken,
            new CreateContractRequest(s2.Id, r2.Id, today, today.AddMonths(3)));
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(assignR2Full)).StatusCode);

        using var vacantAfterTransferReq = Authed(HttpMethod.Get, $"/api/rooms?onlyWithVacancy=true&buildingId={building.Id}", managerToken);
        var vacantAfterTransfer = await (await client.SendAsync(vacantAfterTransferReq)).Content.ReadFromJsonAsync<List<RoomDto>>(JsonOptions);
        Assert.Equal(r1.Id, Assert.Single(vacantAfterTransfer!).Id);
    }

    [Fact]
    public async Task GateQr_ValidGranted_ExpiredAndTerminatedDenied_RenewExtendsExpiry()
    {
        using var factory = new DormHubApiFactory();
        using var client = factory.CreateClient();

        var adminToken = await LoginAsync(client, "admin", DbSeeder.AdminPassword);
        var managerToken = await LoginAsync(client, "manager", DbSeeder.ManagerPassword);

        // Create room + student + contract
        using var bReq = Authed(HttpMethod.Get, "/api/buildings", adminToken);
        var buildings = await (await client.SendAsync(bReq)).Content.ReadFromJsonAsync<List<BuildingDto>>(JsonOptions);
        using var roomReq = Authed(HttpMethod.Post, "/api/rooms", adminToken, new CreateRoomRequest(buildings![0].Id, "QR-101", 2, 300_000m));
        var room = await (await client.SendAsync(roomReq)).Content.ReadFromJsonAsync<RoomDto>(JsonOptions);

        using var studentReq = Authed(HttpMethod.Post, "/api/students", managerToken,
            new CreateStudentRequest("QR001", "Student QR", null, null, DbSeeder.StudentPassword));
        var student = await (await client.SendAsync(studentReq)).Content.ReadFromJsonAsync<StudentDto>(JsonOptions);

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        using var contractReq = Authed(HttpMethod.Post, "/api/contracts", managerToken,
            new CreateContractRequest(student!.Id, room!.Id, today, today.AddMonths(2)));
        var contract = await (await client.SendAsync(contractReq)).Content.ReadFromJsonAsync<ContractDto>(JsonOptions);

        // Student fetches their own QR metadata and PNG image
        var studentToken = await LoginAsync(
    client, "QR001", DbSeeder.StudentPassword);

// Confirm contract through both workflow stages before using QR.
        using var staffConfirmReq = Authed(
            HttpMethod.Post,
            $"/api/contracts/{contract!.Id}/staff-confirm",
            managerToken);

        var staffConfirmRes = await client.SendAsync(staffConfirmReq);
        Assert.Equal(HttpStatusCode.OK, staffConfirmRes.StatusCode);

        using var studentConfirmReq = Authed(
            HttpMethod.Post,
            $"/api/contracts/{contract.Id}/student-confirm",
            studentToken);

        var studentConfirmRes = await client.SendAsync(studentConfirmReq);
        Assert.Equal(HttpStatusCode.OK, studentConfirmRes.StatusCode);

        // Student fetches their own QR metadata and PNG image.
        using var myQrReq = Authed(
            HttpMethod.Get,
            "/api/me/qr",
            studentToken);
        var myQrRes = await client.SendAsync(myQrReq);
        Assert.Equal(HttpStatusCode.OK, myQrRes.StatusCode);
        var myQr = await myQrRes.Content.ReadFromJsonAsync<GateAccessCodeDto>(JsonOptions);
        Assert.NotNull(myQr);
        Assert.False(myQr!.IsRevoked);

        using var pngReq = Authed(HttpMethod.Get, $"/api/contracts/{contract!.Id}/qr", studentToken);
        var pngRes = await client.SendAsync(pngReq);
        Assert.Equal(HttpStatusCode.OK, pngRes.StatusCode);
        Assert.Equal("image/png", pngRes.Content.Headers.ContentType?.MediaType);

        // Student cannot scan at gate (403 Forbidden)
        using var studentScanReq = Authed(HttpMethod.Post, "/api/gate/scan", studentToken, new GateScanRequest(myQr.Token));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(studentScanReq)).StatusCode);

        // Guard/Manager scans valid QR -> Granted = true
        using var validScanReq = Authed(HttpMethod.Post, "/api/gate/scan", managerToken, new GateScanRequest(myQr.Token));
        var validScan = await (await client.SendAsync(validScanReq)).Content.ReadFromJsonAsync<GateScanResult>(JsonOptions);
        Assert.True(validScan!.Granted);
        Assert.Equal("QR001", validScan.StudentCode);

        // Scanning an expired QR token -> Granted = false with expired reason
        var qrTokenService = factory.Services.GetRequiredService<IQrTokenService>();
        var expiredToken = qrTokenService.Issue(contract.Id, DateTime.UtcNow.AddHours(-2));
        using var expiredScanReq = Authed(HttpMethod.Post, "/api/gate/scan", managerToken, new GateScanRequest(expiredToken));
        var expiredScanRes = await client.SendAsync(expiredScanReq);
        Assert.Equal(HttpStatusCode.OK, expiredScanRes.StatusCode);
        var expiredScan = await expiredScanRes.Content.ReadFromJsonAsync<GateScanResult>(JsonOptions);
        Assert.False(expiredScan!.Granted);
        Assert.Contains("expired", expiredScan.Reason, StringComparison.OrdinalIgnoreCase);

        // Renewing contract updates the student's QR expiry
        using var renewReq = Authed(HttpMethod.Post, $"/api/contracts/{contract.Id}/renew", managerToken,
            new RenewContractRequest(contract.EndDate.AddMonths(3)));
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(renewReq)).StatusCode);

        using var renewedQrReq = Authed(HttpMethod.Get, "/api/me/qr", studentToken);
        var renewedQr = await (await client.SendAsync(renewedQrReq)).Content.ReadFromJsonAsync<GateAccessCodeDto>(JsonOptions);
        Assert.True(renewedQr!.ExpiresAtUtc > myQr.ExpiresAtUtc);

        // Terminating contract immediately revokes QR -> scanning is denied
        using var termReq = Authed(HttpMethod.Post, $"/api/contracts/{contract.Id}/terminate", managerToken);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(termReq)).StatusCode);

        using var revokedScanReq = Authed(HttpMethod.Post, "/api/gate/scan", managerToken, new GateScanRequest(renewedQr.Token));
        var revokedScan = await (await client.SendAsync(revokedScanReq)).Content.ReadFromJsonAsync<GateScanResult>(JsonOptions);
        Assert.False(revokedScan!.Granted);
    }
}
