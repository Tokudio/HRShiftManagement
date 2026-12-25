using System.Net;
using System.Net.Http.Json;
using HRShiftManagement.API.Tests.Payroll;
using HRShiftManagement.Application.DTOs.EmployeeDashboard;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.Extensions.DependencyInjection;

namespace HRShiftManagement.API.Tests.EmployeeDashboard;

public sealed class EmployeeDashboardApiTests
{
    private const string Endpoint = "/api/employee/dashboard";

    [Fact]
    public async Task EndpointEnforcesEmployeeRoleAndRejectsUnauthenticatedOrNonEmployeeUsers()
    {
        using var app = new SalaryRatesApiTests.TestApplication();
        var lockedEmployee = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Nhân Viên Bị Khóa",
            Email = "locked-emp@example.test",
            PasswordHash = "TestOnly",
            Role = UserRole.Employee,
            Status = UserStatus.Locked
        };
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Users.Add(lockedEmployee);
            await db.SaveChangesAsync();
        }

        foreach (var (user, expectedStatus) in new[]
        {
            (null, HttpStatusCode.Unauthorized),
            (lockedEmployee, HttpStatusCode.Unauthorized),
            (app.Manager, HttpStatusCode.Forbidden),
            (app.Admin, HttpStatusCode.Forbidden)
        })
        {
            using var client = app.CreateClient(user);
            var response = await client.GetAsync(Endpoint);
            Assert.Equal(expectedStatus, response.StatusCode);
        }
    }

    [Fact]
    public async Task EmployeeGetsOwnDashboardAndIgnoresArbitraryUserIdQueryParam()
    {
        using var app = new SalaryRatesApiTests.TestApplication();

        // Tạo thêm nhân viên B với thông báo riêng
        var otherEmployee = new User
        {
            Id = Guid.NewGuid(),
            FullName = "Nhân Viên Khác",
            Email = "other-employee@example.test",
            PasswordHash = "TestOnly",
            Role = UserRole.Employee,
            Status = UserStatus.Active
        };

        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Users.Add(otherEmployee);
            db.Notifications.Add(new Notification
            {
                Id = Guid.NewGuid(),
                UserId = otherEmployee.Id,
                Title = "Thông báo mật của nhân viên B",
                Message = "Không được lộ sang nhân viên A",
                Type = NotificationType.ShiftAssigned,
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        // Gọi API với token của app.Employee nhưng cố tình truyền query userId của otherEmployee
        using var employeeClient = app.CreateClient(app.Employee);
        var response = await employeeClient.GetAsync($"{Endpoint}?userId={otherEmployee.Id}&employeeId={otherEmployee.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);

        var body = await response.Content.ReadFromJsonAsync<EmployeeDashboardResponse>();
        Assert.NotNull(body);
        Assert.Equal(app.Employee.Id, body.Profile.UserId);
        Assert.Equal(app.Employee.Email, body.Profile.Email);
        Assert.False(body.Profile.HasEmployeeProfile);
        Assert.Equal(0, body.RelatedInfo.UnreadNotificationsCount);
        Assert.Empty(body.RelatedInfo.RecentNotifications);
    }
}
