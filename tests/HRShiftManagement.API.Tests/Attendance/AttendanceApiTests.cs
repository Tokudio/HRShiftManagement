using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HRShiftManagement.API.Controllers;
using HRShiftManagement.API.Extensions;
using HRShiftManagement.Application.DTOs.Attendance;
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

namespace HRShiftManagement.API.Tests.Attendance;

public sealed class AttendanceApiTests
{
    private const string BaseUrl = "/api/attendance/";
    private const string CheckInUrl = BaseUrl + "check-in";
    private const string CheckOutUrl = BaseUrl + "check-out";
    private const string CurrentUrl = BaseUrl + "me";
    private const string HistoryUrl = CurrentUrl + "/history";

    [Theory]
    [InlineData("POST", CheckInUrl)]
    [InlineData("POST", CheckOutUrl)]
    [InlineData("GET", CurrentUrl)]
    [InlineData("GET", HistoryUrl)]
    public async Task EndpointsRequireActiveEmployeeJwt(string method, string url)
    {
        using var app = new TestApplication();
        foreach (var (user, status) in new (User?, HttpStatusCode)[]
        {
            (null, HttpStatusCode.Unauthorized),
            (app.Locked, HttpStatusCode.Unauthorized),
            (app.Admin, HttpStatusCode.Forbidden),
            (app.Manager, HttpStatusCode.Forbidden)
        })
        {
            using var client = app.CreateClient(user);
            using var request = new HttpRequestMessage(new HttpMethod(method), url);
            if (method == "POST")
                request.Content = JsonContent.Create(new { shiftAssignmentId = app.Assignment.Id });

            using var response = await client.SendAsync(request);
            Assert.Equal(status, response.StatusCode);
        }
    }

