using System.Net;
using System.Net.Http.Json;
using HRShiftManagement.API.Tests.Payroll;
using HRShiftManagement.Application.DTOs.Achievements;

namespace HRShiftManagement.API.Tests.Achievements;

public sealed class AchievementAuthorizationTests
{
    [Fact]
    public async Task EmployeeReadsOwnSummaryAndCannotAwardWhileAdminAndManagerCannotReadEmployeePrivateData()
    {
        using var app = new SalaryRatesApiTests.TestApplication();
        using var employee = app.CreateClient(app.Employee);
        using var admin = app.CreateClient(app.Admin);
        using var manager = app.CreateClient(app.Manager);
        var summary = await employee.GetFromJsonAsync<AchievementSummary>("/api/achievements/me/summary");
        Assert.NotNull(summary);
        Assert.Equal(0, summary.TotalPoints);
        Assert.Equal(HttpStatusCode.OK, (await employee.GetAsync("/api/achievements/leaderboard")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/badges")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PostAsJsonAsync($"/api/badges/{Guid.NewGuid()}/award",
            new { userId = app.Employee.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/badges")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/achievements/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/achievements/me")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/badges/{Guid.NewGuid()}/award",
            new { userId = app.Employee.Id, points = 1000 })).StatusCode);
    }
}
