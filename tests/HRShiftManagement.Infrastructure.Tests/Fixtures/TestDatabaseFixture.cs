
using HRShiftManagement.Infrastructure.Configurations;
using HRShiftManagement.Infrastructure.Persistence.Context;
using HRShiftManagement.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace HRShiftManagement.Infrastructure.Tests.Fixtures;

public sealed class TestDatabaseFixture : IAsyncDisposable
{
    private readonly SqliteConnection _connection;

    public ApplicationDbContext Context { get; }

    public TestDatabaseFixture(params IInterceptor[] interceptors)
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(interceptors)
            .Options;

        Context = new ApplicationDbContext(options);

        // Database initialization will be performed
        // through InitializeAsync().
    }

    public async Task InitializeAsync()
    {
        await Context.Database.EnsureCreatedAsync();
    }

    public NotificationPublisher CreateNotificationPublisher(TimeProvider? timeProvider = null, bool enabled = true) =>
        new(Context, Options.Create(new NotificationOptions { Enabled = enabled }), timeProvider ?? TimeProvider.System);

    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
