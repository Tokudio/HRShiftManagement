using System.Net;
using System.Net.Http.Json;
using HRShiftManagement.Application.DTOs.Payroll;

namespace HRShiftManagement.API.Tests.Payroll;

public sealed class PayrollConfirmationApiTests
{
    private const string Url = "/api/payroll";
    private static readonly DateOnly From = new(2026, 10, 1);
    private static readonly DateOnly To = new(2026, 10, 31);
    private const string RangeQuery = "?fromDate=2026-10-01&toDate=2026-10-31";

    [Fact]
    public async Task ConfirmHistoryAndDetailUseServerSnapshot()
    {
        using var app = new SalaryRatesApiTests.TestApplication();
        await app.AddEmployeeProfileAsync();
        await app.AddCompletedShiftAsync(new DateOnly(2026, 10, 10));
        using var client = app.CreateClient(app.Manager);
        using var rateResp = await client.PostAsJsonAsync("/api/salary-rates", new
        {
            userId = app.Employee.Id, hourlyRate = 25000m, effectiveYear = 2026, effectiveMonth = 10
        });
        Assert.Equal(HttpStatusCode.Created, rateResp.StatusCode);

        var preview = (await client.GetFromJsonAsync<PayrollPreviewResponse>(Url + "/preview" + RangeQuery))!;
        Assert.True(preview.CanConfirm);
        Assert.Equal(200000m, preview.TotalEstimatedGrossSalary);

        var untrusted = await client.PostAsJsonAsync(Url + "/confirm", new
        {
            fromDate = From, toDate = To, preview.PreviewHash, totalAmount = 2000, confirmedByUserId = app.Employee.Id
        });
        Assert.Equal(HttpStatusCode.BadRequest, untrusted.StatusCode);

        var stale = await client.PostAsJsonAsync(Url + "/confirm", new ConfirmPayrollRequest(From, To, new string('A', 64)));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("PayrollPreviewChanged", await stale.Content.ReadAsStringAsync());

        var response = await client.PostAsJsonAsync(Url + "/confirm", new ConfirmPayrollRequest(From, To, preview.PreviewHash));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var created = (await response.Content.ReadFromJsonAsync<PayrollSummary>())!;
        Assert.Equal(app.Manager.Id, created.ConfirmedByUserId);
        Assert.Equal(200000m, created.TotalAmount);
        Assert.Equal(From, created.FromDate);
        Assert.Equal(To, created.ToDate);

        var detail = (await client.GetFromJsonAsync<PayrollDetail>(response.Headers.Location))!;
        Assert.Equal("NV001", Assert.Single(detail.Items).EmployeeCodeSnapshot);

        var history = (await client.GetFromJsonAsync<PayrollHistoryPage>(Url + RangeQuery))!;
        Assert.Equal(created.PayrollId, Assert.Single(history.Items).PayrollId);

        // Chạy lại preview cùng kỳ -> ca đã thanh toán bị loại trừ -> không còn ca chưa thanh toán
        var refreshed = (await client.GetFromJsonAsync<PayrollPreviewResponse>(Url + "/preview" + RangeQuery))!;
        Assert.Equal(1, refreshed.ExcludedAlreadyPaidShiftsCount);
        Assert.False(refreshed.CanConfirm);
        Assert.Contains("PayrollNoUnpaidShifts", refreshed.BlockingCodes);

        var duplicate = await client.PostAsJsonAsync(Url + "/confirm", new ConfirmPayrollRequest(From, To, preview.PreviewHash));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task ConfirmRejectsInvalidHashAndBlockersAndValidatesHistoryQueries()
    {
        using var app = new SalaryRatesApiTests.TestApplication();
        using var client = app.CreateClient(app.Manager);
        var badHash = await client.PostAsJsonAsync(Url + "/confirm", new ConfirmPayrollRequest(From, To, "abc"));
        Assert.Equal(HttpStatusCode.BadRequest, badHash.StatusCode);
        var blocked = await client.PostAsJsonAsync(Url + "/confirm", new ConfirmPayrollRequest(From, To, new string('A', 64)));
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains("PayrollHasBlockingWarnings", await blocked.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url + "/" + Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "?pageSize=101")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + "/preview?fromDate=2026-12-01&toDate=2026-12-10")).StatusCode);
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
                new ConfirmPayrollRequest(From, To, new string('A', 64)))).StatusCode);
            Assert.Equal(status, (await client.GetAsync(Url)).StatusCode);
            Assert.Equal(status, (await client.GetAsync(Url + "/" + Guid.NewGuid())).StatusCode);
        }
    }
}
