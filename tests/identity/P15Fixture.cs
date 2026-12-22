using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Identity;

namespace Module.Tests;

/// <summary>
/// Fixture P15 dùng SQLite file thật, DI như production (AddDbContext + module services), mỗi lượt thử
/// một scope/DbContext/connection độc lập. Không dùng EF InMemory.
/// </summary>
internal sealed class P15Fixture : IAsyncDisposable
{
    public string Path { get; } = P11Db.NewPath();
    public P15Time Time { get; } = new(new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc));
    public P15Gate? Gate { get; private set; }
    public Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor? ExtraInterceptor { get; set; }
    public WriteTransactionOptions Options { get; set; } = new();
    public P15LogSink Logs { get; } = new();
    private ServiceProvider? provider;

    public async Task<P15Fixture> StartAsync(P15Gate? gate = null)
    {
        await P11Db.CreateSchemaAsync(Path);
        Gate = gate;
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(Logs));
        services.AddDbContext<BlogDbContext>(options =>
        {
            var builder = options.UseSqlite($"Data Source={Path};Pooling=False;Foreign Keys=True");
            if (gate is not null) builder.AddInterceptors(gate);
            if (ExtraInterceptor is not null) builder.AddInterceptors(ExtraInterceptor);
        });
        services.AddSingleton<TimeProvider>(Time);
        services.AddSingleton(Options);
        services.AddScoped<WriteTransaction>();
        services.AddScoped<AdminAccountService>();
        services.AddScoped<SessionService>();
        provider = services.BuildServiceProvider();
        return this;
    }

    public ServiceProvider Services => provider ?? throw new InvalidOperationException("Fixture chưa StartAsync.");

    /// <summary>Scope giữ service cho một operation; dispose sau khi operation xong.</summary>
    public AsyncServiceScope OperationScope() => Services.CreateAsyncScope();

    public AdminAccountService Service(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<AdminAccountService>();

    public async Task<int> AddUserAsync(string email, int roleId = 1, bool active = true, bool confirmed = true,
        DateTime? deletedAt = null, int version = 1, string displayName = "Thành viên")
    {
        await using var db = P11Db.Open(Path);
        var user = P11Db.NewUser(email, roleId, displayName);
        // Thời gian fixture cố định, khớp TimeProvider của test.
        user.CreatedAt = Time.UtcNow;
        user.UpdatedAt = Time.UtcNow;
        user.IsActive = active;
        user.EmailConfirmed = confirmed;
        user.DeletedAt = deletedAt;
        user.Version = version;
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    public async Task<string> AddSessionAsync(int userId)
    {
        await using var db = P11Db.Open(Path);
        var session = new WebBlog.Api.Models.AuthSession { Id = Guid.NewGuid().ToString("N"), UserId = userId, ExpiresAt = Time.UtcNow.AddHours(1) };
        db.AuthSessions.Add(session);
        await db.SaveChangesAsync();
        return session.Id;
    }

    public async Task<int> AddTokenAsync(int userId, bool used = false, bool revoked = false)
    {
        await using var db = P11Db.Open(Path);
        var token = new WebBlog.Api.Modules.Identity.Models.EmailVerification
        {
            UserId = userId, TokenHash = Guid.NewGuid().ToString("N"), CreatedAt = Time.UtcNow,
            ExpiresAt = Time.UtcNow.AddMinutes(30),
            UsedAt = used ? Time.UtcNow : null, RevokedAt = revoked ? Time.UtcNow : null
        };
        db.EmailVerifications.Add(token);
        await db.SaveChangesAsync();
        return token.Id;
    }

    public async Task<WebBlog.Api.Models.AppUser> ReadUserAsync(int id)
    {
        await using var db = P11Db.Open(Path);
        return await db.Users.AsNoTracking().SingleAsync(u => u.Id == id);
    }

    public async Task<int> SessionCountAsync(int? userId = null)
    {
        await using var db = P11Db.Open(Path);
        return userId is null ? await db.AuthSessions.CountAsync() : await db.AuthSessions.CountAsync(s => s.UserId == userId);
    }

    public async Task<(DateTime? UsedAt, DateTime? RevokedAt)> ReadTokenAsync(int id)
    {
        await using var db = P11Db.Open(Path);
        var token = await db.EmailVerifications.AsNoTracking().SingleAsync(v => v.Id == id);
        return (token.UsedAt, token.RevokedAt);
    }

    public async Task<int> EffectiveAdminCountAsync()
    {
        await using var db = P11Db.Open(Path);
        return await db.Users.CountAsync(u => u.IsActive && u.EmailConfirmed && u.DeletedAt == null
            && db.Roles.Any(r => r.Id == u.RoleId && r.Code == "Admin"));
    }

    public async Task<int> RolesCountAsync()
    {
        await using var db = P11Db.Open(Path);
        return await db.Roles.CountAsync();
    }

    public async Task ExecuteSqlAsync(string sql)
    {
        await using var db = P11Db.Open(Path);
        await db.Database.ExecuteSqlRawAsync(sql);
    }

    public async Task<string> SqliteVersionAsync()
    {
        await using var db = P11Db.Open(Path);
        var rows = await P11Db.QueryAsync(db, "SELECT sqlite_version()");
        return rows[0][0];
    }

    /// <summary>Đo chờ khóa thực tế của một thao tác admin khi writer khác giữ lock (T-A-7).</summary>
    public async Task<(TimeSpan Elapsed, AdminOperationResult Result, int Attempts)> MeasureBusyAsync(
        Func<AdminAccountService, Task<AdminOperationResult>> operation)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await using var scope = OperationScope();
        var result = await operation(Service(scope));
        stopwatch.Stop();
        return (stopwatch.Elapsed, result, Gate?.Opened ?? 0);
    }

    public async ValueTask DisposeAsync()
    {
        if (provider is not null) await provider.DisposeAsync();
        P11Db.Delete(Path);
    }
}

/// <summary>Ghi log trong bộ nhớ để test chờ tất định một dấu hiệu (ví dụ retry BUSY).</summary>
internal sealed class P15LogSink : ILoggerProvider
{
    private readonly object sync = new();
    private readonly List<string> messages = [];
    private TaskCompletionSource? wait;

    public IReadOnlyList<string> Messages { get { lock (sync) return messages.ToList(); } }

    public ILogger CreateLogger(string categoryName) => new Sink(this);

    public void Dispose() { }

    /// <summary>Hoàn tất khi có message chứa <paramref name="fragment"/>.</summary>
    public Task WaitForAsync(string fragment)
    {
        lock (sync)
        {
            if (messages.Any(m => m.Contains(fragment, StringComparison.Ordinal))) return Task.CompletedTask;
            wait ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return wait.Task;
        }
    }

    private void Add(string message)
    {
        lock (sync)
        {
            messages.Add(message);
            if (wait is not null && message.Contains("SQLITE_BUSY", StringComparison.Ordinal)) wait.TrySetResult();
        }
    }

    private sealed class Sink(P15LogSink owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => owner.Add(formatter(state, exception));
    }
}
