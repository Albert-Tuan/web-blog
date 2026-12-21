using System.Net;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Modules.Identity;

namespace Module.Tests;

/// <summary>P12-02: đăng ký thật tạo SearchText đúng ngay; backfill sau đó không ghi dòng nào.</summary>
public sealed class P12RegisterBackfillTests
{
    [Fact]
    public async Task P12_02_register_computes_search_text_and_backfill_updates_nothing()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"an-{Guid.NewGuid():N}@example.test";
        var register = await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        host.AssertSessionCookie(register);

        await using var db = await host.OpenDbAsync();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
        Assert.Equal(WebBlog.Api.Shared.SearchKey.From($"Thành viên {email}"), user.SearchText);

        var result = await IdentityBackfill.RunAsync(db, CancellationToken.None);
        Assert.Equal(1, result.Read);
        Assert.Equal(0, result.Updated);
        Assert.Equal(1, result.Unchanged);
    }
}
