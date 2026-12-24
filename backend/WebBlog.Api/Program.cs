using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Auth;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Blog;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Modules.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers(options => options.Filters.Add<ValidateCsrfFilter>());
builder.Services.AddProblemDetails();
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddSingleton<DummyPasswordHash>();
builder.Services.AddScoped<SessionCookieEvents>();
var cookieSecurity = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "WebBlog.Csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = cookieSecurity;
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "WebBlog.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = cookieSecurity;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = false;
    options.EventsType = typeof(SessionCookieEvents);
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue("Auth:RequestsPerMinute", 30),
            Window = TimeSpan.FromMinutes(1), QueueLimit = 0
        }));
});

// Resolve relative SQLite paths against the API directory, including when EF CLI runs.
var connection = new SqliteConnectionStringBuilder(
    builder.Configuration.GetConnectionString("BlogDatabase")
    ?? throw new InvalidOperationException("Missing ConnectionStrings:BlogDatabase."));
if (connection.DataSource != ":memory:" && !Path.IsPathRooted(connection.DataSource))
    connection.DataSource = Path.Combine(builder.Environment.ContentRootPath, connection.DataSource);
builder.Services.AddDbContext<BlogDbContext>(options => options.UseSqlite(connection.ToString()));

var origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddPolicy("Frontend", policy =>
    policy.WithOrigins(origins).WithMethods("GET", "POST", "PUT", "DELETE").AllowAnyHeader().AllowCredentials()));

// Module hooks: mỗi module đăng ký dịch vụ của mình đúng một lần (không lặp authorization/CORS ở trên).
IdentityModule.Add(builder);
BlogModule.Add(builder);
ServicesModule.Add(builder);

var app = builder.Build();
// Thứ tự pipeline dùng chung do TV3 giữ trong ServicesPipeline (một lời gọi, không lặp middleware).
app.UseContractPipeline();
IdentityModule.Map(app);
BlogModule.Map(app);
ServicesModule.Map(app);

// CLI --task chạy một tác vụ rồi thoát, không khởi động web server.
var taskIndex = args.ToList().FindIndex(arg => arg == "--task");
if (taskIndex >= 0) return await RunTaskAsync(app, taskIndex + 1 < args.Length ? args[taskIndex + 1] : null);
app.Run();
return 0;

static async Task<int> RunTaskAsync(WebApplication app, string? task)
{
    await using var scope = app.Services.CreateAsyncScope();
    var services = scope.ServiceProvider;
    try
    {
        switch (task)
        {
            case "migrate":
                await services.GetRequiredService<BlogDbContext>().Database.MigrateAsync();
                break;
            case "ensure-created":
                if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
                    throw new InvalidOperationException("ensure-created chỉ dùng cho test.");
                await services.GetRequiredService<BlogDbContext>().Database.EnsureCreatedAsync();
                break;
            case "backfill":
                await IdentityModule.BackfillAsync(services, CancellationToken.None);
                await BlogModule.BackfillAsync(services, CancellationToken.None);
                await ServicesModule.BackfillAsync(services, CancellationToken.None);
                break;
            case "bootstrap-admin":
                await IdentityModule.BootstrapAdminAsync(services, CancellationToken.None);
                break;
            default:
                await Console.Error.WriteLineAsync($"Unknown task '{task}'. Supported: migrate, backfill, bootstrap-admin, ensure-created.");
                return 2;
        }
        return 0;
    }
    catch (Exception error)
    {
        await Console.Error.WriteLineAsync($"Task '{task}' failed: {error.Message}");
        return 1;
    }
}

public partial class Program { }
