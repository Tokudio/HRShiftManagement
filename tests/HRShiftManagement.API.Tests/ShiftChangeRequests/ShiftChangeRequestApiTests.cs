using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using HRShiftManagement.API.Controllers;
using HRShiftManagement.API.Extensions;
using HRShiftManagement.Application.Common;
using HRShiftManagement.Application.DTOs.ShiftAssignments;
using HRShiftManagement.Application.DTOs.ShiftChangeRequests;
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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace HRShiftManagement.API.Tests.ShiftChangeRequests;

public sealed class ShiftChangeRequestApiTests : IDisposable
{
    private const string Requests = "/api/shift-change-requests";
    private const string History = Requests + "/me";
    private const string Issuer = "ShiftChangeRequestTests";
    private static readonly DateOnly WorkDate = new(2027, 1, 15);
    private static readonly DateTimeOffset Start = new(2027, 1, 15, 2, 0, 0, TimeSpan.Zero);

    private readonly string _key = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly TestServer _server;
    private readonly User _employee = NewUser("employee", UserRole.Employee);
    private readonly User _other = NewUser("other", UserRole.Employee);
    private readonly User _locked = NewUser("locked", UserRole.Employee, UserStatus.Locked);
    private readonly User _manager = NewUser("manager", UserRole.Manager);
    private readonly User _admin = NewUser("admin", UserRole.Admin);
    private readonly TestClock _clock = new();
    private readonly TransientWriteFailure _failure = new();
    private readonly ShiftAssignment _first;
    private readonly ShiftAssignment _later;
    private readonly ShiftAssignment _weekEdge;
    private readonly ShiftAssignment _outsideWeek;
    private readonly ShiftAssignment _foreign;

