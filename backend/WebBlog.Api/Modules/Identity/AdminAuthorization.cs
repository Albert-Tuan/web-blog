using Microsoft.AspNetCore.Authorization;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Identity;

/// <summary>Yêu cầu quyền Admin cho policy AdminOnly.</summary>
public sealed class AdminRequirement : IAuthorizationRequirement;

/// <summary>
/// Chỉ dựa trên Actor đã xác thực. Ở F0 chưa có role trong DB nên chưa ai là Admin;
/// P1 sẽ xác minh role trên tài khoản đang hoạt động.
/// </summary>
public sealed class AdminAuthorizationHandler(ICurrentActor actor) : AuthorizationHandler<AdminRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, AdminRequirement requirement)
    {
        if (actor.Value.IsAdmin) context.Succeed(requirement);
        return Task.CompletedTask;
    }
}