    [Theory]
    [InlineData(CheckInUrl)]
    [InlineData(CheckOutUrl)]
    public async Task MutationsRejectMissingInvalidOrClientManagedFields(string url)
    {
        using var app = new TestApplication();
        using var employee = app.CreateClient(app.Employee);
        foreach (var body in new object[]
        {
            new { },
            new { shiftAssignmentId = Guid.Empty },
            new { shiftAssignmentId = "không phải GUID" },
            new { shiftAssignmentId = app.Assignment.Id, userId = app.OtherEmployee.Id },
            new { shiftAssignmentId = app.Assignment.Id, checkedInAtUtc = app.Clock.Now },
            new { shiftAssignmentId = app.Assignment.Id, checkedOutAtUtc = app.Clock.Now },
            new { shiftAssignmentId = app.Assignment.Id, actualWorkingMinutes = 500 },
            new { shiftAssignmentId = app.Assignment.Id, status = "CheckedOut" }
        })
        {
            using var response = await employee.PostAsJsonAsync(url, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var history = await employee.GetFromJsonAsync<AttendanceHistoryResponse>(HistoryUrl);
        Assert.Empty(history!.Items);
    }

    [Fact]
    public async Task EmployeeChecksInAndOutWithServerTimeAndCanReloadOwnResult()
    {
        using var app = new TestApplication();
        using var employee = app.CreateClient(app.Employee);
        using var other = app.CreateClient(app.OtherEmployee);
        var body = new { shiftAssignmentId = app.Assignment.Id };

        using var missingCheckIn = await employee.PostAsJsonAsync(CheckOutUrl, body);
        Assert.Equal(HttpStatusCode.Conflict, missingCheckIn.StatusCode);
        var current = await employee.GetFromJsonAsync<CurrentAttendanceResponse>(CurrentUrl);
        Assert.Equal(app.Assignment.Id, Assert.Single(current!.EligibleShifts).ShiftAssignmentId);

        using var checkIn = await employee.PostAsJsonAsync(CheckInUrl, body);
        Assert.Equal(HttpStatusCode.Created, checkIn.StatusCode);
        var opened = await checkIn.Content.ReadFromJsonAsync<AttendanceResponse>();
        Assert.Equal("CheckedIn", opened!.Status);
        Assert.Equal(app.Clock.Now, opened.CheckedInAtUtc);

        using var foreignCheckIn = await other.PostAsJsonAsync(CheckInUrl, body);
        using var foreignCheckOut = await other.PostAsJsonAsync(CheckOutUrl, body);
        Assert.Equal(HttpStatusCode.NotFound, foreignCheckIn.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignCheckOut.StatusCode);
        var otherCurrent = await other.GetFromJsonAsync<CurrentAttendanceResponse>(
            $"{CurrentUrl}?userId={app.Employee.Id}");
        Assert.Null(otherCurrent!.OpenAttendance);
        Assert.Null(otherCurrent.LastCheckedOutAttendance);
        Assert.Empty(otherCurrent.EligibleShifts);
        var otherHistory = await other.GetFromJsonAsync<AttendanceHistoryResponse>(
            $"{HistoryUrl}?userId={app.Employee.Id}");
        Assert.Empty(otherHistory!.Items);

        app.Clock.Now = app.Clock.Now.AddSeconds(125);
        using var checkOut = await employee.PostAsJsonAsync(CheckOutUrl, body);
        Assert.Equal(HttpStatusCode.OK, checkOut.StatusCode);
        var closed = await checkOut.Content.ReadFromJsonAsync<AttendanceResponse>();
        Assert.Equal(opened.Id, closed!.Id);
        Assert.Equal("CheckedOut", closed.Status);
        Assert.Equal(app.Clock.Now, closed.CheckedOutAtUtc);
        Assert.Equal(TimeSpan.Zero, closed.CheckedOutAtUtc!.Value.Offset);
        Assert.Equal(2, closed.ActualWorkingMinutes);

        using var repeatedCheckOut = await employee.PostAsJsonAsync(CheckOutUrl, body);
        Assert.Equal(HttpStatusCode.Conflict, repeatedCheckOut.StatusCode);
        var reloaded = await employee.GetFromJsonAsync<CurrentAttendanceResponse>(CurrentUrl);
        Assert.Null(reloaded!.OpenAttendance);
        Assert.Equal(closed, reloaded.LastCheckedOutAttendance);
        var history = await employee.GetFromJsonAsync<AttendanceHistoryResponse>(HistoryUrl + "?page=1&pageSize=1");
        Assert.Equal(closed, Assert.Single(history!.Items));
        Assert.False(history.HasMore);

        using var invalidPage = await employee.GetAsync(HistoryUrl + "?page=0");
        using var invalidPageSize = await employee.GetAsync(HistoryUrl + "?pageSize=101");
        Assert.Equal(HttpStatusCode.BadRequest, invalidPage.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalidPageSize.StatusCode);
        Assert.Equal(0, await app.CountNotificationsAsync());
    }

    [Fact]
    public async Task ManagerRemovalNotifiesEmployeeAndAllowsCheckOutOfTheOpenRecord()
    {
        using var app = new TestApplication();
        using var employee = app.CreateClient(app.Employee);
        using var manager = app.CreateClient(app.Manager);
        var body = new { shiftAssignmentId = app.Assignment.Id };

        using var checkIn = await employee.PostAsJsonAsync(CheckInUrl, body);
        Assert.Equal(HttpStatusCode.Created, checkIn.StatusCode);
        var removalUrl = $"/api/shift-assignments/{app.Assignment.ShiftId}/employees/{app.Employee.Id}" +
            $"?workDate={app.Assignment.WorkDate:yyyy-MM-dd}";
        using var removal = await manager.DeleteAsync(removalUrl);
        Assert.Equal(HttpStatusCode.NoContent, removal.StatusCode);

        app.Clock.Now = app.Clock.Now.AddHours(9);
        using var checkOut = await employee.PostAsJsonAsync(CheckOutUrl, body);
        Assert.Equal(HttpStatusCode.OK, checkOut.StatusCode);
        var closed = await checkOut.Content.ReadFromJsonAsync<AttendanceResponse>();
        Assert.Equal(app.Assignment.Id, closed!.ShiftAssignmentId);
        Assert.Equal(540, closed.ActualWorkingMinutes);
        Assert.Equal(1, await app.CountNotificationsAsync());
    }

    private sealed class TestApplication : IDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        private readonly TestServer _server;

        public TestClock Clock { get; } = new();
        public User Employee { get; } = NewUser("employee", UserRole.Employee);
        public User OtherEmployee { get; } = NewUser("other", UserRole.Employee);
        public User Locked { get; } = NewUser("locked", UserRole.Employee, UserStatus.Locked);
        public User Admin { get; } = NewUser("admin", UserRole.Admin);
        public User Manager { get; } = NewUser("manager", UserRole.Manager);
        public ShiftAssignment Assignment { get; }

        public TestApplication()
        {
            _connection.Open();
            _server = new TestServer(new WebHostBuilder()
                .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["JwtSettings:SecretKey"] = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                    ["JwtSettings:Issuer"] = "AttendanceTests",
                    ["JwtSettings:Audience"] = "AttendanceTests",
                    ["Notifications:Enabled"] = "true"
                }))
                .ConfigureServices((host, services) =>
                {
                    services.AddInfrastructureServices(host.Configuration);
                    services.AddScoped(_ => new ApplicationDbContext(
                        new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options));
                    services.AddSingleton<TimeProvider>(Clock);
                    services.AddJwtAuthentication(host.Configuration);
                    services.AddControllers().AddApplicationPart(typeof(AttendanceController).Assembly);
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
            db.Users.AddRange(Employee, OtherEmployee, Locked, Admin, Manager);
            Assignment = new ShiftAssignment
            {
                Id = Guid.NewGuid(),
                EmployeeId = Employee.Id,
                WorkDate = new DateOnly(2027, 1, 15),
                Shift = new Shift
                {
                    Id = Guid.NewGuid(), Name = "Ca sáng",
                    StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(17, 0),
                    MinEmployees = 1, MaxEmployees = 4
                }
            };
            db.ShiftAssignments.Add(Assignment);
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

        public async Task<int> CountNotificationsAsync()
        {
            using var scope = _server.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.Notifications.CountAsync();
        }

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
        public DateTimeOffset Now { get; set; } = new(2027, 1, 15, 2, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
