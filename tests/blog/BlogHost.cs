using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Blog.Services;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Shared;

namespace BlogModule.Tests;

public sealed class MutableTimeProvider(DateTime initialUtc) : TimeProvider
{
    public DateTime UtcNowValue { get; set; } = DateTime.SpecifyKind(initialUtc, DateTimeKind.Utc);
    public override DateTimeOffset GetUtcNow() => new(UtcNowValue, TimeSpan.Zero);
}

public sealed class TestPremiumReader : IPremiumReader
{
    public Func<int, DateTime, CancellationToken, Task<DateTime?>> Handler { get; set; } =
        (userId, _, _) => Task.FromResult<DateTime?>(
            userId == 102 ? new DateTime(2030, 1, 20, 0, 0, 0, DateTimeKind.Utc) : null);

    public int CallCount { get; private set; }

    public void ResetCount() => CallCount = 0;

    public Task<DateTime?> ActiveUntilAsync(int userId, DateTime nowUtc, CancellationToken ct)
    {
        CallCount++;
        return Handler(userId, nowUtc, ct);
    }
}

public sealed class TestActorAccessor : ICurrentActor
{
    public Actor Current { get; set; } = new(null, null, false);
    public Actor Value => Current;
}

public sealed class TestWriteFaultHook : IBlogWriteFaultHook
{
    public Action<int>? OnBeforeTagReinsert { get; set; }
    public void BeforeTagReinsert(int postId) => OnBeforeTagReinsert?.Invoke(postId);
}

/// <summary>
/// Host test thật cho module Blog: ASP.NET Core đầy đủ, SQLite file tạm mới mỗi suite,
/// thư mục MediaRoot riêng, giữ authorization thật, thay IPremiumReader và TimeProvider bằng fixture chuẩn.
/// </summary>
public sealed class BlogHost : WebApplicationFactory<Program>
{
    // Mốc cố định phải sau mọi mốc Premium trong fixture (2027-01-20) để cookie test không hết hạn.
    public static readonly DateTime DefaultUtc = new(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);
    public const string TestPassword = "Blog test passphrase 2026!";

    private readonly string database = Path.Combine(Path.GetTempPath(), $"blog-tests-{Guid.NewGuid():N}.db");
    private readonly string mediaRoot = Path.Combine(Path.GetTempPath(), $"blog-media-{Guid.NewGuid():N}");

    public string DatabasePath => database;
    public string MediaRootPath => mediaRoot;
    public MutableTimeProvider Clock { get; } = new(DefaultUtc);
    public TestPremiumReader PremiumReader { get; } = new();
    public TestWriteFaultHook FaultHook { get; } = new();

    public static string ApiContentRoot => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "../../../../../backend/WebBlog.Api"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseContentRoot(ApiContentRoot);
        builder.UseSetting("ConnectionStrings:BlogDatabase", $"Data Source={database};Pooling=False");
        builder.UseSetting("Storage:MediaRoot", mediaRoot);
        builder.ConfigureServices(services =>
        {
            ReplaceSingleton<TimeProvider>(services, Clock);
            ReplaceScoped<IPremiumReader>(services, _ => PremiumReader);
            ReplaceSingleton<IBlogWriteFaultHook>(services, FaultHook);

            // Hỗ trợ principal test qua header X-Test-User trong suite cần xác thực đồng bộ (B08)
            // mà vẫn giữ cookie/session thật cho các ca kiểm thử đăng nhập.
            services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, TestHeaderAuthHandler>("TestHeader", _ => { });
        });
    }

    private static void ReplaceSingleton<T>(IServiceCollection services, T instance) where T : class
    {
        foreach (var d in services.Where(d => d.ServiceType == typeof(T)).ToList())
            services.Remove(d);
        services.AddSingleton(instance);
    }

    private static void ReplaceScoped<T>(IServiceCollection services, Func<IServiceProvider, T> factory) where T : class
    {
        foreach (var d in services.Where(d => d.ServiceType == typeof(T)).ToList())
            services.Remove(d);
        services.AddScoped(factory);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            if (File.Exists(database)) File.Delete(database);
            if (Directory.Exists(mediaRoot)) Directory.Delete(mediaRoot, recursive: true);
        }
    }

    public BlogHost CreateSchema()
    {
        using var scope = Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<BlogDbContext>().Database.EnsureCreated();
        return this;
    }

    public BlogDbContext OpenDb() => new(new DbContextOptionsBuilder<BlogDbContext>()
        .UseSqlite($"Data Source={database};Pooling=False;Foreign Keys=True").Options);

    public async Task SeedStandardUsersAsync()
    {
        await using var db = OpenDb();
        var hasher = new PasswordHasher<AppUser>();
        var specs = new[]
        {
            (Id: 101, Email: "an@example.test", Name: "An", RoleId: Role.UserId),
            (Id: 102, Email: "binh@example.test", Name: "Bình", RoleId: Role.UserId),
            (Id: 201, Email: "chi@example.test", Name: "Chi", RoleId: Role.AdminId),
            (Id: 202, Email: "dung@example.test", Name: "Dũng", RoleId: Role.AdminId),
        };
        foreach (var s in specs)
        {
            if (await db.Users.AnyAsync(u => u.Id == s.Id)) continue;
            var user = new AppUser
            {
                Id = s.Id,
                Email = s.Email,
                NormalizedEmail = s.Email.ToUpperInvariant(),
                DisplayName = s.Name,
                SearchText = SearchKey.From($"{s.Name} {s.Email}"),
                RoleId = s.RoleId,
                IsActive = true,
                EmailConfirmed = true,
                CreatedAt = DefaultUtc,
                UpdatedAt = DefaultUtc,
                Version = 1,
            };
            user.PasswordHash = hasher.HashPassword(user, TestPassword);
            db.Users.Add(user);
        }
        await db.SaveChangesAsync();
    }

    public HttpClient CreateHttpsClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    public async Task<HttpClient> CreateLoggedInClientAsync(string email, bool adminLogin = false)
    {
        var client = CreateHttpsClient();
        var path = adminLogin ? "/api/auth/admin-login" : "/api/auth/login";
        var resp = await SendCsrfAsync(client, HttpMethod.Post, path, new { email, password = TestPassword });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return client;
    }

    public static async Task<HttpResponseMessage> SendCsrfAsync(HttpClient client, HttpMethod method, string path, object? body = null)
    {
        var csrf = await client.GetFromJsonAsync<Dictionary<string, string>>("/api/auth/csrf");
        var req = new HttpRequestMessage(method, path);
        if (body is not null) req.Content = JsonContent.Create(body);
        req.Headers.Add("X-CSRF-TOKEN", csrf!["token"]);
        return await client.SendAsync(req);
    }

    private sealed class TestHeaderAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-User", out var raw))
                return Task.FromResult(AuthenticateResult.NoResult());

            var parts = raw.ToString().Split('|');
            if (parts.Length < 3) return Task.FromResult(AuthenticateResult.Fail("Invalid X-Test-User"));

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, parts[0]),
                new(ClaimTypes.Name, parts[1]),
                new(ClaimTypes.Role, parts[2]),
            };
            var identity = new ClaimsIdentity(claims, "TestHeader");
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), "TestHeader")));
        }
    }
}
