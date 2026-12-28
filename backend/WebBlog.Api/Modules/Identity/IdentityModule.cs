using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Authentication.OAuth.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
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
    public const string TemporaryCookieScheme = "WebBlog.External";
    public const string GoogleScheme = "WebBlog.Google";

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
        services.AddScoped<GoogleAccountService>();
        services.AddDataProtection().SetApplicationName("WebBlog");
        services.AddDistributedMemoryCache();
        services.AddSession(options =>
        {
            options.IdleTimeout = TimeSpan.FromMinutes(10);
            options.Cookie.Name = "WebBlog.Proof";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.IsEssential = true;
        });
        services.AddScoped<IIdentityStats, IdentityStats>();
        services.AddScoped<IAuthorizationHandler, AdminAuthorizationHandler>();
        services.AddAuthorization(options => options.AddPolicy(AdminOnlyPolicy, policy =>
            policy.RequireAuthenticatedUser().AddRequirements(new AdminRequirement())));
    }

    public static void AddGoogle(WebApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection(GoogleAuthOptions.SectionName);
        builder.Services.Configure<GoogleAuthOptions>(section);
        // Luôn resolve từ IOptions ở runtime để cấu hình do host/test bổ sung (UseSetting, env)
        // được áp dụng cho cả handler lẫn controller /api/auth/google/config.
        builder.Services.AddSingleton(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<GoogleAuthOptions>>().Value);
        var events = new GoogleProofEvents();
        builder.Services.AddAuthentication().AddGoogle(GoogleScheme, options =>
        {
            // Khi chưa cấu hình Google: không để OAuthOptions.Validate lỗi 500,
            // mọi nỗ lực đăng nhập Google trả 503 google_unconfigured rõ ràng.
            options.SignInScheme = TemporaryCookieScheme;
            options.CallbackPath = "/signin-google";
            options.Events = events;
            options.Scope.Clear();
            options.Scope.Add("openid");
            options.Scope.Add("profile");
            options.Scope.Add("email");
            options.ClaimActions.Add(new JsonKeyClaimAction("email_verified", "boolean", "email_verified"));
        });
        builder.Services.AddOptions<Microsoft.AspNetCore.Authentication.Google.GoogleOptions>(GoogleScheme)
            .Configure<Microsoft.Extensions.Options.IOptions<GoogleAuthOptions>, IWebHostEnvironment, IConfiguration>(
                (options, googleAccessor, environment, configuration) =>
                {
                    var google = configuration.GetSection(GoogleAuthOptions.SectionName).Get<GoogleAuthOptions>()
                        ?? googleAccessor.Value;
                    options.ClientId = string.IsNullOrWhiteSpace(google.ClientId) ? "unconfigured" : google.ClientId;
                    options.ClientSecret = string.IsNullOrWhiteSpace(google.ClientSecret) ? "unconfigured" : google.ClientSecret;
                    // Testing với GoogleAuth:TestAuthority cho phép host test trỏ handler tới OAuth provider giả lập
                    // (không tạo endpoint giả trong production).
                    if (environment.IsEnvironment("Testing"))
                    {
                        var authority = configuration["GoogleAuth__TestAuthority"] ?? configuration["GoogleAuth:TestAuthority"];
                        if (!string.IsNullOrWhiteSpace(authority))
                        {
                            options.AuthorizationEndpoint = authority.TrimEnd('/') + "/authorize";
                            options.TokenEndpoint = authority.TrimEnd('/') + "/token";
                            options.UserInformationEndpoint = authority.TrimEnd('/') + "/userinfo";
                        }
                    }
                });
    }

    public static bool GoogleConfigured(GoogleAuthOptions options) =>
        GoogleAuthConfiguration.IsConfigured(options);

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
