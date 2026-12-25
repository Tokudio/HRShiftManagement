using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HRShiftManagement.API.Controllers;
using HRShiftManagement.API.Extensions;
using HRShiftManagement.Application.DTOs.Payroll;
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

namespace HRShiftManagement.API.Tests.Payroll;

public sealed class SalaryRatesApiTests
{
    private const string BaseUrl = "/api/salary-rates";

    [Theory]
    [InlineData("GET", BaseUrl)]
    [InlineData("POST", BaseUrl)]
    public async Task EndpointsRequireManagerJwt(string method, string url)
    {
        using var app = new TestApplication();
        foreach (var (user, expectedStatus) in new (User?, HttpStatusCode)[]
        {
            (null, HttpStatusCode.Unauthorized),
            (app.Locked, HttpStatusCode.Unauthorized),
            (app.Employee, HttpStatusCode.Forbidden),
            (app.Admin, HttpStatusCode.Forbidden)
        })
        {
            using var client = app.CreateClient(user);
            using var request = new HttpRequestMessage(new HttpMethod(method), url);
            if (method == "POST")
            {
                request.Content = JsonContent.Create(new
                {
                    userId = app.Employee.Id,
                    hourlyRate = 50000m,
                    effectiveYear = 2026,
                    effectiveMonth = 11
                });
            }

            using var response = await client.SendAsync(request);
            Assert.Equal(expectedStatus, response.StatusCode);
        }
    }

    [Fact]
    public async Task ManagerCanCreateUpdateAndQuerySalaryRates()
    {
        using var app = new TestApplication();
        using var client = app.CreateClient(app.Manager);

        // 1. Create -> 201 Created
        var createResponse = await client.PostAsJsonAsync(BaseUrl, new
        {
            userId = app.Employee.Id,
            hourlyRate = 45000m,
            effectiveYear = 2026,
            effectiveMonth = 11
        });
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<EmployeeSalaryRateHistoryItem>();
        Assert.NotNull(created);
        Assert.Equal(45000m, created.HourlyRate);

        // 2. Duplicate month -> 409 Conflict
        var duplicateResponse = await client.PostAsJsonAsync(BaseUrl, new
        {
            userId = app.Employee.Id,
            hourlyRate = 46000m,
            effectiveYear = 2026,
            effectiveMonth = 11
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        // 3. Update -> 200 OK
        var updateResponse = await client.PutAsJsonAsync($"{BaseUrl}/{created.Id}", new
        {
            hourlyRate = 52000m
        });
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var updated = await updateResponse.Content.ReadFromJsonAsync<EmployeeSalaryRateHistoryItem>();
        Assert.NotNull(updated);
        Assert.Equal(52000m, updated.HourlyRate);

        // 4. List & History -> 200 OK
        var listResponse = await client.GetAsync(BaseUrl);
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var page = await listResponse.Content.ReadFromJsonAsync<SalaryRatePageResponse>();
        Assert.NotNull(page);
        var empSummary = Assert.Single(page.Items);
        Assert.Equal(52000m, empSummary.HourlyRate);
        Assert.True(empSummary.HasRate);

        var historyResponse = await client.GetAsync($"{BaseUrl}/{app.Employee.Id}");
        Assert.Equal(HttpStatusCode.OK, historyResponse.StatusCode);
    }

    [Fact]
    public async Task HistoryReportsOnlyRatesUsedInConfirmedPayroll()
    {
        using var app = new TestApplication();
        await app.AddEmployeeProfileAsync();
        await app.AddCompletedShiftAsync(new DateOnly(2026, 10, 15));
        using var client = app.CreateClient(app.Manager);
        var inUse = await CreateRate(10);
        var future = await CreateRate(12);
        var preview = (await client.GetFromJsonAsync<PayrollPreviewResponse>("/api/payroll/preview?fromDate=2026-10-01&toDate=2026-10-31"))!;
        using var confirm = await client.PostAsJsonAsync("/api/payroll/confirm",
            new ConfirmPayrollRequest(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), preview.PreviewHash));
        Assert.Equal(HttpStatusCode.Created, confirm.StatusCode);

        var history = (await client.GetFromJsonAsync<EmployeeSalaryRateHistoryResponse>($"{BaseUrl}/{app.Employee.Id}"))!;
        Assert.True(history.Rates.Single(r => r.Id == inUse.Id).IsUsedInConfirmedPayroll);
        Assert.False(history.Rates.Single(r => r.Id == future.Id).IsUsedInConfirmedPayroll);
        using var blocked = await client.PutAsJsonAsync($"{BaseUrl}/{inUse.Id}", new { hourlyRate = 24000.12m });
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains("SalaryRateAlreadyUsed", await blocked.Content.ReadAsStringAsync());

        async Task<EmployeeSalaryRateHistoryItem> CreateRate(int month)
        {
            using var response = await client.PostAsJsonAsync(BaseUrl, new
            {
                userId = app.Employee.Id, hourlyRate = 20000.15m, effectiveYear = 2026, effectiveMonth = month
            });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<EmployeeSalaryRateHistoryItem>())!;
        }
    }

