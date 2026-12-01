using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HRShiftManagement.API.Controllers;
using HRShiftManagement.API.Extensions;
using HRShiftManagement.Application.DTOs.Notifications;
using HRShiftManagement.Application.DTOs.ShiftAssignments;
using HRShiftManagement.Application.DTOs.Shifts;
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

namespace HRShiftManagement.API.Tests.Notifications;

public class NotificationApiTests
{
    [Fact]
    public async Task AdminAssignmentAppearsInEmployeeNotificationsAndSchedule()
    {
        using var app = new TestApplication();
        using var admin = app.CreateClient(app.Admin);
        using var employee = app.CreateClient(app.Employee);
        using var otherEmployee = app.CreateClient(app.OtherEmployee);

        Assert.Equal(HttpStatusCode.OK, (await app.AssignAsync(admin, app.Employee)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await app.AssignAsync(admin, app.Employee)).StatusCode);

        var notification = Assert.Single((await ListAsync(employee)).Items);
        Assert.Equal("ShiftAssigned", notification.Type);
        Assert.Equal(app.Shift.Name, notification.ShiftName);
        Assert.Equal(app.WorkDate, notification.WorkDate);
        Assert.Equal(app.Shift.StartTime, notification.StartTime);
        Assert.Equal(app.Shift.EndTime, notification.EndTime);
        Assert.Contains("15/01/2027, từ 22:00:00 đến 06:00:00 (ngày hôm sau)", notification.Message);
        Assert.Equal(app.Clock.GetUtcNow(), notification.CreatedAt);
        Assert.Equal(TimeSpan.Zero, notification.CreatedAt.Offset);
        Assert.False(notification.IsRead);
        Assert.Empty((await ListAsync(otherEmployee)).Items);

        var date = app.WorkDate.ToString("yyyy-MM-dd");
        var schedule = await employee.GetFromJsonAsync<List<EmployeeScheduleResponse>>(
            $"/api/my-schedule?from={date}&to={date}");
        Assert.Equal(app.Shift.Name, Assert.Single(schedule!).ShiftName);
    }

