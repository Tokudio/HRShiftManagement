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
using HRShiftManagement.Application.DTOs.LeaveRequests;
using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.DependencyInjection;
using HRShiftManagement.Infrastructure.Persistence.Context;
using HRShiftManagement.Infrastructure.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace HRShiftManagement.API.Tests.LeaveRequests;

public sealed class LeaveRequestApiTests
{
    private const string BaseUrl = "/api/leave-requests";
    private const string MyRequests = BaseUrl + "/me";
    private const string Start = "2027-01-15T09:00:00+07:00";
    private const string End = "2027-01-15T03:00:00Z";

    [Fact]
    public async Task EmployeeCreatesPendingRequestWithUtcJsonAndSeesOwnHistory()
    {
        using var app = new TestApplication();
        using var employee = app.CreateClient(app.Employee);
        using var other = app.CreateClient(app.OtherEmployee);

        using var response = await employee.PostAsJsonAsync(BaseUrl, new
        {
            startTime = Start,
            endTime = End,
            reason = "  Việc gia đình  "
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("2027-01-15T02:00:00Z", json.GetProperty("startTimeUtc").GetString());
        Assert.Equal("2027-01-15T03:00:00Z", json.GetProperty("endTimeUtc").GetString());
        Assert.Equal("2027-01-15T02:00:00Z", json.GetProperty("createdAt").GetString());
        Assert.Equal("Việc gia đình", json.GetProperty("reason").GetString());
        Assert.Equal("Pending", json.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("updatedAt").ValueKind);
        Assert.False(json.TryGetProperty("userId", out _));
        var id = json.GetProperty("id").GetGuid();

        using var listed = await employee.GetAsync(MyRequests);
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.True(listed.Headers.CacheControl?.NoStore);
        var listedJson = await listed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, listedJson.GetProperty("page").GetInt32());
        Assert.False(listedJson.GetProperty("hasMore").GetBoolean());
        var visible = Assert.Single(listedJson.GetProperty("items").EnumerateArray());
        Assert.Equal(id, visible.GetProperty("id").GetGuid());
        Assert.Equal("2027-01-15T02:00:00Z", visible.GetProperty("startTimeUtc").GetString());
        Assert.Equal("2027-01-15T03:00:00Z", visible.GetProperty("endTimeUtc").GetString());

        var hidden = await other.GetFromJsonAsync<LeaveRequestPage>($"{MyRequests}?userId={app.Employee.Id}");
        Assert.Empty(hidden!.Items);
        var stored = Assert.Single(await app.GetRowsAsync());
        Assert.Equal(id, stored.Id);
        Assert.Equal(app.Employee.Id, stored.UserId);
    }

    [Theory]
    [InlineData("startTime")]
    [InlineData("endTime")]
    [InlineData("reason")]
    public async Task CreateRejectsMissingOrNullRequiredFields(string field)
    {
        using var app = new TestApplication();
        using var employee = app.CreateClient(app.Employee);
        var body = ValidBody();
        body.Remove(field);
        using var missing = await employee.PostAsJsonAsync(BaseUrl, body);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);

        body[field] = null;
        using var nullValue = await employee.PostAsJsonAsync(BaseUrl, body);
        Assert.Equal(HttpStatusCode.BadRequest, nullValue.StatusCode);
        Assert.Empty(await app.GetRowsAsync());
    }

