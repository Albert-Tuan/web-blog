using System.Security.Claims;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Dựng Actor từ principal đã được SessionValidator xác minh, không bao giờ từ form/cache.
/// Guest là (null, null, false); IsAdmin chỉ đúng khi principal có claim role Admin do validator cấp.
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

            var name = principal.FindFirstValue(ClaimTypes.Name);
            var displayName = SessionValidator.PublicName(id, name);

            // Chỉ claim role đã được validator cấp từ DB (Admin + active + xác nhận email) mới tính.
            return new Actor(id, displayName, principal.IsInRole("Admin"));
        }
    }
}