    [Fact]
    public async Task TemplateChangesAndRemovalNotifyOnlyAffectedEmployees()
    {
        using var app = new TestApplication();
        using var admin = app.CreateClient(app.Admin);
        using var employee = app.CreateClient(app.Employee);
        using var otherEmployee = app.CreateClient(app.OtherEmployee);
        Assert.Equal(HttpStatusCode.OK, (await app.AssignAsync(admin, app.Employee, app.OtherEmployee)).StatusCode);

        var url = $"/api/shifts/{app.Shift.Id}";
        var update = new ShiftRequest
        {
            Name = app.Shift.Name,
            StartTime = app.Shift.StartTime,
            EndTime = app.Shift.EndTime,
            ConfirmOvernight = true,
            MinEmployees = 2,
            MaxEmployees = 5
        };
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(url, update)).StatusCode);
        Assert.Single((await ListAsync(employee)).Items);

        update.Name = "Ca đêm tăng cường";
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(url, update)).StatusCode);
        var rename = Assert.Single((await ListAsync(employee)).Items, item => item.Type == "ShiftUpdated");
        Assert.Equal(update.Name, rename.ShiftName);
        Assert.Equal(app.Shift.EndTime, rename.EndTime);

        update.EndTime = new TimeOnly(7, 0);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(url, update)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(url, update)).StatusCode);
        foreach (var client in new[] { employee, otherEmployee })
        {
            var items = (await ListAsync(client)).Items;
            Assert.Equal(3, items.Count);
            var change = Assert.Single(items, item => item.Type == "ShiftUpdated" && item.EndTime == update.EndTime);
            Assert.Equal(update.Name, change.ShiftName);
            Assert.Equal(update.EndTime, change.EndTime);
            Assert.Equal(app.Shift.Name, Assert.Single(items, item => item.Type == "ShiftAssigned").ShiftName);
        }

        var removeUrl = $"/api/shift-assignments/{app.Shift.Id}/employees/{app.Employee.Id}?workDate={app.WorkDate:yyyy-MM-dd}";
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(removeUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync(removeUrl)).StatusCode);
        var removal = Assert.Single((await ListAsync(employee)).Items, item => item.Title.Contains("bị gỡ"));
        Assert.Equal("ShiftUpdated", removal.Type);
        Assert.Equal(app.WorkDate, removal.WorkDate);
        Assert.Equal(3, (await ListAsync(otherEmployee)).Items.Count);
    }

    [Theory]
    [InlineData("GET", "/api/notifications")]
    [InlineData("GET", "/api/notifications/unread-count")]
    [InlineData("PATCH", "/api/notifications/00000000-0000-0000-0000-000000000001/read")]
    [InlineData("PATCH", "/api/notifications/read-all")]
    public async Task EndpointsRequireAuthenticatedEmployee(string method, string path)
    {
        using var app = new TestApplication();
        using var anonymous = app.CreateClient();
        using var admin = app.CreateClient(app.Admin);
        using var manager = app.CreateClient(app.Manager);
        using var locked = app.CreateClient(app.LockedEmployee);

        foreach (var (client, expectedStatus) in new[]
        {
            (anonymous, HttpStatusCode.Unauthorized),
            (admin, HttpStatusCode.Forbidden),
            (manager, HttpStatusCode.Forbidden),
            (locked, HttpStatusCode.Unauthorized)
        })
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            Assert.Equal(expectedStatus, (await client.SendAsync(request)).StatusCode);
        }
    }

    [Fact]
    public async Task OwnershipPaginationAndReadTimestampsAreEnforced()
    {
        using var app = new TestApplication();
        using var admin = app.CreateClient(app.Admin);
        using var employee = app.CreateClient(app.Employee);
        using var otherEmployee = app.CreateClient(app.OtherEmployee);
        Assert.Equal(HttpStatusCode.OK, (await app.AssignAsync(admin, app.Employee, app.OtherEmployee)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.AssignAsync(admin, app.Employee, app.WorkDate.AddDays(1))).StatusCode);

        var firstPage = await ListAsync(employee, $"?pageSize=1&userId={app.OtherEmployee.Id}");
        var mine = Assert.Single(firstPage.Items);
        Assert.True(firstPage.HasMore);
        var secondPage = await ListAsync(employee, "?page=2&pageSize=1");
        Assert.False(secondPage.HasMore);
        Assert.NotEqual(mine.Id, Assert.Single(secondPage.Items).Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await employee.GetAsync("/api/notifications?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await employee.GetAsync("/api/notifications?pageSize=101")).StatusCode);

        var theirs = Assert.Single((await ListAsync(otherEmployee)).Items);
        Assert.Equal(HttpStatusCode.NotFound, (await employee.PatchAsync($"/api/notifications/{theirs.Id}/read", null)).StatusCode);
        Assert.Equal(2, await UnreadAsync(employee));
        Assert.Equal(1, await UnreadAsync(otherEmployee));

        app.Clock.Now = app.Clock.Now.AddMinutes(1);
        var readAt = app.Clock.Now;
        Assert.Equal(HttpStatusCode.NoContent, (await employee.PatchAsync($"/api/notifications/{mine.Id}/read", null)).StatusCode);
        Assert.Equal(1, await UnreadAsync(employee));
        app.Clock.Now = app.Clock.Now.AddMinutes(1);
        Assert.Equal(HttpStatusCode.NoContent, (await employee.PatchAsync($"/api/notifications/{mine.Id}/read", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await employee.PatchAsync($"/api/notifications/read-all?userId={app.OtherEmployee.Id}", null)).StatusCode);
        Assert.Equal(0, await UnreadAsync(employee));
        Assert.Equal(1, await UnreadAsync(otherEmployee));
        var read = (await ListAsync(employee)).Items;
        Assert.All(read, item => Assert.True(item.IsRead));
        Assert.Equal(readAt, Assert.Single(read, item => item.Id == mine.Id).ReadAt);
        Assert.Equal(app.Clock.Now, Assert.Single(read, item => item.Id != mine.Id).ReadAt);
    }

    [Fact]
    public async Task ExistingScheduleOperationsWorkBeforeNotificationMigration()
    {
        using var app = new TestApplication(enabled: false);
        using var admin = app.CreateClient(app.Admin);
        using var employee = app.CreateClient(app.Employee);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await employee.GetAsync("/api/notifications")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.AssignAsync(admin, app.Employee)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/shifts/{app.Shift.Id}", new ShiftRequest
        {
            Name = "Ca đêm đổi tên",
            StartTime = app.Shift.StartTime,
            EndTime = app.Shift.EndTime,
            ConfirmOvernight = true,
            MinEmployees = 1,
            MaxEmployees = 4
        })).StatusCode);
        var removeUrl = $"/api/shift-assignments/{app.Shift.Id}/employees/{app.Employee.Id}?workDate={app.WorkDate:yyyy-MM-dd}";
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(removeUrl)).StatusCode);
    }

    private static async Task<NotificationPage> ListAsync(HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<NotificationPage>("/api/notifications" + query))!;

    private static async Task<int> UnreadAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<UnreadNotificationCount>("/api/notifications/unread-count"))!.Count;

    private sealed class TestApplication : IDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        private readonly TestServer _server;

        public TestClock Clock { get; } = new();
        public DateOnly WorkDate { get; } = new(2027, 1, 15);
        public User Admin { get; } = NewUser("admin", UserRole.Admin);
        public User Manager { get; } = NewUser("manager", UserRole.Manager);
        public User Employee { get; } = NewUser("first", UserRole.Employee);
        public User OtherEmployee { get; } = NewUser("second", UserRole.Employee);
        public User LockedEmployee { get; } = NewUser("locked", UserRole.Employee, UserStatus.Locked);
        public Shift Shift { get; } = new()
        {
            Id = Guid.NewGuid(), Name = "Ca đêm", StartTime = new TimeOnly(22, 0),
            EndTime = new TimeOnly(6, 0), MinEmployees = 1, MaxEmployees = 4
        };

        public TestApplication(bool enabled = true)
        {
            _connection.Open();
            _server = new TestServer(new WebHostBuilder()
                .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["JwtSettings:SecretKey"] = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                    ["JwtSettings:Issuer"] = "NotificationTests",
                    ["JwtSettings:Audience"] = "NotificationTests",
                    ["Notifications:Enabled"] = enabled.ToString()
                }))
                .ConfigureServices((host, services) =>
                {
                    services.AddInfrastructureServices(host.Configuration);
                    services.AddScoped(_ => new ApplicationDbContext(
                        new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options));
                    services.AddSingleton<TimeProvider>(Clock);
                    services.AddJwtAuthentication(host.Configuration);
                    services.AddControllers().AddApplicationPart(typeof(NotificationsController).Assembly);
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
            if (!enabled)
                db.Database.ExecuteSqlRaw("DROP TABLE Notifications"); // Mô phỏng schema trước migration trên SQLite in-memory.
            db.Users.AddRange(Admin, Manager, Employee, OtherEmployee, LockedEmployee);
            db.Shifts.Add(Shift);
            db.SaveChanges();
        }

        public HttpClient CreateClient(User? user = null)
        {
            var client = _server.CreateClient();
            if (user != null)
            {
                var generator = _server.Services.GetRequiredService<IJwtTokenGenerator>();
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", generator.GenerateAccessToken(user));
            }
            return client;
        }

        public Task<HttpResponseMessage> AssignAsync(HttpClient admin, params User[] employees) =>
            AssignAsync(admin, WorkDate, employees);

        public Task<HttpResponseMessage> AssignAsync(HttpClient admin, User employee, DateOnly date) =>
            AssignAsync(admin, date, employee);

        private Task<HttpResponseMessage> AssignAsync(HttpClient admin, DateOnly date, params User[] employees) =>
            admin.PostAsJsonAsync("/api/shift-assignments", new AssignEmployeesRequest
            {
                ShiftId = Shift.Id, WorkDate = date, EmployeeIds = employees.Select(user => user.Id).ToList()
            });

        private static User NewUser(string name, UserRole role, UserStatus status = UserStatus.Active) => new()
        {
            Id = Guid.NewGuid(), FullName = name, Email = name + "@example.test",
            PasswordHash = "TestOnly", Role = role, Status = status
        };

        public void Dispose()
        {
            _server.Dispose();
            _connection.Dispose();
        }
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 1, 14, 20, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
