using System.Text;
using HRShiftManagement.Application.DTOs.Messaging;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class MessagingServiceTests : IDisposable
{
    private static readonly byte[] ValidPngBytes =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01
    ];

    private static readonly byte[] ValidPdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n%test\n");

    private readonly string _storageDir = Path.Combine(
        Path.GetTempPath(),
        "HRShiftManagementTests",
        "MsgAttachments_" + Guid.NewGuid().ToString("N"));

    private MessageAttachmentStore CreateStore() =>
        new(new TestConfiguration(new Dictionary<string, string?>
        {
            ["MessageAttachments:Path"] = _storageDir
        }));

    [Fact]
    public async Task EmployeeCanSendImageOnlyAndTextPlusDocumentAndReadBack()
    {
        await using var fixture = new TestDatabaseFixture();
        await fixture.InitializeAsync();
        var employee = await SeedUserAsync(fixture, "Nguyen Van A", UserRole.Employee);
        var manager = await SeedUserAsync(fixture, "Tran Quan Ly", UserRole.Manager);
        var store = CreateStore();
        var service = new MessagingService(fixture.Context, TimeProvider.System, store);

        // 1. Image-only message (no text)
        await using (var pngStream = new MemoryStream(ValidPngBytes))
        {
            var imgMsg = await service.SendEmployeeMessageAsync(
                employee.Id,
                null,
                new MessageAttachmentUpload(pngStream, "anh-ca-lam.png", "image/png", ValidPngBytes.Length),
                default);

            Assert.Equal(string.Empty, imgMsg.Content);
            Assert.NotNull(imgMsg.Attachment);
            Assert.True(imgMsg.Attachment.IsImage);
            Assert.Equal("anh-ca-lam.png", imgMsg.Attachment.OriginalFileName);
            Assert.Equal("image/png", imgMsg.Attachment.ContentType);
            Assert.Equal(ValidPngBytes.Length, imgMsg.Attachment.FileSizeBytes);
            Assert.Equal($"/api/messages/{imgMsg.Id}/attachment", imgMsg.Attachment.DownloadUrl);
        }

        // 2. Text + PDF document
        await using (var pdfStream = new MemoryStream(ValidPdfBytes))
        {
            var docMsg = await service.SendEmployeeMessageAsync(
                employee.Id,
                "Em gửi đơn đính kèm ạ",
                new MessageAttachmentUpload(pdfStream, "don-xin-nghi.pdf", "application/pdf", ValidPdfBytes.Length),
                default);

            Assert.Equal("Em gửi đơn đính kèm ạ", docMsg.Content);
            Assert.NotNull(docMsg.Attachment);
            Assert.False(docMsg.Attachment.IsImage);
            Assert.Equal("don-xin-nghi.pdf", docMsg.Attachment.OriginalFileName);
            Assert.Equal("application/pdf", docMsg.Attachment.ContentType);
        }

        // 3. Query messages & manager conversation list
        var page = await service.GetMyMessagesAsync(employee.Id, 1, 20, null, null, default);
        Assert.Equal(2, page.TotalCount);
        Assert.All(page.Items, item => Assert.NotNull(item.Attachment));

        var convPage = await service.GetAdminConversationsAsync(manager.Id, null, 1, 20, default);
        var convItem = Assert.Single(convPage.Items);
        Assert.True(convItem.LastMessageHasAttachment);
        Assert.False(convItem.LastMessageIsImage);
        Assert.Equal("don-xin-nghi.pdf", convItem.LastMessageAttachmentName);
    }

    [Fact]
    public async Task RejectsEmptyMessageAndInvalidAttachmentsWithoutLeavingOrphanFiles()
    {
        await using var fixture = new TestDatabaseFixture();
        await fixture.InitializeAsync();
        var employee = await SeedUserAsync(fixture, "Nguyen Van A", UserRole.Employee);
        var store = CreateStore();
        var service = new MessagingService(fixture.Context, TimeProvider.System, store);

        // Empty text and no attachment
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SendEmployeeMessageAsync(employee.Id, "   ", null, default));

        // Unsupported extension (.exe)
        await using (var exeStream = new MemoryStream(Encoding.ASCII.GetBytes("MZ-fake")))
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.SendEmployeeMessageAsync(
                    employee.Id,
                    "File lỗi",
                    new MessageAttachmentUpload(exeStream, "virus.exe", "application/octet-stream", 7),
                    default));
        }

        // Fake PNG magic bytes
        await using (var fakePng = new MemoryStream(Encoding.ASCII.GetBytes("<html>not png</html>")))
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.SendEmployeeMessageAsync(
                    employee.Id,
                    null,
                    new MessageAttachmentUpload(fakePng, "fake.png", "image/png", 20),
                    default));
        }

        // Empty 0-byte file
        await using (var zeroStream = new MemoryStream())
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.SendEmployeeMessageAsync(
                    employee.Id,
                    null,
                    new MessageAttachmentUpload(zeroStream, "empty.txt", "text/plain", 0),
                    default));
        }

        // Oversized (> 10 MB)
        await using (var hugeStream = new MemoryStream([0x41]))
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                service.SendEmployeeMessageAsync(
                    employee.Id,
                    null,
                    new MessageAttachmentUpload(hugeStream, "big.txt", "text/plain", Message.MaxAttachmentSizeBytes + 1),
                    default));
        }

        Assert.True(!Directory.Exists(_storageDir) || Directory.GetFiles(_storageDir).Length == 0);
    }

    [Fact]
    public async Task CleansUpStoredFileWhenDatabaseSaveFails()
    {
        var failingInterceptor = new FailNextSaveInterceptor();
        await using var fixture = new TestDatabaseFixture(failingInterceptor);
        await fixture.InitializeAsync();
        var employee = await SeedUserAsync(fixture, "Employee A", UserRole.Employee);
        var store = CreateStore();
        var service = new MessagingService(fixture.Context, TimeProvider.System, store);

        failingInterceptor.ShouldFail = true;

        await using var pngStream = new MemoryStream(ValidPngBytes);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SendEmployeeMessageAsync(
                employee.Id,
                "Test rollback",
                new MessageAttachmentUpload(pngStream, "rollback.png", "image/png", ValidPngBytes.Length),
                default));

        Assert.True(!Directory.Exists(_storageDir) || Directory.GetFiles(_storageDir).Length == 0);
    }

    [Fact]
    public async Task GetAttachmentEnforcesConversationOwnershipAndActiveRole()
    {
        await using var fixture = new TestDatabaseFixture();
        await fixture.InitializeAsync();
        var empA = await SeedUserAsync(fixture, "Employee A", UserRole.Employee);
        var empB = await SeedUserAsync(fixture, "Employee B", UserRole.Employee);
        var manager = await SeedUserAsync(fixture, "Manager", UserRole.Manager);
        var admin = await SeedUserAsync(fixture, "Admin", UserRole.Admin);
        var store = CreateStore();
        var service = new MessagingService(fixture.Context, TimeProvider.System, store);

        MessageItemResponse created;
        await using (var pngStream = new MemoryStream(ValidPngBytes))
        {
            created = await service.SendEmployeeMessageAsync(
                empA.Id,
                null,
                new MessageAttachmentUpload(pngStream, "private.png", "image/png", ValidPngBytes.Length),
                default);
        }

        // Owner Employee A -> allowed
        var ownResult = await service.GetAttachmentAsync(empA.Id, UserRole.Employee, created.Id, default);
        await using (ownResult.Stream)
        {
            Assert.Equal("private.png", ownResult.OriginalFileName);
            Assert.True(ownResult.IsImage);
        }

        // Manager & Admin -> allowed
        var mgrResult = await service.GetAttachmentAsync(manager.Id, UserRole.Manager, created.Id, default);
        await using (mgrResult.Stream) { Assert.Equal("image/png", mgrResult.ContentType); }

        var adminResult = await service.GetAttachmentAsync(admin.Id, UserRole.Admin, created.Id, default);
        await using (adminResult.Stream) { Assert.Equal("image/png", adminResult.ContentType); }

        // Employee B -> Forbidden!
        await Assert.ThrowsAsync<MessagingForbiddenException>(() =>
            service.GetAttachmentAsync(empB.Id, UserRole.Employee, created.Id, default));
    }

    private static async Task<User> SeedUserAsync(TestDatabaseFixture fixture, string name, UserRole role)
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            FullName = name,
            Email = $"{Guid.NewGuid():N}@example.test",
            PasswordHash = "HashOnly",
            Role = role,
            Status = UserStatus.Active
        };
        fixture.Context.Users.Add(user);
        await fixture.Context.SaveChangesAsync();
        return user;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_storageDir))
            {
                Directory.Delete(_storageDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup failure.
        }
    }

    private sealed class TestConfiguration(Dictionary<string, string?> values) : IConfiguration
    {
        public string? this[string key]
        {
            get => values.TryGetValue(key, out var val) ? val : null;
            set => values[key] = value;
        }

        public IEnumerable<IConfigurationSection> GetChildren() => [];
        public IChangeToken GetReloadToken() => new CancellationChangeToken(CancellationToken.None);
        public IConfigurationSection GetSection(string key) => throw new NotImplementedException();
    }

    private sealed class FailNextSaveInterceptor : SaveChangesInterceptor
    {
        public bool ShouldFail { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (ShouldFail)
            {
                ShouldFail = false;
                throw new InvalidOperationException("Simulated DB failure");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}

