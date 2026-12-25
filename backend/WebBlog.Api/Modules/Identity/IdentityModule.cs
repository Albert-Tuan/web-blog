using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Configuration;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Điểm nối của module Identity. Program gọi đúng một lần mỗi hàm Add/Map.
/// F0 chỉ tạo điểm nối, nghiệp vụ tài khoản được bổ sung ở P1–P4.
/// </summary>
public static class IdentityModule
{
    public const string AdminOnlyPolicy = "AdminOnly";

    public static void Add(WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddHttpContextAccessor();
        services.AddSingleton(TimeProvider.System);
        services.Configure<IdentityMailOptions>(builder.Configuration.GetSection("IdentityMail"));
        // Shared contract: TV3 đăng ký SMTP implementation trong ServicesModule; Identity chỉ lấp fallback
        // TryAddSingleton để không ghi đè implementation đã có bất kể thứ tự Add module.
        if (OutboxMailSender.ShouldRegister(builder))
            services.AddSingleton<IMailSender, OutboxMailSender>();
        services.TryAddSingleton<IMailSender, UnconfiguredMailSender>();
        services.AddScoped<ICurrentActor, CurrentActor>();
        // Nơi duy nhất cấp/thu hồi phiên và kiểm phiên cookie mỗi request.
        services.AddScoped<SessionService>();
        services.AddScoped<SessionValidator>();
        services.AddScoped<EmailVerificationService>();
        // Write transaction quản trị (D21) và nghiệp vụ tài khoản; P4 mới nối endpoint.
        services.AddSingleton(new WriteTransactionOptions());
        services.AddScoped<WriteTransaction>();
        services.AddScoped<AdminAccountService>();
        services.AddScoped<AdminWrites>();
        services.AddScoped<IIdentityStats, IdentityStats>();
        services.AddScoped<IAuthorizationHandler, AdminAuthorizationHandler>();
        services.AddAuthorization(options => options.AddPolicy(AdminOnlyPolicy, policy =>
            policy.RequireAuthenticatedUser().AddRequirements(new AdminRequirement())));
    }

    public static void Map(WebApplication app)
    {
        // Các endpoint Identity/Profile do AuthController (route /api/auth và /api/me) phục vụ qua MapControllers.
    }

    /// <summary>Chuẩn hóa dữ liệu dẫn xuất (SearchText) an toàn khi chạy lại. Không đổi quyền hay trạng thái.</summary>
    public static async Task BackfillAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<global::WebBlog.Api.Data.BlogDbContext>();
        await IdentityBackfill.RunAsync(db, ct);
    }

    /// <summary>Tạo Admin đầu tiên bằng CLI (Spec I1); chạy lại không ghi đè mật khẩu hay nâng quyền.</summary>
    public static Task BootstrapAdminAsync(IServiceProvider services, CancellationToken ct) =>
        BootstrapAdmin.RunAsync(services, ct);
}
