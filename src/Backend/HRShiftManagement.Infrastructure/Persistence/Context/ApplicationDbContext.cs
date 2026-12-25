
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Persistence.Context;

public class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(
        DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    // ============================================
    // Quan ly tai khoan
    // ============================================

    public DbSet<User> Users => Set<User>();

    public DbSet<RefreshToken> RefreshTokens
        => Set<RefreshToken>();


    // ============================================
    // US 2.1 - Quan ly ca lam viec
    // ============================================

    public DbSet<Shift> Shifts
        => Set<Shift>();


    // ============================================
    // US 2.2 - Phan nhan vien vao ca
    // ============================================

    public DbSet<ShiftAssignment> ShiftAssignments
        => Set<ShiftAssignment>();


    // ============================================
    // US 1.5 & US 1.6 - Quan ly ho so nhan vien
    // ============================================

    public DbSet<EmployeeProfile> EmployeeProfiles
        => Set<EmployeeProfile>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<Attendance> Attendances => Set<Attendance>();

    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();

    public DbSet<ShiftChangeRequest> ShiftChangeRequests => Set<ShiftChangeRequest>();

    public DbSet<EmployeeSalaryRate> EmployeeSalaryRates => Set<EmployeeSalaryRate>();
    public DbSet<Payroll> Payrolls => Set<Payroll>();
    public DbSet<PayrollItem> PayrollItems => Set<PayrollItem>();
    public DbSet<PayrollShiftEntry> PayrollShiftEntries => Set<PayrollShiftEntry>();
    public DbSet<Badge> Badges => Set<Badge>();
    public DbSet<EmployeeBadge> EmployeeBadges => Set<EmployeeBadge>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();


    // ============================================
    // US 6.4 - Bang tin noi bo
    // ============================================

    // Bang luu bai dang noi bo
    public DbSet<InternalPost> InternalPosts
        => Set<InternalPost>();

    // Bang luu luot thich bai dang
    public DbSet<InternalPostLike> InternalPostLikes
        => Set<InternalPostLike>();


    // ============================================
    // Cau hinh cac Entity
    // ============================================

    protected override void OnModelCreating(
        ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Tu dong nap cac Entity Configuration
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(ApplicationDbContext).Assembly,
            type => type != typeof(LeaveRequestConfiguration) && type != typeof(MessageConfiguration)
        );
        modelBuilder.ApplyConfiguration(new LeaveRequestConfiguration(Database.IsSqlServer()));
        modelBuilder.ApplyConfiguration(new MessageConfiguration(Database.IsSqlServer()));
        ShiftChangeRequestConfiguration.Configure(modelBuilder.Entity<ShiftChangeRequest>(), Database.IsSqlServer());
    }
}
