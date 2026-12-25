using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using HRShiftManagement.API.Controllers;
using HRShiftManagement.API.Extensions;
using HRShiftManagement.Application.DTOs.Messaging;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.DependencyInjection;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HRShiftManagement.API.Tests.Messaging;

public sealed class MessagingApiTests
{
    private static readonly byte[] ValidPngBytes =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01
    ];

    private static readonly byte[] ValidPdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n%sample pdf\n");

    [Fact]
    public async Task EmployeeAndManagerCanSendTextImageAndDocumentAttachmentsAndBackwardCompatibleJson()
    {
        using var app = new MessagingTestApplication();
        using var empClient = app.CreateClient(app.EmployeeA);
        using var mgrClient = app.CreateClient(app.Manager);
        using var adminClient = app.CreateClient(app.Admin);

        // 1. Backward-compatible JSON text-only
        using var jsonResp = await empClient.PostAsJsonAsync("/api/messages/my-conversation/messages", new
        {
            content = "Xin chào Quản lý!"
        });
        Assert.Equal(HttpStatusCode.Created, jsonResp.StatusCode);
        var jsonMsg = await jsonResp.Content.ReadFromJsonAsync<MessageItemResponse>();
        Assert.NotNull(jsonMsg);
        Assert.Equal("Xin chào Quản lý!", jsonMsg.Content);
        Assert.Null(jsonMsg.Attachment);

        // 2. Employee sends image-only via multipart/form-data
        using var imgForm = new MultipartFormDataContent();
        var pngContent = new ByteArrayContent(ValidPngBytes);
        pngContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        imgForm.Add(pngContent, "file", "minh-chung.png");

        using var imgResp = await empClient.PostAsync("/api/messages/my-conversation/messages", imgForm);
        Assert.Equal(HttpStatusCode.Created, imgResp.StatusCode);
        var imgMsg = await imgResp.Content.ReadFromJsonAsync<MessageItemResponse>();
        Assert.NotNull(imgMsg);
        Assert.Equal(string.Empty, imgMsg.Content);
        Assert.NotNull(imgMsg.Attachment);
        Assert.True(imgMsg.Attachment.IsImage);
        Assert.Equal("minh-chung.png", imgMsg.Attachment.OriginalFileName);

        // 3. Manager replies with text + PDF document via multipart/form-data
        using var replyForm = new MultipartFormDataContent();
        replyForm.Add(new StringContent("Quản lý gửi lại biên bản nhé"), "content");
        var pdfContent = new ByteArrayContent(ValidPdfBytes);
        pdfContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        replyForm.Add(pdfContent, "file", "bien-ban.pdf");

        using var replyResp = await mgrClient.PostAsync(
            $"/api/admin/conversations/{imgMsg.ConversationId}/messages", replyForm);
        Assert.Equal(HttpStatusCode.Created, replyResp.StatusCode);
        var replyMsg = await replyResp.Content.ReadFromJsonAsync<MessageItemResponse>();
        Assert.NotNull(replyMsg);
        Assert.Equal("Quản lý gửi lại biên bản nhé", replyMsg.Content);
        Assert.NotNull(replyMsg.Attachment);
        Assert.False(replyMsg.Attachment.IsImage);
        Assert.Equal("bien-ban.pdf", replyMsg.Attachment.OriginalFileName);

        // 4. Owner Employee, Manager & Admin can fetch image inline & download PDF with nosniff
        using var inlineImg = await empClient.GetAsync($"/api/messages/{imgMsg.Id}/attachment");
        Assert.Equal(HttpStatusCode.OK, inlineImg.StatusCode);
        Assert.Equal("image/png", inlineImg.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", inlineImg.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("inline", inlineImg.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(ValidPngBytes, await inlineImg.Content.ReadAsByteArrayAsync());

        using var downloadImg = await adminClient.GetAsync($"/api/messages/{imgMsg.Id}/attachment?download=true");
        Assert.Equal(HttpStatusCode.OK, downloadImg.StatusCode);
        Assert.Equal("attachment", downloadImg.Content.Headers.ContentDisposition?.DispositionType);

        using var downloadPdf = await empClient.GetAsync($"/api/messages/{replyMsg.Id}/attachment");
        Assert.Equal(HttpStatusCode.OK, downloadPdf.StatusCode);
        Assert.Equal("application/pdf", downloadPdf.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", downloadPdf.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(ValidPdfBytes, await downloadPdf.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task RejectsUnsupportedTypeOversizedFileAndCrossEmployeeAttachmentAccess()
    {
        using var app = new MessagingTestApplication();
        using var empAClient = app.CreateClient(app.EmployeeA);
        using var empBClient = app.CreateClient(app.EmployeeB);
        using var anonClient = app.CreateClient(null);

        // 1. Reject unsupported extension (.exe) -> 400
        using (var badForm = new MultipartFormDataContent())
        {
            var badFile = new ByteArrayContent(Encoding.ASCII.GetBytes("MZ-binary"));
            badFile.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            badForm.Add(badFile, "file", "payload.exe");
            using var badResp = await empAClient.PostAsync("/api/messages/my-conversation/messages", badForm);
            Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);
        }

        // 2. Reject oversized file (> 10 MB) -> 400
        using (var bigForm = new MultipartFormDataContent())
        {
            var oversizedBytes = new byte[Message.MaxAttachmentSizeBytes + 1024];
            var bigFile = new ByteArrayContent(oversizedBytes);
            bigFile.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
            bigForm.Add(bigFile, "file", "too-large.txt");
            using var bigResp = await empAClient.PostAsync("/api/messages/my-conversation/messages", bigForm);
            Assert.Equal(HttpStatusCode.BadRequest, bigResp.StatusCode);
        }

        // 3. Employee A uploads valid image
        MessageItemResponse created;
        using (var okForm = new MultipartFormDataContent())
        {
            var pngContent = new ByteArrayContent(ValidPngBytes);
            pngContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            okForm.Add(pngContent, "file", "secret-a.png");
            using var okResp = await empAClient.PostAsync("/api/messages/my-conversation/messages", okForm);
            Assert.Equal(HttpStatusCode.Created, okResp.StatusCode);
            created = (await okResp.Content.ReadFromJsonAsync<MessageItemResponse>())!;
        }

        // 4. Anonymous -> 401 Unauthorized
        using var anonResp = await anonClient.GetAsync($"/api/messages/{created.Id}/attachment");
        Assert.Equal(HttpStatusCode.Unauthorized, anonResp.StatusCode);

        // 5. Employee B cannot access Employee A's attachment -> 403 Forbidden
        using var crossResp = await empBClient.GetAsync($"/api/messages/{created.Id}/attachment");
        Assert.Equal(HttpStatusCode.Forbidden, crossResp.StatusCode);
    }

    private sealed class MessagingTestApplication : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly TestServer _server;
        private readonly string _storageDir;

        public User EmployeeA { get; } = NewUser("Employee A", UserRole.Employee);
        public User EmployeeB { get; } = NewUser("Employee B", UserRole.Employee);
        public User Manager { get; } = NewUser("Manager", UserRole.Manager);
        public User Admin { get; } = NewUser("Admin", UserRole.Admin);

        public MessagingTestApplication()
        {
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
            _storageDir = Path.Combine(
                Path.GetTempPath(),
                "HRShiftManagementApiTests",
                "Msg_" + Guid.NewGuid().ToString("N"));

            _server = new TestServer(new WebHostBuilder()
                .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["JwtSettings:SecretKey"] = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                    ["JwtSettings:Issuer"] = "MessagingApiTests",
                    ["JwtSettings:Audience"] = "MessagingApiTests",
                    ["MessageAttachments:Path"] = _storageDir
                }))
                .ConfigureServices((host, services) =>
                {
                    services.AddInfrastructureServices(host.Configuration);
                    services.AddScoped(_ =>
                    {
                        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection);
                        return new ApplicationDbContext(options.Options);
                    });
                    services.AddJwtAuthentication(host.Configuration);
                    services.AddControllers().AddApplicationPart(typeof(MessagesController).Assembly);
                })
                .Configure(app =>
                {
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapControllers());
                }));

            using var scope = _server.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Database.EnsureCreated();
            db.Users.AddRange(EmployeeA, EmployeeB, Manager, Admin);
            db.SaveChanges();
        }

        public HttpClient CreateClient(User? user)
        {
            var client = _server.CreateClient();
            if (user is not null)
            {
                var generator = _server.Services.GetRequiredService<IJwtTokenGenerator>();
                client.DefaultRequestHeaders.Authorization =
                    new AuthenticationHeaderValue("Bearer", generator.GenerateAccessToken(user));
            }

            return client;
        }

        private static User NewUser(string name, UserRole role) => new()
        {
            Id = Guid.NewGuid(),
            FullName = name,
            Email = $"{Guid.NewGuid():N}@example.test",
            PasswordHash = "TestOnly",
            Role = role,
            Status = UserStatus.Active
        };

        public void Dispose()
        {
            _server.Dispose();
            _connection.Dispose();
            try
            {
                if (Directory.Exists(_storageDir))
                {
                    Directory.Delete(_storageDir, recursive: true);
                }
            }
            catch
            {
                // Ignore temp cleanup errors.
            }
        }
    }
}

