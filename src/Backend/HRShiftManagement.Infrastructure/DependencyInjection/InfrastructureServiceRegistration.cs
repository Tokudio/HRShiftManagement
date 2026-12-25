using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Infrastructure.Configurations;
using HRShiftManagement.Infrastructure.Persistence.Context;
using HRShiftManagement.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HRShiftManagement.Infrastructure.DependencyInjection;

public static class InfrastructureServiceRegistration
{
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Configure Entity Framework Core with SQL Server
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(
                configuration.GetConnectionString("DefaultConnection"),
                b => b.MigrationsAssembly(
                    typeof(ApplicationDbContext).Assembly.FullName)));

        // Configure JWT settings
        services.Configure<JwtOptions>(
            configuration.GetSection(JwtOptions.SectionName));

        services.Configure<NotificationOptions>(
            configuration.GetSection(NotificationOptions.SectionName));

        services.AddSingleton(TimeProvider.System);

        // Register Security Services
        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddSingleton<IJwtTokenGenerator, JwtTokenGenerator>();

        // Register Application Services
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IShiftService, ShiftService>();
        services.AddScoped<IShiftAssignmentService, ShiftAssignmentService>();
        services.AddScoped<INotificationService, NotificationService>();

        // US 3.1 - Check-in / Check-out
        services.AddScoped<IAttendanceService, AttendanceService>();

        // US 3.3 - Manager theo doi du lieu cham cong
        services.AddScoped<IManagerAttendanceService, ManagerAttendanceService>();
        // US 5.3 - Theo doi hieu suat nhan vien
        services.AddScoped<IManagerPerformanceService, ManagerPerformanceService>();
        // US 6.1 - Xem bao cao nhan su
        services.AddScoped<IHrReportService, HrReportService>();
        services.AddScoped<ILeaveRequestService, LeaveRequestService>();

        // US 4.2 - Manager duyet hoac tu choi don nghi phep
        services.AddScoped<IManagerLeaveRequestService, ManagerLeaveRequestService>();

        // US 6.4 - Bang tin noi bo
        services.AddScoped<IInternalPostService, InternalPostService>();

        services.AddScoped<IShiftChangeRequestService, ShiftChangeRequestService>();
        services.AddScoped<IManagerShiftChangeRequestService, ManagerShiftChangeRequestService>();
        services.AddScoped<ILeaveRequestLock, SqlServerLeaveRequestLock>();
        services.AddScoped<NotificationPublisher>();
        services.AddScoped<IEmployeeProfileService, EmployeeProfileService>();
        services.AddScoped<IAdminBootstrapService, AdminBootstrapService>();
        services.AddScoped<IUserManagementService, UserManagementService>();
        services.AddScoped<ISalaryRateService, SalaryRateService>();
        services.AddScoped<IPayrollService, PayrollService>();
        services.AddScoped<IAchievementService, AchievementService>();
        services.AddScoped<IEmployeeDashboardService, EmployeeDashboardService>();
        services.AddSingleton<IBadgeImageStore, BadgeImageStore>();
        services.AddSingleton<IMessageAttachmentStore, MessageAttachmentStore>();
        services.AddScoped<IMessagingService, MessagingService>();

        return services;
    }
}
