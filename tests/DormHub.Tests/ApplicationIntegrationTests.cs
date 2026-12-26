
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
/// Dormitory applications through the full HTTP pipeline.
/// Seed data: SV001 has a contract, SV003 has none.
/// </summary>
public class ApplicationIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };

    private sealed class ApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbName =
            $"ApplicationTests-{Guid.NewGuid()}";

        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.ConfigureServices(services =>
            {
                foreach (var descriptor in services
                             .Where(d =>
                                 d.ServiceType == typeof(DbContextOptions<AppDbContext>)
                                 || d.ServiceType == typeof(DbContextOptions))
                             .ToList())
                {
                    services.Remove(descriptor);
                }

                services.AddDbContext<AppDbContext>(
                    o => o.UseInMemoryDatabase(_dbName));
            });
    }

    private static async Task<HttpClient> LoginAsync(
        ApiFactory factory,
        string username,
        string password)
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(username, password));

        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<LoginResponse>(
            JsonOptions);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body!.AccessToken);

        return client;
    }

    private static SubmitApplicationRequest ValidRequest()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

        return new SubmitApplicationRequest(
            today.AddDays(1),
            StayTerm.OneYear,
            "4 people",
            null);
    }

    [Fact]
    public async Task SubmitThenReject_FollowsRolesAndRules()
    {
        using var factory = new ApiFactory();

        using var student = await LoginAsync(
            factory, "SV003", DbSeeder.StudentPassword);

        using var otherStudent = await LoginAsync(
            factory, "SV001", DbSeeder.StudentPassword);

        using var manager = await LoginAsync(
            factory, "manager", DbSeeder.ManagerPassword);

        // SV001 có hợp đồng mẫu đã hiệu lực (seeder tạo sẵn sau hai bước xác nhận).
        var otherContracts =
            await otherStudent.GetFromJsonAsync<List<ContractDto>>(
                "/api/me/contracts",
                JsonOptions);

        Assert.Equal(
            ContractStatus.Active,
            Assert.Single(otherContracts!).Status);

        // SV003 can submit an application.
        var submitted = await student.PostAsJsonAsync(
            "/api/applications",
            ValidRequest());

        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);

        var app = (await submitted.Content.ReadFromJsonAsync<ApplicationDto>(
            JsonOptions))!;

        Assert.Equal(ApplicationStatus.Pending, app.Status);

        // A second pending application and an application
        // next to an active contract both violate the rules.
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await student.PostAsJsonAsync(
                "/api/applications",
                ValidRequest())).StatusCode);

        Assert.Equal(
            HttpStatusCode.Conflict,
            (await otherStudent.PostAsJsonAsync(
                "/api/applications",
                ValidRequest())).StatusCode);

        // Students cannot view another student's application
        // or access the staff application list.
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await otherStudent.GetAsync(
                $"/api/applications/{app.Id}")).StatusCode);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await student.GetAsync(
                "/api/applications")).StatusCode);

        var pending =
            await manager.GetFromJsonAsync<List<ApplicationDto>>(
                "/api/applications?status=Pending",
                JsonOptions);

        Assert.Equal(app.Id, Assert.Single(pending!).Id);

        var url = $"/api/applications/{app.Id}/reject";

        // Student cannot reject an application.
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await student.PostAsJsonAsync(
                url,
                new RejectApplicationRequest("Missing documents"))).StatusCode);

        // Rejection reason is too short.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await manager.PostAsJsonAsync(
                url,
                new RejectApplicationRequest("no"))).StatusCode);

        // Manager can reject the application.
        Assert.Equal(
            HttpStatusCode.OK,
            (await manager.PostAsJsonAsync(
                url,
                new RejectApplicationRequest("Missing documents"))).StatusCode);

        var mine =
            await student.GetFromJsonAsync<List<ApplicationDto>>(
                "/api/applications/me",
                JsonOptions);

        Assert.Equal(
            "Missing documents",
            Assert.Single(mine!).RejectReason);

        // A rejected application cannot be cancelled.
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await student.PostAsync(
                $"/api/applications/{app.Id}/cancel",
                null)).StatusCode);
    }

    [Fact]
    public async Task Approve_ByManager_CreatesContractVisibleToStudent()
    {
        using var factory = new ApiFactory();

        using var student = await LoginAsync(
            factory, "SV003", DbSeeder.StudentPassword);

        using var manager = await LoginAsync(
            factory, "manager", DbSeeder.ManagerPassword);

        var submitted = await student.PostAsJsonAsync(
            "/api/applications",
            ValidRequest());

        var app = (await submitted.Content.ReadFromJsonAsync<ApplicationDto>(
            JsonOptions))!;

        var rooms =
            await manager.GetFromJsonAsync<List<RoomDto>>(
                "/api/rooms?onlyWithVacancy=true",
                JsonOptions);

        var url = $"/api/applications/{app.Id}/approve";

        var request = new ApproveApplicationRequest(rooms![0].Id);

        // Student cannot approve an application.
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await student.PostAsJsonAsync(url, request)).StatusCode);

        // Room ID is required.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await manager.PostAsJsonAsync(
                url,
                new ApproveApplicationRequest(null))).StatusCode);

        // Manager approves the application.
        var approved = await manager.PostAsJsonAsync(url, request);

        Assert.Equal(HttpStatusCode.Created, approved.StatusCode);

        Assert.Equal(
            HttpStatusCode.OK,
            (await manager.GetAsync(approved.Headers.Location)).StatusCode);

        var contracts =
            await student.GetFromJsonAsync<List<ContractDto>>(
                "/api/me/contracts",
                JsonOptions);

        var contract = Assert.Single(contracts!);

        Assert.Equal(rooms[0].Id, contract.RoomId);

        // The contract is created but not Active yet.
        Assert.Equal(
            ContractStatus.PendingStaffConfirmation,
            contract.Status);

        // The application cannot be approved twice.
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await manager.PostAsJsonAsync(url, request)).StatusCode);

        // Printable contract: the owner can open it.
        var documentUrl =
            $"/api/contracts/{contract.Id}/document";

        var document =
            await student.GetFromJsonAsync<ContractDocumentDto>(
                documentUrl,
                JsonOptions);

        Assert.Equal(
            (12, rooms[0].MonthlyPrice),
            (document!.DurationMonths, document.MonthlyPrice));

        Assert.Matches(
            @"^HD-\d{4}-0003$",
            document.ContractNumber);

        // Another student cannot open the document.
        using var otherStudent = await LoginAsync(
            factory, "SV001", DbSeeder.StudentPassword);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await otherStudent.GetAsync(documentUrl)).StatusCode);

        // Stage 1: Manager confirms the contract.
        var staffConfirm = await manager.PostAsync(
            $"/api/contracts/{contract.Id}/staff-confirm",
            null);

        Assert.Equal(HttpStatusCode.OK, staffConfirm.StatusCode);

        // Stage 2: Student confirms their own contract.
        var studentConfirm = await student.PostAsync(
            $"/api/contracts/{contract.Id}/student-confirm",
            null);

        Assert.Equal(HttpStatusCode.OK, studentConfirm.StatusCode);

        // Checkout: a too short reason is invalid input.
        var terminateUrl =
            $"/api/contracts/{contract.Id}/terminate";

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await manager.PostAsJsonAsync(
                terminateUrl,
                new TerminateContractRequest("no"))).StatusCode);

        // A confirmed contract can be terminated.
        var terminated = await manager.PostAsJsonAsync(
            terminateUrl,
            new TerminateContractRequest("Moved out"));

        Assert.Equal(HttpStatusCode.OK, terminated.StatusCode);

        var ended =
            await terminated.Content.ReadFromJsonAsync<ContractDto>(
                JsonOptions);

        Assert.Equal(
            (ContractStatus.Terminated, "Moved out"),
            (ended!.Status, ended.TerminationReason));

        // A contract can only be terminated once.
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await manager.PostAsync(
                terminateUrl,
                null)).StatusCode);

        // History: staff only.
        var historyUrl =
            $"/api/contracts/{contract.Id}/history";

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await student.GetAsync(historyUrl)).StatusCode);

        var history =
            await manager.GetFromJsonAsync<List<ContractHistoryDto>>(
                historyUrl,
                JsonOptions);

        // Created + StaffConfirmed + StudentConfirmed + Terminated.
        Assert.Equal(4, history!.Count);

        // Creation and staff confirmation/termination were performed by manager.
        Assert.Equal(
            3,
            history.Count(h => h.PerformedBy == "manager"));

        // Student confirmation was performed by SV003.
        Assert.Equal(
            1,
            history.Count(h => h.PerformedBy == "SV003"));
    }

    [Fact]
    public async Task Cancel_OwnPendingApplication_ReturnsNoContent()
    {
        using var factory = new ApiFactory();

        using var student = await LoginAsync(
            factory, "SV003", DbSeeder.StudentPassword);

        var submitted = await student.PostAsJsonAsync(
            "/api/applications",
            ValidRequest());

        var app = (await submitted.Content.ReadFromJsonAsync<ApplicationDto>(
            JsonOptions))!;

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await student.PostAsync(
                $"/api/applications/{app.Id}/cancel",
                null)).StatusCode);

        var after =
            await student.GetFromJsonAsync<ApplicationDto>(
                $"/api/applications/{app.Id}",
                JsonOptions);

        Assert.Equal(ApplicationStatus.Cancelled, after!.Status);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"startDate\":\"2099-01-04\",\"term\":3}")]
    public async Task Submit_MissingOrUnknownTerm_IsBadRequest(string json)
    {
        using var factory = new ApiFactory();

        using var student = await LoginAsync(
            factory, "SV003", DbSeeder.StudentPassword);

        var response = await student.PostAsync(
            "/api/applications",
            new StringContent(
                json,
                System.Text.Encoding.UTF8,
                "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Anonymous_IsUnauthorized()
    {
        using var factory = new ApiFactory();

        using var client = factory.CreateClient();

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync(
                "/api/applications",
                ValidRequest())).StatusCode);
    }
}
