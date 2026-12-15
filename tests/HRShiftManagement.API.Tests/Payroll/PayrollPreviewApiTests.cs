using System.Net;
using System.Net.Http.Json;
using HRShiftManagement.Application.DTOs.Payroll;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HRShiftManagement.API.Tests.Payroll;

public sealed class PayrollPreviewApiTests
{
    private const string Url = "/api/payroll/preview?year=2026&month=11";

    [Fact]
    public async Task PreviewRequiresActiveManagerJwt()
    {
        using var app = new SalaryRatesApiTests.TestApplication();
        foreach (var (user, status) in new[]
        {
            (null, HttpStatusCode.Unauthorized),
            (app.Locked, HttpStatusCode.Unauthorized),
            (app.Employee, HttpStatusCode.Forbidden),
            (app.Admin, HttpStatusCode.Forbidden)
        })
        {
            using var client = app.CreateClient(user);
            Assert.Equal(status, (await client.GetAsync(Url)).StatusCode);
        }
    }

    [Theory]
    [InlineData("?year=2026&month=13")]
    [InlineData("?year=1999&month=11")]
    [InlineData("?year=2026")]
    [InlineData("?month=11")]
    public async Task InvalidPeriodReturnsBadRequest(string query)
    {
        using var app = new SalaryRatesApiTests.TestApplication();
        using var client = app.CreateClient(app.Manager);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/payroll/preview" + query)).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ManagerSeesOnlyEmployeeScopeAndCanPreviewWithoutWrites(bool includeEmployee)
    {
        var guard = new SaveGuard();
        using var app = new SalaryRatesApiTests.TestApplication(includeEmployee, guard);
        guard.Block = true;
        using var client = app.CreateClient(app.Manager);
        var response = await client.GetAsync(Url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var preview = await response.Content.ReadFromJsonAsync<PayrollPreviewResponse>();
        Assert.NotNull(preview);
        Assert.Equal(includeEmployee ? 1 : 0, preview.TotalEmployees);
        Assert.True(preview.HasBlockingWarnings);
        Assert.Contains("PayrollPeriodNotClosed", preview.BlockingCodes);
        if (includeEmployee)
        {
            var employee = Assert.Single(preview.Employees);
            Assert.Equal(app.Employee.Id, employee.EmployeeId);
            Assert.Contains(employee.Warnings, w => w.Code == "MissingSalaryRate" && w.Severity == PayrollWarningSeverity.Warning);
            Assert.Contains(employee.Warnings, w => w.Code == "MissingEmployeeProfile" && w.Severity == PayrollWarningSeverity.Blocking);
        }
        else
        {
            Assert.Empty(preview.Employees);
            Assert.Contains("PayrollEmptyPeriod", preview.BlockingCodes);
        }
    }

    private sealed class SaveGuard : SaveChangesInterceptor
    {
        public bool Block { get; set; }

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result) =>
            Block ? throw new InvalidOperationException("Preview không được lưu thay đổi.") : result;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(SavingChanges(eventData, result));
    }
}
