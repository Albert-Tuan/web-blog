using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Services;

namespace Services.Tests;

/// <summary>
/// Dựng đúng đoạn pipeline của ServicesModule (Add → ConfigurePipeline → Map) trên TestServer
/// và SQLite file tạm, để kiểm module độc lập khi Program chưa nối hook.
/// Không mô phỏng nghiệp vụ của module khác; authorization/CORS của Program không thuộc phạm vi này.
/// </summary>
public sealed class ServicesApp : IAsyncLifetime
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"services-tests-{Guid.NewGuid():N}");
    private readonly bool trustedProxy;
    private WebApplication app = null!;

    public ServicesApp(bool trustedProxy = false) => this.trustedProxy = trustedProxy;

    public string Database => Path.Combine(directory, "services.db");
    public string MediaRoot => Path.Combine(directory, "media");
    public IServiceProvider Services => app.Services;
    public HttpClient Client { get; private set; } = null!;
    public string? ObservedScheme { get; private set; }
    public string? ObservedRemoteIp { get; private set; }

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(directory);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing",
            ContentRootPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../backend/WebBlog.Api")),
        });
        builder.WebHost.UseTestServer();
        builder.Configuration["ConnectionStrings:BlogDatabase"] = $"Data Source={Database};Pooling=False";
        builder.Configuration["Storage:MediaRoot"] = MediaRoot;
        builder.Configuration["Storage:KeysRoot"] = Path.Combine(directory, "keys");
        // TestServer đến từ loopback: chỉ tin khi test yêu cầu rõ.
        builder.Configuration["Proxy:TrustedProxies:0"] = trustedProxy ? "127.0.0.1" : "";
        builder.Services.AddDbContext<BlogDbContext>(options => options.UseSqlite($"Data Source={Database};Pooling=False"));
        // Program thật đăng ký các dịch vụ nền này; dựng lại tối thiểu để test đúng đoạn pipeline của Services.
        builder.Services.AddControllers();
        builder.Services.AddProblemDetails();
        builder.Services.AddDistributedMemoryCache();
        builder.Services.AddSession();
        builder.Services.AddAuthorization();
        builder.Services.AddCors(options => options.AddPolicy("Frontend", policy => policy.AllowAnyOrigin()));
        builder.Services.AddRateLimiter(options => { });

        ServicesModule.Add(builder);
        app = builder.Build();
        app.UseContractPipeline();
        // Ghi lại giá trị server thật sự thấy, sau ForwardedHeaders và trước endpoint.
        app.Use(async (context, next) =>
        {
            ObservedScheme = context.Request.Scheme;
            ObservedRemoteIp = context.Connection.RemoteIpAddress?.ToString();
            await next();
        });
        ServicesModule.Map(app);
        await app.StartAsync();
        Client = app.GetTestClient();
    }

    /// <summary>Tạo schema bằng EnsureCreated trong DB test mới (không dùng cho DB thật).</summary>
    public async Task<ServicesApp> CreateSchemaAsync()
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<BlogDbContext>().Database.EnsureCreatedAsync();
        return this;
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await app.DisposeAsync();
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
