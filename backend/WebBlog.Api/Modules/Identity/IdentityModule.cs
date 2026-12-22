using Microsoft.AspNetCore.Authorization;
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
        services.AddScoped<ICurrentActor, CurrentActor>();
        // Nơi duy nhất cấp/thu hồi phiên và kiểm phiên cookie mỗi request.
        services.AddScoped<SessionService>();
        services.AddScoped<SessionValidator>();
        // Write transaction quản trị (D21) và nghiệp vụ tài khoản; P4 mới nối endpoint.
        services.AddSingleton(new WriteTransactionOptions());
        services.AddScoped<WriteTransaction>();
        services.AddScoped<AdminAccountService>();
        services.AddScoped<IIdentityStats, IdentityStats>();
        services.AddScoped<IAuthorizationHandler, AdminAuthorizationHandler>();
        services.AddAuthorization(options => options.AddPolicy(AdminOnlyPolicy, policy =>
            policy.RequireAuthenticatedUser().AddRequirements(new AdminRequirement())));
    }

    public static void Map(WebApplication app)
    {
        // F0: chưa có endpoint Identity; các màn tài khoản/quản trị thuộc P2–P4.
    }

    /// <summary>Chuẩn hóa dữ liệu dẫn xuất (SearchText) an toàn khi chạy lại. Không đổi quyền hay trạng thái.</summary>
    public static async Task BackfillAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<global::WebBlog.Api.Data.BlogDbContext>();
        await IdentityBackfill.RunAsync(db, ct);
    }

    /// <summary>Tạo Admin đầu tiên bằng CLI. Chưa cài ở F0 nên phải báo lỗi, không giả thành công.</summary>
    public static Task BootstrapAdminAsync(IServiceProvider services, CancellationToken ct) =>
        throw new NotSupportedException("bootstrap-admin chưa sẵn sàng ở F0; sẽ được cài ở P2.");
}