    [Theory]
    [InlineData("startTime")]
    [InlineData("endTime")]
    public async Task CreateRejectsInvalidDatesAndMissingOrMalformedOffsets(string field)
    {
        using var app = new TestApplication();
        using var employee = app.CreateClient(app.Employee);
        foreach (var invalid in new object[]
        {
            "2027-01-15T02:00:00", "2027-01-15T09:00:00+0700", "2027-02-30T02:00:00Z",
            "2027-01-15T25:00:00Z", "2027-01-15T02:00:00+14:01", "0001-01-01T00:00:00Z",
            "2027-01-15T02:00:00.Z", "2027-01-15T02:00:00.12345678Z", "không hợp lệ", 1
        })
        {
            var body = ValidBody();
            body[field] = invalid;
            using var response = await employee.PostAsJsonAsync(BaseUrl, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        Assert.Empty(await app.GetRowsAsync());
    }

    [Fact]
    public async Task CreateRejectsOwnerStatusAndOtherServerManagedFields()
    {
        using var app = new TestApplication();
        using var employee = app.CreateClient(app.Employee);
        foreach (var (field, value) in new (string, object)[]
        {
            ("userId", app.OtherEmployee.Id), ("status", "Approved"), ("status", "Rejected"),
            ("createdAt", Start), ("updatedAt", Start), ("approvedBy", app.Manager.Id), ("approvedAt", Start)
        })
        {
            var body = ValidBody();
            body[field] = value;
            using var response = await employee.PostAsJsonAsync(BaseUrl, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        Assert.Empty(await app.GetRowsAsync());
    }

    [Theory]
    [InlineData("POST", BaseUrl)]
    [InlineData("GET", MyRequests)]
    public async Task EndpointsRequireValidJwtForAnActiveEmployee(string method, string url)
    {
        using var app = new TestApplication();
        foreach (var (token, status) in new (string?, HttpStatusCode)[]
        {
            (null, HttpStatusCode.Unauthorized),
            ("invalid.test.token", HttpStatusCode.Unauthorized),
            (app.CreateExpiredToken(), HttpStatusCode.Unauthorized),
            (app.TokenFor(app.Locked), HttpStatusCode.Unauthorized),
            (app.TokenFor(app.Manager), HttpStatusCode.Forbidden),
            (app.TokenFor(app.Admin), HttpStatusCode.Forbidden)
        })
        {
            using var client = app.CreateClientWithToken(token);
            using var request = new HttpRequestMessage(new HttpMethod(method), url);
            if (method == "POST")
                request.Content = JsonContent.Create(ValidBody());
            using var response = await client.SendAsync(request);
            Assert.Equal(status, response.StatusCode);
        }
        Assert.Empty(await app.GetRowsAsync());
    }

    [Fact]
    public async Task OverlapReturns409OnlyForOwnerAndKeepsTheOriginalRequest()
    {
        using var app = new TestApplication();
        using var employee = app.CreateClient(app.Employee);
        using var other = app.CreateClient(app.OtherEmployee);
        using var first = await employee.PostAsJsonAsync(BaseUrl, ValidBody());
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var original = Assert.Single(await app.GetRowsAsync());

        using var repeated = await employee.PostAsJsonAsync(BaseUrl, ValidBody());
        Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);
        Assert.Equal(original.Id, Assert.Single(await app.GetRowsAsync()).Id);

        using var independent = await other.PostAsJsonAsync(BaseUrl, ValidBody());
        Assert.Equal(HttpStatusCode.Created, independent.StatusCode);
        Assert.Equal(2, (await app.GetRowsAsync()).Count);
        var own = await other.GetFromJsonAsync<LeaveRequestPage>(MyRequests);
        Assert.NotEqual(original.Id, Assert.Single(own!.Items).Id);
    }

    [Fact]
    public async Task LockTimeoutReturns503WithoutExposingInternalDetails()
    {
        using var app = new TestApplication(new TimedOutLock());
        using var employee = app.CreateClient(app.Employee);
        using var response = await employee.PostAsJsonAsync(BaseUrl, ValidBody());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain(TimedOutLock.InternalDetail, await response.Content.ReadAsStringAsync());
        Assert.Empty(await app.GetRowsAsync());
    }

    [Fact]
    public async Task PersonalHistoryRejectsInvalidPagination()
    {
        using var app = new TestApplication();
        using var employee = app.CreateClient(app.Employee);
        foreach (var query in new[] { "?page=0", "?page=1000001", "?pageSize=0", "?pageSize=101", "?page=abc" })
        {
            using var response = await employee.GetAsync(MyRequests + query);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task PaginationReturnsStablePagesAndTheirHasMoreFlag()
    {
        using var app = new TestApplication();
        using var employee = app.CreateClient(app.Employee);
        using var first = await employee.PostAsJsonAsync(BaseUrl, ValidBody());
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var adjacent = ValidBody();
        adjacent["startTime"] = End;
        adjacent["endTime"] = "2027-01-15T04:00:00Z";
        using var second = await employee.PostAsJsonAsync(BaseUrl, adjacent);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);

        var p1 = (await employee.GetFromJsonAsync<LeaveRequestPage>(MyRequests + "?pageSize=1"))!;
        var p2 = (await employee.GetFromJsonAsync<LeaveRequestPage>(MyRequests + "?page=2&pageSize=1"))!;
        Assert.Equal(1, p1.Page);
        Assert.Equal(2, p2.Page);
        Assert.True(p1.HasMore);
        Assert.False(p2.HasMore);
        var expected = (await app.GetRowsAsync()).OrderByDescending(row => row.Id).Select(row => row.Id);
        Assert.Equal(expected, p1.Items.Concat(p2.Items).Select(row => row.Id));
    }

    private static Dictionary<string, object?> ValidBody() => new()
    {
        ["startTime"] = Start,
        ["endTime"] = End,
        ["reason"] = "Việc cá nhân"
    };

    private sealed class TestApplication : IDisposable
    {
        private const string Issuer = "LeaveRequestsTests";
        private readonly string _key = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        private readonly TestServer _server;

        public User Employee { get; } = NewUser("employee", UserRole.Employee);
        public User OtherEmployee { get; } = NewUser("other", UserRole.Employee);
        public User Locked { get; } = NewUser("locked", UserRole.Employee, UserStatus.Locked);
        public User Admin { get; } = NewUser("admin", UserRole.Admin);
        public User Manager { get; } = NewUser("manager", UserRole.Manager);

        public TestApplication(ILeaveRequestLock? requestLock = null)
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
                        new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options));
                    services.AddSingleton<TimeProvider, FixedClock>();
                    services.AddScoped<ILeaveRequestLock>(_ => requestLock ?? new TestLock());
                    services.AddJwtAuthentication(host.Configuration);
                    services.AddControllers().AddApplicationPart(typeof(LeaveRequestsController).Assembly);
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
            db.SaveChanges();
        }

        public string TokenFor(User user) =>
            _server.Services.GetRequiredService<IJwtTokenGenerator>().GenerateAccessToken(user);

        public string CreateExpiredToken()
        {
            var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_key)),
                SecurityAlgorithms.HmacSha256);
            var jwt = new JwtSecurityToken(Issuer, Issuer,
                [new Claim(ClaimTypes.NameIdentifier, Employee.Id.ToString()), new Claim(ClaimTypes.Role, "Employee")],
                expires: DateTime.UtcNow.AddMinutes(-5), signingCredentials: credentials);
            return new JwtSecurityTokenHandler().WriteToken(jwt);
        }

        public HttpClient CreateClient(User user) => CreateClientWithToken(TokenFor(user));

        public HttpClient CreateClientWithToken(string? token)
        {
            var client = _server.CreateClient();
            if (token is not null)
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client;
        }

        public async Task<List<LeaveRequest>> GetRowsAsync()
        {
            using var scope = _server.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.LeaveRequests.AsNoTracking().ToListAsync();
        }

        private static User NewUser(string name, UserRole role, UserStatus status = UserStatus.Active) => new()
        {
            Id = Guid.NewGuid(), FullName = name, Email = $"{name}@example.test",
            PasswordHash = "TestOnly", Role = role, Status = status
        };

        public void Dispose()
        {
            _server.Dispose();
            _connection.Dispose();
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2027, 1, 15, 2, 0, 0, TimeSpan.Zero);
    }

    private sealed class TestLock : ILeaveRequestLock
    {
        public Task AcquireAsync(Guid userId, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class TimedOutLock : ILeaveRequestLock
    {
        public const string InternalDetail = "Test SQL connection details";

        public Task AcquireAsync(Guid userId, CancellationToken ct) =>
            throw new LeaveRequestTemporarilyUnavailableException(InternalDetail);
    }
}
