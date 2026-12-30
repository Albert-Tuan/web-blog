using System.Security.Claims;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Dựng Actor từ principal đã được middleware xác thực, không bao giờ từ form/cache.
/// F0 chưa có schema role/DisplayName nên tên hiển thị là trung tính và quyền là User.
/// </summary>
public sealed class CurrentActor(IHttpContextAccessor accessor) : ICurrentActor
{
    public static readonly Actor Guest = new(null, null, false);

    public Actor Value
    {
        get
        {
            var principal = accessor.HttpContext?.User;
            if (principal?.Identity?.IsAuthenticated != true) return Guest;
            if (!int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return Guest;

            // The legacy Name claim holds the email. Never expose it as an author name.
            var name = principal.FindFirstValue(ClaimTypes.Name);
            var displayName = string.IsNullOrWhiteSpace(name) || name.Contains('@')
                ? $"Thành viên {id}"
                : name;

            // Only a verified role claim counts. Email text is never evidence of Admin.
            return new Actor(id, displayName, principal.IsInRole("Admin"));
        }
    }
}
