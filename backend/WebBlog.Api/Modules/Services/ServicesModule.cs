using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Services;

/// <summary>
/// Điểm nối của module Services. Program gọi Add trước Build,
/// ConfigurePipeline ngay sau Build (trước HTTPS redirection) và Map sau middleware.
/// Đã có health (S0) và liên hệ (S1); premium/thanh toán thuộc S2–S4.
/// </summary>
public static class ServicesModule
{
    public const string HealthLivePath = "/api/health/live";
    public const string HealthReadyPath = "/api/health/ready";

    public const string ContactsRateLimit = "contacts";

    private const string ForwardedHeadersConfig =
        "Proxy:TrustedProxies không rỗng nhưng không địa chỉ nào hợp lệ; cấu hình bị bỏ qua.";

    public static void Add(WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var configuration = builder.Configuration;

        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.Configure<ProxyOptions>(configuration.GetSection(ProxyOptions.SectionName));

        // Khóa DataProtection nằm trên volume bền vững khi có Storage__KeysRoot.
        var keysRoot = configuration[$"{StorageOptions.SectionName}:{nameof(StorageOptions.KeysRoot)}"];
        var dataProtection = services.AddDataProtection().SetApplicationName("WebBlog");
        if (!string.IsNullOrWhiteSpace(keysRoot))
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysRoot));

        // F0: chưa có bảng đơn/kỳ. S2 thay bằng reader thật, giữ nguyên chữ ký IPremiumReader.
        services.AddScoped<IPremiumReader, PremiumReaderF0>();
        services.AddScoped<ServicesReadiness>();

        // S1: liên hệ. Giới hạn số lần gửi mỗi phút theo IP để chống spam form.
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ContactService>();
        services.AddRateLimiter(options => options.AddPolicy(ContactsRateLimit, context =>
            RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = configuration.GetValue("Contacts:RequestsPerMinute", 5),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                })));
    }

    /// <summary>
    /// Proxy tin cậy và khôi phục scheme HTTPS trước khi UseHttpsRedirection chạy.
    /// Chỉ tin X-Forwarded-* khi request đến từ địa chỉ trong Proxy:TrustedProxies.
    /// </summary>
    public static void ConfigurePipeline(WebApplication app)
    {
        var proxy = app.Services.GetRequiredService<IOptions<ProxyOptions>>().Value;
        var trusted = ParseProxies(proxy.TrustedProxies);
        if (proxy.TrustedProxies.Length > 0 && trusted.Count == 0)
            app.Logger.LogWarning(ForwardedHeadersConfig);
        if (trusted.Count == 0) return;

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = proxy.ForwardLimit,
        };
        // KnownProxies/KnownNetworks đã có mặc định loopback; bổ sung proxy cấu hình và bỏ mặc định nếu không cần.
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var address in trusted) options.KnownProxies.Add(address);
        app.UseForwardedHeaders(options);
    }

    public static void Map(WebApplication app)
    {
        app.MapGet(HealthLivePath, () => Results.Ok(new { status = "live" }));

        app.MapGet(HealthReadyPath, async (ServicesReadiness readiness, CancellationToken ct) =>
        {
            var report = await readiness.ReportAsync(ct);
            return report.Ready
                ? Results.Ok(new { status = "ready", checks = report.Checks })
                : Results.Json(new { status = "unavailable", checks = report.Checks },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
        });
    }

    /// <summary>
    /// Backfill dữ liệu dẫn xuất của Services. F0 chưa có bảng/cột cần chuẩn hóa nên là no-op;
    /// khi cài (SearchText cho Contacts...) phải chạy lại an toàn.
    /// </summary>
    public static Task BackfillAsync(IServiceProvider services, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Đọc danh sách IP; bỏ giá trị không hợp lệ thay vì làm sập khởi động.</summary>
    internal static IReadOnlyList<IPAddress> ParseProxies(IEnumerable<string> values) =>
        values.Select(value => IPAddress.TryParse(value.Trim(), out var address) ? address : null)
            .OfType<IPAddress>()
            .ToList();
}
