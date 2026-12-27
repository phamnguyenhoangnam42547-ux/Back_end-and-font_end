using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DormHub.Application.Dtos;
using DormHub.Domain;
using DormHub.Domain.Common;
using DormHub.Domain.Entities;
using DormHub.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DormHub.Tests;

public class ContractTemplateAndFileTests
{
    private static readonly byte[] ValidPdf = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<<>>\nendobj\ntrailer\n<<>>\n%%EOF");
    private static readonly byte[] ValidPng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D };

    [Fact]
    public async Task Template_DefaultsThenVersionsIncrement_AndDocumentUsesLatest()
    {
        var f = new TestFixture();
        var admin = new AppUser("admin", "hash", UserRole.Admin);
        f.Db.Users.Add(admin);
        var room = await f.AddRoomAsync();
        var student = await f.AddStudentAsync("SV001");
        var contract = await f.AssignAsync(student.Id, room.Id);

        var initial = await f.Contracts.GetTemplateAsync();
        Assert.Equal(0, initial.Version);
        Assert.Equal(ContractTemplate.DefaultTitle, initial.Title);

        var v1 = await f.Contracts.UpdateTemplateAsync(new UpdateContractTemplateRequest(
            "HỢP ĐỒNG KTX 2027",
            "Ban quản lý DormHub DThU",
            "Thanh toán trước ngày 05 hằng tháng.",
            "Gia hạn trước ngày hết hạn.\nKhông nợ hóa đơn.",
            "Dùng mã QR cá nhân.",
            "Không nuôi thú cưng."), admin.Id);

        Assert.Equal(1, v1.Version);
        Assert.Equal("admin", v1.UpdatedBy);

        var v2 = await f.Contracts.UpdateTemplateAsync(new UpdateContractTemplateRequest(
            "HỢP ĐỒNG KTX 2027 BẢN MỚI",
            "Ban quản lý DormHub DThU",
            "Thanh toán trước ngày 10 hằng tháng.",
            "Gia hạn trước ngày hết hạn.",
            "Dùng mã QR cá nhân.",
            null), admin.Id);

        Assert.Equal(2, v2.Version);
        Assert.Equal(2, (await f.Contracts.ListTemplateVersionsAsync()).Count);
        Assert.Equal(2, (await f.Contracts.ListTemplateVersionsAsync())[0].Version);

        var docOld = await f.Contracts.GetDocumentAsync(contract.Id, student.Id);
        Assert.NotNull(docOld.Template);
        Assert.Equal(0, docOld.Template!.Version);
        Assert.Equal(ContractTemplate.DefaultTitle, docOld.Template.Title);

        var student2 = await f.AddStudentAsync("SV002");
        var contractNew = await f.AssignAsync(student2.Id, room.Id);
        var docNew = await f.Contracts.GetDocumentAsync(contractNew.Id, student2.Id);
        Assert.NotNull(docNew.Template);
        Assert.Equal(2, docNew.Template!.Version);
        Assert.Equal("HỢP ĐỒNG KTX 2027 BẢN MỚI", docNew.Template.Title);
    }

    [Fact]
    public async Task Template_RejectsBlankRequiredFields()
    {
        var f = new TestFixture();
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Contracts.UpdateTemplateAsync(new UpdateContractTemplateRequest(
                "   ", "Bên A", "Thanh toán", "Gia hạn", "QR", null), Guid.NewGuid()));
    }

    [Fact]
    public async Task File_UploadReplaceDownloadDelete_EnforcesValidationOwnershipAndHistory()
    {
        var f = new TestFixture();
        var admin = new AppUser("admin", "hash", UserRole.Admin);
        f.Db.Users.Add(admin);
        var room = await f.AddRoomAsync(2);
        var owner = await f.AddStudentAsync("SV001");
        var other = await f.AddStudentAsync("SV002");
        var contract = await f.AssignAsync(owner.Id, room.Id);

        // Bad magic bytes / unsupported type / empty / too large
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Contracts.UploadFileAsync(contract.Id, "fake.pdf", "application/pdf", Encoding.ASCII.GetBytes("not-a-pdf"), admin.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Contracts.UploadFileAsync(contract.Id, "script.exe", "application/octet-stream", ValidPdf, admin.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Contracts.UploadFileAsync(contract.Id, "empty.pdf", "application/pdf", Array.Empty<byte>(), admin.Id));
        var oversized = new byte[ContractFile.MaxSizeBytes + 1];
        ValidPdf.CopyTo(oversized, 0);
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            f.Contracts.UploadFileAsync(contract.Id, "big.pdf", "application/pdf", oversized, admin.Id));

        // Upload v1 PDF with path traversal name -> sanitized
        var v1 = await f.Contracts.UploadFileAsync(contract.Id, "../../signed.pdf", "application/pdf", ValidPdf, admin.Id);
        Assert.Equal(1, v1.Version);
        Assert.Equal("signed.pdf", v1.FileName);
        Assert.Equal("admin", v1.UploadedBy);

        // Document includes metadata
        var doc = await f.Contracts.GetDocumentAsync(contract.Id, owner.Id);
        Assert.NotNull(doc.UploadedFile);
        Assert.Equal("signed.pdf", doc.UploadedFile!.FileName);

        // Replace with v2 PNG
        var v2 = await f.Contracts.UploadFileAsync(contract.Id, "scan.png", "image/png", ValidPng, admin.Id);
        Assert.Equal(2, v2.Version);
        Assert.Equal("image/png", v2.ContentType);

        // Owner downloads v2, other student is forbidden
        var (bytes, contentType, fileName) = await f.Contracts.GetFileAsync(contract.Id, owner.Id);
        Assert.Equal(ValidPng, bytes);
        Assert.Equal("image/png", contentType);
        Assert.Equal("scan.png", fileName);
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Contracts.GetFileAsync(contract.Id, other.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Contracts.GetFileMetadataAsync(contract.Id, other.Id));

        // Delete removes file and records history
        await f.Contracts.DeleteFileAsync(contract.Id, admin.Id);
        await Assert.ThrowsAsync<NotFoundException>(() => f.Contracts.GetFileAsync(contract.Id, null));

        var history = await f.Contracts.GetHistoryAsync(contract.Id);
        Assert.Equal(2, history.Count(h => h.Action == ContractAction.FileUploaded));
        Assert.Single(history, h => h.Action == ContractAction.FileDeleted);
    }

    private sealed class ApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbName = $"ContractTemplateFileTests-{Guid.NewGuid()}";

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

    private static async Task<HttpClient> LoginAsync(ApiFactory factory, string username, string password)
    {
        var client = factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, password));
        res.EnsureSuccessStatusCode();
        var body = await res.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body!.AccessToken);
        return client;
    }

    [Fact]
    public async Task HttpPipeline_EnforcesRolesForTemplateAndFileEndpoints()
    {
        using var factory = new ApiFactory();
        using var admin = await LoginAsync(factory, "admin", DbSeeder.AdminPassword);
        using var manager = await LoginAsync(factory, "manager", DbSeeder.ManagerPassword);
        using var sv1 = await LoginAsync(factory, "SV001", DbSeeder.StudentPassword);
        using var sv2 = await LoginAsync(factory, "SV002", DbSeeder.StudentPassword);

        // Template RBAC
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/contract-template")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sv1.GetAsync("/api/contract-template")).StatusCode);

        var tplReq = new UpdateContractTemplateRequest(
            "HỢP ĐỒNG MỚI", "Bên A", "Thanh toán mới", "Gia hạn mới", "QR mới", "Ghi chú thêm");
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsJsonAsync("/api/contract-template", tplReq)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/contract-template/versions")).StatusCode);

        var putRes = await admin.PutAsJsonAsync("/api/contract-template", tplReq);
        Assert.Equal(HttpStatusCode.OK, putRes.StatusCode);
        var savedTpl = await putRes.Content.ReadFromJsonAsync<ContractTemplateDto>(JsonOptions);
        Assert.Equal(1, savedTpl!.Version);

        // Pick SV001's seeded contract
        var sv1Contracts = await sv1.GetFromJsonAsync<List<ContractDto>>("/api/me/contracts", JsonOptions);
        var contractId = sv1Contracts![0].Id;

        MultipartFormDataContent BuildPdfForm()
        {
            var form = new MultipartFormDataContent();
            var content = new ByteArrayContent(ValidPdf);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(content, "file", "hop-dong-sv001.pdf");
            return form;
        }

        // Manager cannot upload or delete
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync($"/api/contracts/{contractId}/file", BuildPdfForm())).StatusCode);

        // Admin uploads PDF
        var uploadRes = await admin.PostAsync($"/api/contracts/{contractId}/file", BuildPdfForm());
        Assert.Equal(HttpStatusCode.OK, uploadRes.StatusCode);

        // Owner downloads, other student gets 403
        var dlOwner = await sv1.GetAsync($"/api/contracts/{contractId}/file");
        Assert.Equal(HttpStatusCode.OK, dlOwner.StatusCode);
        Assert.Equal("application/pdf", dlOwner.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.Forbidden, (await sv2.GetAsync($"/api/contracts/{contractId}/file")).StatusCode);

        // Manager cannot delete; Admin deletes -> 204, then 404
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.DeleteAsync($"/api/contracts/{contractId}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/contracts/{contractId}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sv1.GetAsync($"/api/contracts/{contractId}/file")).StatusCode);
    }
}
