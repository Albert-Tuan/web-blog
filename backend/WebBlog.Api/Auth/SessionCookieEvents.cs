using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using WebBlog.Api.Modules.Identity;

namespace WebBlog.Api.Auth;

/// <summary>
/// Mỗi request có cookie được kiểm phiên với DB. Phiên không hợp lệ hoặc tài khoản đã
/// khóa/xóa mềm bị từ chối principal và cookie bị xóa. Endpoint public vẫn chạy tiếp
/// ở chế độ anonymous; endpoint cần đăng nhập nhận 401 ProblemDetails (session_invalid),
/// không bao giờ redirect HTML.
/// </summary>
public class SessionCookieEvents(SessionValidator validator) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var identity = await validator.ValidateAsync(
            principal?.FindFirstValue("session_id"), principal?.FindFirstValue(ClaimTypes.NameIdentifier),
            context.HttpContext.RequestAborted);

        if (identity is not null)
        {
            // Principal dựng lại từ dữ liệu DB hiện hành (tên, role). Không gia hạn ticket hay hạn phiên.
            context.ReplacePrincipal(SessionValidator.BuildPrincipal(identity,
                context.Principal?.FindFirstValue("reauth") == "password"));
            context.ShouldRenew = false;
            return;
        }

        // Chỉ từ chối, không xóa hàng phiên: một cặp ID không khớp không được phép
        // ảnh hưởng tới phiên của người khác.
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    public override async Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status401Unauthorized,
            Title = "Phiên đăng nhập không hợp lệ hoặc đã hết hạn.",
            Extensions = { ["code"] = "session_invalid" }
        }, options: null, contentType: "application/problem+json", CancellationToken.None);
    }

    public override async Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = "Bạn không có quyền thực hiện thao tác này.",
            Extensions = { ["code"] = "forbidden" }
        }, options: null, contentType: "application/problem+json", CancellationToken.None);
    }
}
