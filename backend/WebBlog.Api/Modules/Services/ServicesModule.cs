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
/// Gồm health (S0), liên hệ (S1), Premium và dashboard (S2), thanh toán (S3–S4), gửi mail.
/// </summary>
public static class ServicesModule
{
    public const string HealthLivePath = "/api/health/live";
    public const string HealthReadyPath = "/api/health/ready";

    public const string ContactsRateLimit = "contacts";
    public const string PaymentsRateLimit = "payments";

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

        services.AddScoped<IPremiumReader, PremiumReader>();
        services.AddScoped<ServicesReadiness>();

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ContactService>();
        services.AddScoped<DashboardService>();

        services.Configure<VnpayOptions>(configuration.GetSection(VnpayOptions.SectionName));
        services.AddSingleton<IPaymentGateway, VnpayGateway>();
        services.AddScoped<PaymentService>();

        // Có Mail__Host thì gửi mail thật; chưa có thì giữ bản của Identity báo "chưa sẵn sàng".
        services.Configure<MailOptions>(configuration.GetSection(MailOptions.SectionName));
        if (!string.IsNullOrWhiteSpace(configuration["Mail:Host"]))
            services.Replace(ServiceDescriptor.Singleton<IMailSender, SmtpMailSender>());

        // Giới hạn số lần gửi mỗi phút theo IP để chống spam.
        services.AddRateLimiter(options =>
        {
            options.AddPolicy(ContactsRateLimit, context => PerMinute(context, configuration.GetValue("Contacts:RequestsPerMinute", 5)));
            options.AddPolicy(PaymentsRateLimit, context => PerMinute(context, configuration.GetValue("Payment:RequestsPerMinute", 10)));
        });
    }

    private static RateLimitPartition<string> PerMinute(HttpContext context, int limit) =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });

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
