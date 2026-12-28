using System.Net;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Modules.Identity;

namespace Module.Tests;

/// <summary>P12-08: xác minh lại hành vi P11 quan trọng, đặc biệt hash null/rỗng và tên hiển thị.</summary>
public sealed class P12ReviewTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task P12_08_passwordless_login_is_still_rejected_without_a_session(string? hash)
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"google-{Guid.NewGuid():N}@example.test";
        await using (var db = await host.OpenDbAsync())
        {
            var user = P11Db.NewUser(email);
            user.PasswordHash = hash;
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        await using (var db = await host.OpenDbAsync())
        {
            Assert.Equal(hash, (await db.Users.AsNoTracking().SingleAsync()).PasswordHash);
            Assert.Equal(0, await db.AuthSessions.CountAsync());
        }
    }

    [Fact]
    public async Task P12_08_default_display_name_is_never_the_email()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"an-{Guid.NewGuid():N}@example.test";
        await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, displayName = "Thành viên", password = P11Host.Password });
        await using var db = await host.OpenDbAsync();
        var user = await db.Users.AsNoTracking().SingleAsync();
        Assert.Equal("Thành viên", user.DisplayName);
        Assert.DoesNotContain("@", user.DisplayName);
    }

    [Fact]
    public async Task P12_08_backfill_is_idempotent_on_a_p1_database()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            await using (var db = P11Db.Open(path))
            {
                var user = P11Db.NewUser("a@example.test");
                user.SearchText = "sai";
                db.Users.Add(user);
                await db.SaveChangesAsync();
            }
            await using (var db = P11Db.Open(path))
                Assert.Equal(1, (await IdentityBackfill.RunAsync(db, CancellationToken.None)).Updated);
            await using (var db = P11Db.Open(path))
            {
                var second = await IdentityBackfill.RunAsync(db, CancellationToken.None);
                Assert.Equal(0, second.Updated);
                Assert.Equal(1, second.Unchanged);
            }
        }
        finally
        {
            P11Db.Delete(path);
        }
    }
}