    public ShiftChangeRequestApiTests()
    {
        _connection.Open();
        _server = new TestServer(new WebHostBuilder()
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtSettings:SecretKey"] = _key,
                ["JwtSettings:Issuer"] = Issuer,
                ["JwtSettings:Audience"] = Issuer
            }))
            .ConfigureServices((host, services) =>
            {
                services.AddInfrastructureServices(host.Configuration);
                services.AddScoped(_ => new ApplicationDbContext(
                    new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection)
                        .AddInterceptors(_failure).Options));
                services.AddSingleton<TimeProvider>(_clock);
                services.AddJwtAuthentication(host.Configuration);
                services.AddControllers().AddApplicationPart(typeof(ShiftChangeRequestsController).Assembly);
            })
            .Configure(app =>
            {
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints => endpoints.MapControllers());
            }));

        _first = NewAssignment(_employee, 9, WorkDate);
        _later = NewAssignment(_employee, 15, WorkDate);
        _weekEdge = NewAssignment(_employee, 9, WorkDate.AddDays(6));
        _outsideWeek = NewAssignment(_employee, 9, WorkDate.AddDays(7));
        _foreign = NewAssignment(_other, 9, WorkDate);
        using var scope = _server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.EnsureCreated();
        db.Users.AddRange(_employee, _other, _locked, _manager, _admin);
        db.ShiftAssignments.AddRange(_later, _foreign, _outsideWeek, _weekEdge, _first);
        db.SaveChanges();
    }

    [Fact]
    public async Task PostAndHistoryUseAuthenticatedOwnerNoStoreAndUtcJson()
    {
        using var employee = Client(TokenFor(_employee));
        using var other = Client(TokenFor(_other));
        using var response = await employee.PostAsJsonAsync(Requests, Body());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var created = await response.Content.ReadFromJsonAsync<ShiftChangeRequestResponse>();
        Assert.NotNull(created);
        Assert.Equal(_first.Id, created.OriginalShiftAssignmentId);
        Assert.Equal(_first.Id, created.ShiftAssignmentId);
        Assert.Equal(_first.WorkDate, created.WorkDate);
        Assert.Equal(_first.Shift.Name, created.ShiftName);
        Assert.Equal(Start.UtcDateTime, created.ScheduledStartUtc);
        Assert.Equal(Start.UtcDateTime.AddHours(2), created.ScheduledEndUtc);
        Assert.Equal(_clock.Now.UtcDateTime, created.CreatedAt);
        Assert.Equal("Việc cá nhân", created.Reason);
        Assert.Equal("Pending", created.Status);
        Assert.Null(created.UpdatedAt);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        AssertUtcJson(json.RootElement);

        var stored = Assert.Single(await RowsAsync());
        Assert.Equal(_employee.Id, stored.UserId);
        Assert.Equal(_employee.Id.ToString(), stored.CreatedBy);
        Assert.Equal(created.Id, stored.Id);

        using var otherResponse = await other.PostAsJsonAsync(Requests, Body(_foreign.Id));
        Assert.Equal(HttpStatusCode.Created, otherResponse.StatusCode);
        using var ownHistory = await employee.GetAsync(History);
        Assert.Equal(HttpStatusCode.OK, ownHistory.StatusCode);
        Assert.True(ownHistory.Headers.CacheControl?.NoStore);
        using var historyJson = JsonDocument.Parse(await ownHistory.Content.ReadAsStringAsync());
        AssertUtcJson(Assert.Single(historyJson.RootElement.GetProperty("items").EnumerateArray()));
        var ownPage = await ownHistory.Content.ReadFromJsonAsync<ShiftChangeRequestPage>();
        var foreignPage = await other.GetFromJsonAsync<ShiftChangeRequestPage>(History);
        Assert.Equal(created, Assert.Single(ownPage!.Items));
        Assert.Equal(_foreign.Id, Assert.Single(foreignPage!.Items).OriginalShiftAssignmentId);
    }

    [Theory]
    [InlineData("reason", "missing")]
    [InlineData("reason", "null")]
    [InlineData("reason", "empty")]
    [InlineData("reason", "blank")]
    [InlineData("reason", "overlong")]
    [InlineData("shiftAssignmentId", "missing")]
    [InlineData("shiftAssignmentId", "null")]
    [InlineData("shiftAssignmentId", "malformed")]
    [InlineData("shiftAssignmentId", "empty-guid")]
    public async Task RequiredFieldsAndAssignmentIdAreValidated(string field, string variant)
    {
        using var employee = Client(TokenFor(_employee));
        var body = Body();
        if (variant == "missing")
            body.Remove(field);
        else
            body[field] = variant switch
            {
                "null" => null,
                "empty" => "",
                "blank" => " \t ",
                "overlong" => new string('ệ', 1001),
                "empty-guid" => Guid.Empty,
                _ => "invalid-guid"
            };

        using var response = await employee.PostAsJsonAsync(Requests, body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await RowsAsync());
    }

    [Theory]
    [InlineData("userId")]
    [InlineData("status")]
    [InlineData("originalShiftAssignmentId")]
    [InlineData("workDate")]
    [InlineData("shiftName")]
    [InlineData("scheduledStartUtc")]
    [InlineData("scheduledEndUtc")]
    [InlineData("createdAt")]
    [InlineData("updatedAt")]
    [InlineData("approvedBy")]
    [InlineData("approvedAt")]
    [InlineData("requestedShiftId")]
    public async Task ClientCannotSetServerManagedOrOutOfScopeFields(string field)
    {
        using var employee = Client(TokenFor(_employee));
        var body = Body();
        body[field] = field == "status" ? "Approved" : _other.Id.ToString();
        using var response = await employee.PostAsJsonAsync(Requests, body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await RowsAsync());
    }

    [Theory]
    [InlineData("missing", HttpStatusCode.Unauthorized)]
    [InlineData("invalid", HttpStatusCode.Unauthorized)]
    [InlineData("expired", HttpStatusCode.Unauthorized)]
    [InlineData("locked", HttpStatusCode.Unauthorized)]
    [InlineData("manager", HttpStatusCode.Forbidden)]
    [InlineData("admin", HttpStatusCode.Forbidden)]
    public async Task BothEndpointsRequireAnActiveEmployee(string credential, HttpStatusCode expected)
    {
        var token = credential switch
        {
            "missing" => null,
            "invalid" => "invalid.jwt.value",
            "expired" => ExpiredToken(),
            "locked" => TokenFor(_locked),
            "manager" => TokenFor(_manager),
            _ => TokenFor(_admin)
        };

        using var client = Client(token);
        using var post = await client.PostAsJsonAsync(Requests, Body());
        using var get = await client.GetAsync(History);
        Assert.Equal(expected, post.StatusCode);
        Assert.Equal(expected, get.StatusCode);
        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task UnknownAndForeignAssignmentsReturnSameNotFound()
    {
        using var employee = Client(TokenFor(_employee));
        using var unknown = await employee.PostAsJsonAsync(Requests, Body(Guid.NewGuid()));
        using var foreign = await employee.PostAsJsonAsync(Requests, Body(_foreign.Id));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(), await foreign.Content.ReadAsStringAsync());
        Assert.Empty(await RowsAsync());
    }

    [Theory]
    [InlineData(ShiftChangeRequestStatus.Pending)]
    [InlineData(ShiftChangeRequestStatus.Approved)]
    public async Task PendingOrApprovedReturnsConflict(ShiftChangeRequestStatus status)
    {
        using var employee = Client(TokenFor(_employee));
        using var created = await employee.PostAsJsonAsync(Requests, Body());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var scope = _server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.ShiftChangeRequests.ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, status));

        using var duplicate = await employee.PostAsJsonAsync(Requests, Body());
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(status, Assert.Single(await RowsAsync()).Status);
    }

    [Fact]
    public async Task ShiftAtStartReturnsConflict()
    {
        using var employee = Client(TokenFor(_employee));
        _clock.Now = Start;
        using var expiredShift = await employee.PostAsJsonAsync(Requests, Body());
        Assert.Equal(HttpStatusCode.Conflict, expiredShift.StatusCode);
        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task SimulatedTransientFailureReturnsSafe503WithoutPersisting()
    {
        using var employee = Client(TokenFor(_employee));
        _failure.Enabled = true;

        using var response = await employee.PostAsJsonAsync(Requests, Body());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var message = body.RootElement.GetProperty("message").GetString();
        Assert.Contains("Hãy kiểm tra danh sách", message);
        Assert.DoesNotContain(TransientWriteFailure.InternalDetail, message);
        Assert.Empty(await RowsAsync());
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=1000001")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("page=abc")]
    public async Task InvalidPaginationReturnsBadRequest(string query)
    {
        using var employee = Client(TokenFor(_employee));
        using var response = await employee.GetAsync(History + "?" + query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task HistoryExposesStablePagesAndHasMore()
    {
        using var employee = Client(TokenFor(_employee));
        using var first = await employee.PostAsJsonAsync(Requests, Body());
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstItem = await first.Content.ReadFromJsonAsync<ShiftChangeRequestResponse>();
        _clock.Now = _clock.Now.AddMinutes(1);
        using var second = await employee.PostAsJsonAsync(Requests, Body(_later.Id));
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var secondItem = await second.Content.ReadFromJsonAsync<ShiftChangeRequestResponse>();

        var pageOne = await employee.GetFromJsonAsync<ShiftChangeRequestPage>(History + "?pageSize=1");
        var pageTwo = await employee.GetFromJsonAsync<ShiftChangeRequestPage>(History + "?page=2&pageSize=1");
        Assert.True(pageOne!.HasMore);
        Assert.Equal(1, pageOne.Page);
        Assert.Equal(secondItem, Assert.Single(pageOne.Items));
        Assert.False(pageTwo!.HasMore);
        Assert.Equal(2, pageTwo.Page);
        Assert.Equal(firstItem, Assert.Single(pageTwo.Items));
    }

    [Fact]
    public async Task MyScheduleAddsRealAssignmentIdPreservingOwnerFieldsOrderingAndSevenDayRange()
    {
        using var employee = Client(TokenFor(_employee));
        using var other = Client(TokenFor(_other));
        var from = WorkDate.ToString("yyyy-MM-dd");
        var to = WorkDate.AddDays(6).ToString("yyyy-MM-dd");
        const string schedule = "/api/my-schedule";
        var url = $"{schedule}?from={from}&to={to}";
        var result = await employee.GetFromJsonAsync<List<EmployeeScheduleResponse>>(url);
        Assert.Equal(new[] { _first.Id, _later.Id, _weekEdge.Id }, result!.Select(item => item.ShiftAssignmentId));
        Assert.DoesNotContain(result!, item => item.ShiftAssignmentId == _outsideWeek.Id || item.ShiftAssignmentId == _foreign.Id);
        var row = result![0];
        Assert.Equal(_first.WorkDate, row.WorkDate);
        Assert.Equal(_first.Shift.Name, row.ShiftName);
        Assert.Equal(_first.Shift.StartTime, row.StartTime);
        Assert.Equal(_first.Shift.EndTime, row.EndTime);
        var foreign = Assert.Single((await other.GetFromJsonAsync<List<EmployeeScheduleResponse>>(url))!);
        Assert.Equal(_foreign.Id, foreign.ShiftAssignmentId);

        using var overRange = await employee.GetAsync($"{schedule}?from={from}&to={WorkDate.AddDays(7):yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.BadRequest, overRange.StatusCode);
    }

    private Dictionary<string, object?> Body(Guid? assignmentId = null) => new()
    {
        ["shiftAssignmentId"] = assignmentId ?? _first.Id,
        ["reason"] = "  Việc cá nhân  "
    };

    private static void AssertUtcJson(JsonElement item)
    {
        foreach (var field in new[] { "scheduledStartUtc", "scheduledEndUtc", "createdAt" })
            Assert.EndsWith("Z", item.GetProperty(field).GetString());
    }

    private string TokenFor(User user) =>
        _server.Services.GetRequiredService<IJwtTokenGenerator>().GenerateAccessToken(user);

    private string ExpiredToken()
    {
        var signing = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_key)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(Issuer, Issuer,
            [new Claim(ClaimTypes.NameIdentifier, _employee.Id.ToString()), new Claim(ClaimTypes.Role, "Employee")],
            expires: DateTime.UtcNow.AddMinutes(-5), signingCredentials: signing);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private HttpClient Client(string? token)
    {
        var client = _server.CreateClient();
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<List<ShiftChangeRequest>> RowsAsync()
    {
        using var scope = _server.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().ShiftChangeRequests.AsNoTracking().ToListAsync();
    }

    private static User NewUser(string name, UserRole role, UserStatus status = UserStatus.Active) => new()
    {
        Id = Guid.NewGuid(), FullName = name, Email = $"{name}@example.test",
        PasswordHash = "TestOnly", Role = role, Status = status, CreatedAt = Start.UtcDateTime
    };

    private static ShiftAssignment NewAssignment(User employee, int hour, DateOnly date)
    {
        var shift = new Shift
        {
            Id = Guid.NewGuid(), Name = $"Ca kiểm thử {Guid.NewGuid():N}", StartTime = new(hour, 0), EndTime = new(hour + 2, 0),
            MinEmployees = 1, MaxEmployees = 5, CreatedAt = Start.UtcDateTime
        };
        return new ShiftAssignment
        {
            Id = Guid.NewGuid(), Shift = shift, ShiftId = shift.Id, EmployeeId = employee.Id,
            WorkDate = date, CreatedAt = Start.UtcDateTime
        };
    }

    public void Dispose()
    {
        _server.Dispose();
        _connection.Dispose();
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = Start.AddHours(-1);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class TransientWriteFailure : SaveChangesInterceptor
    {
        public const string InternalDetail = "Thông tin nội bộ dùng trong kiểm thử";
        public bool Enabled { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Enabled)
                throw new ShiftChangeRequestTemporarilyUnavailableException(new InvalidOperationException(InternalDetail));

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
