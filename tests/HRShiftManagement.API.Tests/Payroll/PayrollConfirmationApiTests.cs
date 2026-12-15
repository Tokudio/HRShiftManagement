using System.Net;
using System.Net.Http.Json;
using HRShiftManagement.Application.DTOs.Payroll;

namespace HRShiftManagement.API.Tests.Payroll;

public sealed class PayrollConfirmationApiTests
{
    private const string Url = "/api/payroll";
    private const string Period = "?year=2026&month=10";

    [Fact]
    public async Task ConfirmHistoryAndDetailUseServerSnapshot()
    {
        using var app = new SalaryRatesApiTests.TestApplication();
        await app.AddEmployeeProfileAsync();
        using var client = app.CreateClient(app.Manager);
        var preview = (await client.GetFromJsonAsync<PayrollPreviewResponse>(Url + "/preview" + Period))!;
        Assert.True(preview.CanConfirm);
        var untrusted = await client.PostAsJsonAsync(Url + "/confirm", new
        {
            preview.Year, preview.Month, preview.PreviewHash, totalAmount = 2000, confirmedByUserId = app.Employee.Id
        });
        Assert.Equal(HttpStatusCode.BadRequest, untrusted.StatusCode);
        var stale = await client.PostAsJsonAsync(Url + "/confirm", new ConfirmPayrollRequest(2026, 10, new string('A', 64)));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("PayrollPreviewChanged", await stale.Content.ReadAsStringAsync());

        var response = await client.PostAsJsonAsync(Url + "/confirm", new ConfirmPayrollRequest(2026, 10, preview.PreviewHash));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var created = (await response.Content.ReadFromJsonAsync<PayrollSummary>())!;
        Assert.Equal(app.Manager.Id, created.ConfirmedByUserId);
        Assert.Equal(0m, created.TotalAmount);
        var detail = (await client.GetFromJsonAsync<PayrollDetail>(response.Headers.Location))!;
        Assert.Equal("NV001", Assert.Single(detail.Items).EmployeeCodeSnapshot);
        var history = (await client.GetFromJsonAsync<PayrollHistoryPage>(Url + Period))!;
        Assert.Equal(created.PayrollId, Assert.Single(history.Items).PayrollId);
        var refreshed = (await client.GetFromJsonAsync<PayrollPreviewResponse>(Url + "/preview" + Period))!;
        Assert.Equal(created.PayrollId, refreshed.ConfirmedPayrollId);
        Assert.False(refreshed.CanConfirm);
        var duplicate = await client.PostAsJsonAsync(Url + "/confirm", new ConfirmPayrollRequest(2026, 10, preview.PreviewHash));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Contains("PayrollAlreadyConfirmed", await duplicate.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ConfirmRejectsInvalidHashAndBlockersAndValidatesHistoryQueries()
    {
        using var app = new SalaryRatesApiTests.TestApplication();
        using var client = app.CreateClient(app.Manager);
        var badHash = await client.PostAsJsonAsync(Url + "/confirm", new ConfirmPayrollRequest(2026, 10, "abc"));
        Assert.Equal(HttpStatusCode.BadRequest, badHash.StatusCode);
        var blocked = await client.PostAsJsonAsync(Url + "/confirm", new ConfirmPayrollRequest(2026, 10, new string('A', 64)));
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains("PayrollHasBlockingWarnings", await blocked.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url + "/" + Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "?pageSize=101")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "/preview?year=2026&month=12")).StatusCode);
    }

    [Fact]
    public async Task OtherRolesCannotConfirmOrReadPayrollHistory()
    {
        using var app = new SalaryRatesApiTests.TestApplication();
        foreach (var (user, status) in new[]
        {
            (null, HttpStatusCode.Unauthorized), (app.Locked, HttpStatusCode.Unauthorized),
            (app.Employee, HttpStatusCode.Forbidden), (app.Admin, HttpStatusCode.Forbidden)
        })
        {
            using var client = app.CreateClient(user);
            Assert.Equal(status, (await client.PostAsJsonAsync(Url + "/confirm",
                new ConfirmPayrollRequest(2026, 10, new string('A', 64)))).StatusCode);
            Assert.Equal(status, (await client.GetAsync(Url)).StatusCode);
            Assert.Equal(status, (await client.GetAsync(Url + "/" + Guid.NewGuid())).StatusCode);
        }
    }
}
