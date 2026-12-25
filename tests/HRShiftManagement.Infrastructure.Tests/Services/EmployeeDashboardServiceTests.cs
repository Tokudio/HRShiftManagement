using HRShiftManagement.Application.Interfaces;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Tests.Fixtures;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class EmployeeDashboardServiceTests
{
    // 2026-12-15 10:00 giờ VN = 2026-12-15 03:00 UTC
    private static readonly DateTime NowUtc = new(2026, 12, 15, 3, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly TodayVn = new(2026, 12, 15);

    [Fact]
    public async Task GetDashboardAggregatesAllEmployeeDataAndIsolatesFromOtherEmployees()
    {
        await using var fixture = new TestDatabaseFixture();
        await fixture.InitializeAsync();
        var db = fixture.Context;

        var empA = NewUser("Nguyễn Văn A", "a@workmate.test", UserRole.Employee);
        var empB = NewUser("Trần Thị B", "b@workmate.test", UserRole.Employee);
        var manager = NewUser("Lê Quản Lý", "manager@workmate.test", UserRole.Manager);
        db.Users.AddRange(empA, empB, manager);

        db.EmployeeProfiles.AddRange(
            new EmployeeProfile
            {
                Id = Guid.NewGuid(), UserId = empA.Id, EmployeeCode = "NV001", FullName = "Nguyễn Văn A",
                PhoneNumber = "0901111111", DateOfBirth = new DateOnly(1998, 5, 1),
                Position = "Nhân viên vận hành", Department = "Vận hành"
            },
            new EmployeeProfile
            {
                Id = Guid.NewGuid(), UserId = empB.Id, EmployeeCode = "NV002", FullName = "Trần Thị B",
                PhoneNumber = "0902222222", DateOfBirth = new DateOnly(1999, 6, 1),
                Position = "Thu ngân", Department = "Kinh doanh"
            });

        // --- Dữ liệu chấm công tháng 12 cho empA (đủ 6 trạng thái mới + ca hôm nay + 6 ca sắp tới) ---
        // 1. Valid (02/12): 08:00-16:00 VN -> 8.0h (480 phút)
        var sValid = AddShift(db, empA.Id, new DateOnly(2026, 12, 2), "Ca sáng 02", 8, 16);
        AddCompletedAttendance(db, sValid, Utc(new DateOnly(2026, 12, 2), 1, 0), Utc(new DateOnly(2026, 12, 2), 9, 0));

        // 2. ManualAdjusted (03/12): 08:00-16:00 VN, đi muộn 15p -> không trừ -> 8.0h (480 phút)
        var sManual = AddShift(db, empA.Id, new DateOnly(2026, 12, 3), "Ca sáng 03", 8, 16);
        var attManual = Attendance.CreateForAdjustment(sManual, Utc(new DateOnly(2026, 12, 3), 1, 0), Utc(new DateOnly(2026, 12, 3), 9, 0), manager.Id, NowUtc);
        attManual.ApplyManualAdjustment(Utc(new DateOnly(2026, 12, 3), 1, 15), Utc(new DateOnly(2026, 12, 3), 9, 0), "Quên bấm check-in", manager.Id, NowUtc);
        db.Attendances.Add(attManual);

        // 3. MissingCheckInOut (04/12): quá giờ ca, chưa có chấm công và không có phép
        AddShift(db, empA.Id, new DateOnly(2026, 12, 4), "Ca sáng 04", 8, 16);

        // 4. ExcusedAbsence (05/12): vắng có phép không hưởng lương
        var sExcused = AddShift(db, empA.Id, new DateOnly(2026, 12, 5), "Ca sáng 05", 8, 16);
        var attExcused = Attendance.CreateForAdjustment(sExcused, Utc(new DateOnly(2026, 12, 5), 1, 0), Utc(new DateOnly(2026, 12, 5), 9, 0), manager.Id, NowUtc);
        attExcused.ApplyStatusAdjustment(AttendanceAdjustmentStatus.ExcusedAbsence, false, "Nghỉ việc gia đình", manager.Id, NowUtc);
        db.Attendances.Add(attExcused);

        // 5. UnexcusedAbsence (06/12)
        var sUnexcused = AddShift(db, empA.Id, new DateOnly(2026, 12, 6), "Ca sáng 06", 8, 16);
        var attUnexcused = Attendance.CreateForAdjustment(sUnexcused, Utc(new DateOnly(2026, 12, 6), 1, 0), Utc(new DateOnly(2026, 12, 6), 9, 0), manager.Id, NowUtc);
        attUnexcused.ApplyStatusAdjustment(AttendanceAdjustmentStatus.UnexcusedAbsence, false, "Nghỉ không báo", manager.Id, NowUtc);
        db.Attendances.Add(attUnexcused);

        // 6. Cancelled (07/12)
        var sCancelled = AddShift(db, empA.Id, new DateOnly(2026, 12, 7), "Ca sáng 07", 8, 16);
        var attCancelled = Attendance.CreateForAdjustment(sCancelled, Utc(new DateOnly(2026, 12, 7), 1, 0), Utc(new DateOnly(2026, 12, 7), 9, 0), manager.Id, NowUtc);
        attCancelled.ApplyStatusAdjustment(AttendanceAdjustmentStatus.Cancelled, false, "Bảo trì cửa hàng", manager.Id, NowUtc);
        db.Attendances.Add(attCancelled);

        // 7. Ca hôm nay (15/12): Ca sáng đang trong ca (đã check-in 08:05 VN = 01:05 UTC) & Ca tối chưa check-in
        var sTodayMorning = AddShift(db, empA.Id, TodayVn, "Ca sáng hôm nay", 8, 12);
        var attTodayMorning = new Attendance(sTodayMorning, Utc(TodayVn, 1, 0), Utc(TodayVn, 5, 0), Utc(TodayVn, 1, 5));
        db.Attendances.Add(attTodayMorning);
        var sTodayEvening = AddShift(db, empA.Id, TodayVn, "Ca tối hôm nay", 18, 22);

        // 8. 6 ca sắp tới (16/12 -> 21/12) -> chỉ lấy tối đa 5 ca gần nhất
        for (var d = 16; d <= 21; d++)
            AddShift(db, empA.Id, new DateOnly(2026, 12, d), $"Ca sắp tới {d}", 8, 16);

        // --- Dữ liệu của empB (tuyệt đối không được lọt vào dashboard empA) ---
        var sEmpB = AddShift(db, empB.Id, TodayVn, "Ca riêng của B", 8, 16);
        AddCompletedAttendance(db, sEmpB, Utc(TodayVn, 1, 0), Utc(TodayVn, 5, 0));

        // --- Đơn nghỉ phép & đổi ca ---
        var leavePending = new LeaveRequest(empA.Id, Utc(new DateOnly(2026, 12, 22), 1, 0), Utc(new DateOnly(2026, 12, 22), 9, 0), "Việc riêng", NowUtc.AddHours(-1));
        var leaveRejected = new LeaveRequest(empA.Id, Utc(new DateOnly(2026, 12, 23), 1, 0), Utc(new DateOnly(2026, 12, 23), 9, 0), "Nghỉ thêm", NowUtc.AddHours(-3));
        leaveRejected.Reject(manager.Id, "Thiếu nhân sự thay thế", NowUtc.AddHours(-2));
        var leaveEmpB = new LeaveRequest(empB.Id, Utc(new DateOnly(2026, 12, 22), 1, 0), Utc(new DateOnly(2026, 12, 22), 9, 0), "Đơn của B", NowUtc);
        db.LeaveRequests.AddRange(leavePending, leaveRejected, leaveEmpB);

        var scApproved = new ShiftChangeRequest(sTodayEvening, Utc(TodayVn, 11, 0), Utc(TodayVn, 15, 0), "Xin đổi sang ca sáng", NowUtc.AddMinutes(-30));
        scApproved.Approve(manager.Id, NowUtc.AddMinutes(-10));
        var scEmpB = new ShiftChangeRequest(sEmpB, Utc(TodayVn, 1, 0), Utc(TodayVn, 9, 0), "Đổi ca của B", NowUtc);
        db.ShiftChangeRequests.AddRange(scApproved, scEmpB);

        // --- Thông báo ---
        db.Notifications.AddRange(
            new Notification { Id = Guid.NewGuid(), UserId = empA.Id, Title = "TB 1 chưa đọc", Message = "Nội dung 1", Type = NotificationType.ShiftAssigned, IsRead = false, CreatedAt = NowUtc.AddMinutes(-5) },
            new Notification { Id = Guid.NewGuid(), UserId = empA.Id, Title = "TB 2 đã đọc", Message = "Nội dung 2", Type = NotificationType.ShiftUpdated, IsRead = true, ReadAt = NowUtc.AddMinutes(-10), CreatedAt = NowUtc.AddMinutes(-15) },
            new Notification { Id = Guid.NewGuid(), UserId = empB.Id, Title = "TB riêng của B", Message = "Bí mật B", Type = NotificationType.ShiftAssigned, IsRead = false, CreatedAt = NowUtc });

        // --- Huy hiệu & bảng xếp hạng (empB 200đ, empA 150đ -> empA hạng #2) ---
        var badge1 = new Badge { Id = Guid.NewGuid(), Name = "Chuyên cần", Description = "Đi làm đúng giờ", ImagePath = "/b1.png", RewardPoints = 150, IsActive = true, CreatedAt = NowUtc };
        var badge2 = new Badge { Id = Guid.NewGuid(), Name = "Xuất sắc", Description = "Hoàn thành vượt mức", ImagePath = "/b2.png", RewardPoints = 200, IsActive = true, CreatedAt = NowUtc };
        db.Badges.AddRange(badge1, badge2);
        db.EmployeeBadges.AddRange(
            new EmployeeBadge { Id = Guid.NewGuid(), UserId = empA.Id, BadgeId = badge1.Id, BadgeNameSnapshot = badge1.Name, BadgeDescriptionSnapshot = badge1.Description, BadgeImageSnapshot = badge1.ImagePath, AwardedPoints = 150, AwardedAtUtc = NowUtc.AddDays(-1), AwardedByUserId = manager.Id, CreatedAt = NowUtc.AddDays(-1) },
            new EmployeeBadge { Id = Guid.NewGuid(), UserId = empB.Id, BadgeId = badge2.Id, BadgeNameSnapshot = badge2.Name, BadgeDescriptionSnapshot = badge2.Description, BadgeImageSnapshot = badge2.ImagePath, AwardedPoints = 200, AwardedAtUtc = NowUtc.AddDays(-1), AwardedByUserId = manager.Id, CreatedAt = NowUtc.AddDays(-1) });

        // --- Tin tức nội bộ (4 bài -> lấy 3 bài mới nhất) ---
        for (var i = 1; i <= 4; i++)
            db.InternalPosts.Add(new InternalPost(manager.Id, $"Tin nội bộ #{i}", $"Nội dung bài viết số {i}", null, NowUtc.AddHours(-5 + i)));

        await db.SaveChangesAsync();

        var service = CreateService(db, NowUtc);
        var result = await service.GetDashboardAsync(empA.Id, default);

        Assert.NotNull(result);
        Assert.Equal(TodayVn, result.Today);

        // 1. Profile
        Assert.Equal(empA.Id, result.Profile.UserId);
        Assert.Equal("NV001", result.Profile.EmployeeCode);
        Assert.Equal("Vận hành", result.Profile.Department);
        Assert.True(result.Profile.HasEmployeeProfile);

        // 2. Ca hôm nay (2 ca của A, không có ca của B)
        Assert.Equal(2, result.TodayShifts.Count);
        Assert.Equal("Ca sáng hôm nay", result.TodayShifts[0].ShiftName);
        Assert.Equal("InProgress", result.TodayShifts[0].AttendanceStatusCode);
        Assert.Equal("Đang trong ca", result.TodayShifts[0].AttendanceStatusLabel);
        Assert.Equal("Ca tối hôm nay", result.TodayShifts[1].ShiftName);
        Assert.Equal("NotCheckedIn", result.TodayShifts[1].AttendanceStatusCode);

        // 3. Ca sắp tới (tối đa 5 ca gần nhất: 16/12 -> 20/12)
        Assert.Equal(5, result.UpcomingShifts.Count);
        Assert.Equal(new DateOnly(2026, 12, 16), result.UpcomingShifts[0].WorkDate);
        Assert.Equal(new DateOnly(2026, 12, 20), result.UpcomingShifts[4].WorkDate);

        // 4. Tổng hợp chấm công tháng 12
        var att = result.AttendanceSummary;
        Assert.Equal(2026, att.Year);
        Assert.Equal(12, att.Month);
        Assert.Equal(14, att.TotalAssignedShifts);
        Assert.Equal(2, att.CompletedShifts);
        Assert.Equal(1, att.ValidShifts);
        Assert.Equal(1, att.ManualAdjustedShifts);
        Assert.Equal(1, att.MissingCheckInOutShifts);
        Assert.Equal(1, att.ExcusedAbsenceShifts);
        Assert.Equal(1, att.UnexcusedAbsenceShifts);
        Assert.Equal(1, att.CancelledShifts);
        Assert.Equal(960L, att.TotalValidWorkingMinutes);
        Assert.Equal(16.0m, att.TotalRoundedHours);

        // 5. Đơn từ (không dính đơn của B)
        Assert.Equal(1, result.RequestsSummary.LeaveRequests.Pending);
        Assert.Equal(1, result.RequestsSummary.LeaveRequests.Rejected);
        Assert.Equal(1, result.RequestsSummary.ShiftChangeRequests.Approved);
        Assert.Equal(1, result.RequestsSummary.TotalPendingRequests);
        Assert.Equal(1, result.RequestsSummary.TotalApprovedRequests);
        Assert.Equal(3, result.RequestsSummary.RecentRequests.Count);
        Assert.DoesNotContain(result.RequestsSummary.RecentRequests, r => r.Reason.Contains("của B"));
        Assert.Contains(result.RequestsSummary.RecentRequests, r => r.RejectionReason == "Thiếu nhân sự thay thế");

        // 6. Thông báo, thành tích & tin nội bộ
        Assert.Equal(1, result.RelatedInfo.UnreadNotificationsCount);
        Assert.Equal(2, result.RelatedInfo.RecentNotifications.Count);
        Assert.DoesNotContain(result.RelatedInfo.RecentNotifications, n => n.Title.Contains("của B"));

        Assert.Equal(150L, result.RelatedInfo.Achievement.TotalPoints);
        Assert.Equal(1, result.RelatedInfo.Achievement.BadgeCount);
        Assert.Equal(2, result.RelatedInfo.Achievement.CurrentRank);
        Assert.Equal("Chuyên cần", result.RelatedInfo.Achievement.LatestBadgeName);

        Assert.Equal(3, result.RelatedInfo.RecentInternalPosts.Count);
        Assert.Equal("Tin nội bộ #4", result.RelatedInfo.RecentInternalPosts[0].Title);
    }

    [Fact]
    public async Task GetDashboardHandlesBrandNewEmployeeWithoutProfileOrActivitySafely()
    {
        await using var fixture = new TestDatabaseFixture();
        await fixture.InitializeAsync();
        var db = fixture.Context;

        var freshEmployee = NewUser("Nhân Viên Mới", "new@workmate.test", UserRole.Employee);
        db.Users.Add(freshEmployee);
        await db.SaveChangesAsync();

        var service = CreateService(db, NowUtc);
        var result = await service.GetDashboardAsync(freshEmployee.Id, default);

        Assert.NotNull(result);
        Assert.Equal("Nhân Viên Mới", result.Profile.FullName);
        Assert.False(result.Profile.HasEmployeeProfile);
        Assert.Null(result.Profile.EmployeeCode);
        Assert.Empty(result.TodayShifts);
        Assert.Empty(result.UpcomingShifts);
        Assert.Equal(0, result.AttendanceSummary.TotalAssignedShifts);
        Assert.Equal(0, result.RequestsSummary.TotalPendingRequests);
        Assert.Empty(result.RequestsSummary.RecentRequests);
        Assert.Equal(0, result.RelatedInfo.UnreadNotificationsCount);
        Assert.Equal(0L, result.RelatedInfo.Achievement.TotalPoints);
        Assert.Null(result.RelatedInfo.Achievement.CurrentRank);
        Assert.Empty(result.RelatedInfo.RecentInternalPosts);
    }

    private static EmployeeDashboardService CreateService(
        HRShiftManagement.Infrastructure.Persistence.Context.ApplicationDbContext db,
        DateTime nowUtc)
    {
        var clock = new FixedClock(nowUtc);
        var achievement = new AchievementService(db, clock, new StubBadgeStore());
        return new EmployeeDashboardService(db, achievement, clock);
    }

    private static User NewUser(string fullName, string email, UserRole role) => new()
    {
        Id = Guid.NewGuid(), FullName = fullName, Email = email, Role = role,
        Status = UserStatus.Active, PasswordHash = "fixture"
    };

    private static ShiftAssignment AddShift(
        HRShiftManagement.Infrastructure.Persistence.Context.ApplicationDbContext db,
        Guid employeeId,
        DateOnly workDate,
        string name,
        int startHour,
        int endHour)
    {
        var shift = new Shift
        {
            Id = Guid.NewGuid(), Name = name, StartTime = new TimeOnly(startHour, 0),
            EndTime = new TimeOnly(endHour, 0), MinEmployees = 1, MaxEmployees = 5
        };
        var assignment = new ShiftAssignment
        {
            Id = Guid.NewGuid(), Shift = shift, EmployeeId = employeeId, WorkDate = workDate
        };
        db.ShiftAssignments.Add(assignment);
        return assignment;
    }

    private static void AddCompletedAttendance(
        HRShiftManagement.Infrastructure.Persistence.Context.ApplicationDbContext db,
        ShiftAssignment assignment,
        DateTime checkInUtc,
        DateTime checkOutUtc)
    {
        var startUtc = assignment.WorkDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
            .Add(assignment.Shift.StartTime.ToTimeSpan()).AddHours(-7);
        var endUtc = assignment.WorkDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
            .Add(assignment.Shift.EndTime.ToTimeSpan()).AddHours(-7);
        var record = new Attendance(assignment, startUtc, endUtc, checkInUtc);
        db.Attendances.Add(record);
        db.Entry(record).Property(a => a.CheckedOutAtUtc).CurrentValue = checkOutUtc;
        db.Entry(record).Property(a => a.ActualWorkingMinutes).CurrentValue =
            (int)((checkOutUtc - checkInUtc).Ticks / TimeSpan.TicksPerMinute);
    }

    private static DateTime Utc(DateOnly date, int hour, int minute) =>
        date.ToDateTime(new TimeOnly(hour, minute), DateTimeKind.Utc);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StubBadgeStore : IBadgeImageStore
    {
        public bool Exists(string imagePath) => true;
        public (Stream Stream, string ContentType)? Open(string imagePath) => null;
        public Task<string> SaveAsync(Stream stream, CancellationToken ct) => Task.FromResult("/stub.png");
    }
}

