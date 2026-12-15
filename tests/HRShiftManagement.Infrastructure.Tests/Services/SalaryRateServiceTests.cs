using HRShiftManagement.Application.DTOs.Payroll;
using HRShiftManagement.Domain.Entities;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Services;
using HRShiftManagement.Infrastructure.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace HRShiftManagement.Infrastructure.Tests.Services;

public sealed class SalaryRateServiceTests
{
    private static readonly DateTime FixedUtc = new(2026, 11, 15, 3, 0, 0, DateTimeKind.Utc); // 10:00 VN

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    [Fact]
    public async Task CreateAsync_ValidEmployeeAndRate_SucceedsAndPersists()
    {
        await using var fixture = new TestDatabaseFixture();
        await fixture.InitializeAsync();

        var managerId = Guid.NewGuid();
        var employee = CreateUser("Nguyễn Văn A", "a@workmate.vn", UserRole.Employee);
        fixture.Context.Users.Add(employee);
        fixture.Context.EmployeeProfiles.Add(CreateProfile(employee.Id, "NV001", "Nguyễn Văn A", "Kho"));
        await fixture.Context.SaveChangesAsync();

        var service = new SalaryRateService(fixture.Context, new FakeTimeProvider(FixedUtc));

        var result = await service.CreateAsync(
            new CreateSalaryRateRequest
            {
                UserId = employee.Id,
                HourlyRate = 45000m,
                EffectiveYear = 2026,
                EffectiveMonth = 11
            },
            managerId,
            CancellationToken.None);

        Assert.Equal(employee.Id, result.UserId);
        Assert.Equal(45000m, result.HourlyRate);
        Assert.Equal(2026, result.EffectiveYear);
        Assert.Equal(11, result.EffectiveMonth);

        var saved = await fixture.Context.EmployeeSalaryRates.SingleAsync();
        Assert.Equal(45000m, saved.HourlyRate);
        Assert.Equal(managerId.ToString(), saved.CreatedBy);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1000)]
    public async Task CreateAsync_NonPositiveHourlyRate_ThrowsArgumentException(decimal invalidRate)
    {
        await using var fixture = new TestDatabaseFixture();
        await fixture.InitializeAsync();

        var employee = CreateUser("Nguyễn Văn B", "b@workmate.vn", UserRole.Employee);
        fixture.Context.Users.Add(employee);
        await fixture.Context.SaveChangesAsync();

        var service = new SalaryRateService(fixture.Context, new FakeTimeProvider(FixedUtc));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateAsync(
                new CreateSalaryRateRequest
                {
                    UserId = employee.Id,
                    HourlyRate = invalidRate,
                    EffectiveYear = 2026,
                    EffectiveMonth = 11
                },
                Guid.NewGuid(),
                CancellationToken.None));
    }

    [Fact]
    public async Task CreateAsync_NonEmployeeUser_ThrowsArgumentException()
    {
        await using var fixture = new TestDatabaseFixture();
        await fixture.InitializeAsync();

        var manager = CreateUser("Manager A", "manager@workmate.vn", UserRole.Manager);
        fixture.Context.Users.Add(manager);
        await fixture.Context.SaveChangesAsync();

        var service = new SalaryRateService(fixture.Context, new FakeTimeProvider(FixedUtc));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateAsync(
                new CreateSalaryRateRequest
                {
                    UserId = manager.Id,
                    HourlyRate = 60000m,
                    EffectiveYear = 2026,
                    EffectiveMonth = 11
                },
                Guid.NewGuid(),
                CancellationToken.None));
    }

    [Fact]
    public async Task CreateAsync_DuplicateEffectiveMonth_ThrowsInvalidOperationException()
    {
        await using var fixture = new TestDatabaseFixture();
        await fixture.InitializeAsync();

        var employee = CreateUser("Nguyễn Văn C", "c@workmate.vn", UserRole.Employee);
        fixture.Context.Users.Add(employee);
        await fixture.Context.SaveChangesAsync();

        var service = new SalaryRateService(fixture.Context, new FakeTimeProvider(FixedUtc));

        await service.CreateAsync(
            new CreateSalaryRateRequest
            {
                UserId = employee.Id,
                HourlyRate = 40000m,
                EffectiveYear = 2026,
                EffectiveMonth = 11
            },
            Guid.NewGuid(),
            CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAsync(
                new CreateSalaryRateRequest
                {
                    UserId = employee.Id,
                    HourlyRate = 50000m,
                    EffectiveYear = 2026,
                    EffectiveMonth = 11
                },
                Guid.NewGuid(),
                CancellationToken.None));
    }

    [Fact]
    public async Task GetCurrentRatesAsync_ReturnsLatestEffectiveRateAndMarksMissingRate()
    {
        await using var fixture = new TestDatabaseFixture();
        await fixture.InitializeAsync();

        var empWithRates = CreateUser("An", "an@workmate.vn", UserRole.Employee);
        var empNoRate = CreateUser("Bình", "binh@workmate.vn", UserRole.Employee);
        fixture.Context.Users.AddRange(empWithRates, empNoRate);
        fixture.Context.EmployeeProfiles.AddRange(
            CreateProfile(empWithRates.Id, "NV001", "An", "Thu ngân"),
            CreateProfile(empNoRate.Id, "NV002", "Bình", "Kho"));

        fixture.Context.EmployeeSalaryRates.AddRange(
            new EmployeeSalaryRate(empWithRates.Id, 35000m, 2026, 9, "mgr", FixedUtc),
            new EmployeeSalaryRate(empWithRates.Id, 42000m, 2026, 11, "mgr", FixedUtc),
            // Future rate in Dec 2026 must not be returned as current in Nov 2026
            new EmployeeSalaryRate(empWithRates.Id, 50000m, 2026, 12, "mgr", FixedUtc));

        await fixture.Context.SaveChangesAsync();

        var service = new SalaryRateService(fixture.Context, new FakeTimeProvider(FixedUtc));
        var page = await service.GetCurrentRatesAsync(null, 1, 20, CancellationToken.None);

        Assert.Equal(2, page.TotalCount);
        var an = Assert.Single(page.Items, x => x.UserId == empWithRates.Id);
        Assert.True(an.HasRate);
        Assert.Equal(42000m, an.HourlyRate);
        Assert.Equal(2026, an.EffectiveYear);
        Assert.Equal(11, an.EffectiveMonth);

        var binh = Assert.Single(page.Items, x => x.UserId == empNoRate.Id);
        Assert.False(binh.HasRate);
        Assert.Null(binh.HourlyRate);
    }

    [Fact]
    public async Task UpdateAsync_ExistingRate_UpdatesHourlyRate()
    {
        await using var fixture = new TestDatabaseFixture();
        await fixture.InitializeAsync();

        var employee = CreateUser("Cường", "cuong@workmate.vn", UserRole.Employee);
        fixture.Context.Users.Add(employee);
        var rate = new EmployeeSalaryRate(employee.Id, 40000m, 2026, 11, "mgr1", FixedUtc);
        fixture.Context.EmployeeSalaryRates.Add(rate);
        await fixture.Context.SaveChangesAsync();

        var service = new SalaryRateService(fixture.Context, new FakeTimeProvider(FixedUtc.AddDays(1)));
        var manager2 = Guid.NewGuid();
        var updated = await service.UpdateAsync(
            rate.Id,
            new UpdateSalaryRateRequest { HourlyRate = 48000m },
            manager2,
            CancellationToken.None);

        Assert.Equal(48000m, updated.HourlyRate);
        Assert.NotNull(updated.UpdatedAt);
    }

    private static User CreateUser(string fullName, string email, UserRole role) => new()
    {
        Id = Guid.NewGuid(),
        FullName = fullName,
        Email = email,
        PasswordHash = "hashed",
        Role = role,
        Status = UserStatus.Active,
        CreatedAt = FixedUtc
    };

    private static EmployeeProfile CreateProfile(Guid userId, string code, string fullName, string dept) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        EmployeeCode = code,
        FullName = fullName,
        PhoneNumber = "0900000001",
        DateOfBirth = new DateOnly(1998, 1, 1),
        Position = "Nhân viên",
        Department = dept,
        Status = UserStatus.Active,
        CreatedAt = FixedUtc
    };
}