    [Fact]
    public async Task CreateAndUpdateValidateDecimalScaleWithoutRounding()
    {
        using var app = new TestApplication();
        using var client = app.CreateClient(app.Manager);
        foreach (var invalid in new[] { 0.001m, 0.011m, 100000000.01m })
        {
            using var rejected = await client.PostAsJsonAsync(BaseUrl, new
            {
                userId = app.Employee.Id, hourlyRate = invalid, effectiveYear = 2026, effectiveMonth = 10
            });
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        }
        using var created = await client.PostAsJsonAsync(BaseUrl, new
        {
            userId = app.Employee.Id, hourlyRate = 0.01m, effectiveYear = 2026, effectiveMonth = 10
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var rate = (await created.Content.ReadFromJsonAsync<EmployeeSalaryRateHistoryItem>())!;
        using var rejectedUpdate = await client.PutAsJsonAsync($"{BaseUrl}/{rate.Id}", new { hourlyRate = 10000.123m });
        Assert.Equal(HttpStatusCode.BadRequest, rejectedUpdate.StatusCode);
        var history = (await client.GetFromJsonAsync<EmployeeSalaryRateHistoryResponse>($"{BaseUrl}/{app.Employee.Id}"))!;
        Assert.Equal(0.01m, Assert.Single(history.Rates).HourlyRate);
    }

    internal sealed class TestApplication : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly TestServer _server;

        public User Employee { get; } = NewUser("Employee", UserRole.Employee);
        public User Manager { get; } = NewUser("Manager", UserRole.Manager);
        public User Admin { get; } = NewUser("Admin", UserRole.Admin);
        public User Locked { get; } = NewUser("Locked", UserRole.Manager, UserStatus.Locked);
        internal IServiceProvider Services => _server.Services;

        public TestApplication(bool includeEmployee = true, SaveChangesInterceptor? interceptor = null)
        {
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
            var clock = new TestClock();

            _server = new TestServer(new WebHostBuilder()
                .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["JwtSettings:SecretKey"] = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                    ["JwtSettings:Issuer"] = "SalaryRateTests",
                    ["JwtSettings:Audience"] = "SalaryRateTests"
                }))
                .ConfigureServices((host, services) =>
                {
                    services.AddInfrastructureServices(host.Configuration);
                    services.AddScoped(_ =>
                    {
                        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection);
                        if (interceptor is not null)
                            options.AddInterceptors(interceptor);
                        return new ApplicationDbContext(options.Options);
                    });
                    services.AddSingleton<TimeProvider>(clock);
                    services.AddJwtAuthentication(host.Configuration);
                    services.AddControllers().AddApplicationPart(typeof(SalaryRatesController).Assembly);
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
            db.Users.AddRange(Manager, Admin, Locked);
            if (includeEmployee)
                db.Users.Add(Employee);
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

        internal async Task AddEmployeeProfileAsync()
        {
            using var scope = _server.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.EmployeeProfiles.Add(new EmployeeProfile
            {
                Id = Guid.NewGuid(), UserId = Employee.Id, EmployeeCode = "NV001", FullName = "Nhân viên"
            });
            await db.SaveChangesAsync();
        }

        internal async Task<Guid> AddCompletedShiftAsync(DateOnly workDate)
        {
            using var scope = _server.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var shift = new Shift
            {
                Id = Guid.NewGuid(), Name = "Ca sáng", StartTime = new(8, 0), EndTime = new(16, 0),
                MinEmployees = 1, MaxEmployees = 5
            };
            var assignment = new ShiftAssignment
            {
                Id = Guid.NewGuid(), Shift = shift, EmployeeId = Employee.Id, WorkDate = workDate
            };
            var startUtc = workDate.ToDateTime(new TimeOnly(1, 0), DateTimeKind.Utc);
            var endUtc = startUtc.AddHours(8);
            var attendance = new HRShiftManagement.Domain.Entities.Attendance(assignment, startUtc, endUtc, startUtc);
            db.ShiftAssignments.Add(assignment);
            db.Attendances.Add(attendance);
            db.Entry(attendance).Property(a => a.CheckedOutAtUtc).CurrentValue = endUtc;
            db.Entry(attendance).Property(a => a.ActualWorkingMinutes).CurrentValue = 480;
            await db.SaveChangesAsync();
            return assignment.Id;
        }

        private static User NewUser(string name, UserRole role, UserStatus status = UserStatus.Active) => new()
        {
            Id = Guid.NewGuid(),
            FullName = name,
            Email = name + "@example.test",
            PasswordHash = "TestOnly",
            Role = role,
            Status = status
        };

        public void Dispose()
        {
            _server.Dispose();
            _connection.Dispose();
        }
    }

    private sealed class TestClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 15, 3, 0, 0, TimeSpan.Zero);
    }
}

