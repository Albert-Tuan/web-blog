using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace Module.Tests;

public sealed class IdentityModuleTests(IdentityHost host) : IClassFixture<IdentityHost>
{
    private readonly IdentityHost host = host.CreateSchema();

    [Fact]
    public void Guest_actor_is_null_null_false()
    {
        using var scope = host.Services.CreateScope();
        Assert.Equal(new Actor(null, null, false), scope.ServiceProvider.GetRequiredService<ICurrentActor>().Value);
    }

    [Fact]
    public async Task Identity_stats_is_a_real_registration()
    {
        using var scope = host.Services.CreateScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<IIdentityStats>().ActiveUsersAsync(CancellationToken.None));
    }

    [Fact]
    public void TimeProvider_is_system_clock()
    {
        using var scope = host.Services.CreateScope();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        Assert.Equal(DateTimeKind.Utc, now.Kind);
    }

    [Fact]
    public async Task AdminOnly_policy_rejects_anonymous_and_users_without_admin_role()
    {
        using var scope = host.Services.CreateScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        // Email trông như admin không phải bằng chứng quyền.
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "101"), new Claim(ClaimTypes.Name, "admin@example.test")], "Test"));

        Assert.False((await authorization.AuthorizeAsync(anonymous, null, IdentityModule.AdminOnlyPolicy)).Succeeded);
        Assert.False((await authorization.AuthorizeAsync(user, null, IdentityModule.AdminOnlyPolicy)).Succeeded);
    }

    [Fact]
    public void CurrentActor_uses_session_id_and_hides_email_as_name()
    {
        using var scope = host.Services.CreateScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, "101"), new Claim(ClaimTypes.Name, "an@example.test")], "Test")),
        };
        var actor = scope.ServiceProvider.GetRequiredService<ICurrentActor>().Value;
        Assert.Equal(new Actor(101, "Thành viên 101", false), actor);
    }

    [Fact]
    public async Task Admin_handler_succeeds_only_for_a_verified_admin_actor()
    {
        var anonymousHandler = new AdminAuthorizationHandler(new FixedActor(new Actor(null, null, false)));
        var anonymous = new AuthorizationHandlerContext([new AdminRequirement()], new ClaimsPrincipal(), null);
        await anonymousHandler.HandleAsync(anonymous);
        Assert.False(anonymous.HasSucceeded);

        var adminHandler = new AdminAuthorizationHandler(new FixedActor(new Actor(201, "Chi", true)));
        var admin = new AuthorizationHandlerContext([new AdminRequirement()], new ClaimsPrincipal(), null);
        await adminHandler.HandleAsync(admin);
        Assert.True(admin.HasSucceeded);
    }

    private sealed class FixedActor(Actor value) : ICurrentActor
    {
        public Actor Value { get; } = value;
    }
}
