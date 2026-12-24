using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Identity;

namespace Module.Tests;

/// <summary>
/// P13-01..03, 06, 07, 09..12 qua API HTTPS thật, SQLite file tạm và xác thực thật.
/// Fixture chỉ dùng dữ liệu thử, không endpoint thử, không cờ bỏ qua xác thực.
/// </summary>
public sealed class P13SessionApiTests
{
    private static async Task<string> CodeAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.TryGetProperty("code", out var code) ? code.GetString()! : "";
    }

    private static bool HasAuthCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) &&
        values.Any(value => value.StartsWith("WebBlog.Auth=", StringComparison.Ordinal) &&
            !value.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public async Task P13_01_register_and_login_both_issue_an_eight_hour_session_for_the_owner()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p1301-{Guid.NewGuid():N}@example.test";

        var register = await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        Assert.True(HasAuthCookie(register));
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/auth/me")).StatusCode);

        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True(HasAuthCookie(login));
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/auth/me")).StatusCode);

        await using var db = await host.OpenDbAsync();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
        var sessions = await db.AuthSessions.AsNoTracking().Where(s => s.UserId == user.Id).ToListAsync();
        // Login thay phiên cũ của chính request đó: chỉ một phiên còn lại, đúng chủ.
        Assert.Single(sessions);
        var lifetime = sessions[0].ExpiresAt - DateTime.UtcNow;
        Assert.InRange(lifetime, TimeSpan.FromHours(8) - TimeSpan.FromMinutes(1), TimeSpan.FromHours(8));
    }

    [Fact]
    public async Task P13_02_guest_me_is_401_session_invalid_without_redirect_while_posts_stay_public()
    {
        await using var host = await new P11Host().StartAsync();

        var me = await host.Client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal("session_invalid", await CodeAsync(me));
        // Không redirect HTML: không Location, body là ProblemDetails JSON.
        Assert.Null(me.Headers.Location);
        Assert.Equal("application/problem+json", me.Content.Headers.ContentType?.MediaType);

        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/posts")).StatusCode);
    }

    [Fact]
    public async Task P13_03_deleting_the_session_row_stops_identity_but_not_public_reads()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p1303-{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.Created,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P11Host.Password })).StatusCode);

        await using (var db = await host.OpenDbAsync())
            Assert.Equal(1, await db.AuthSessions.ExecuteDeleteAsync());

        var me = await host.Client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal("session_invalid", await CodeAsync(me));

        // Client độc lập không cookie: tài nguyên public vẫn 200 dù cookie cũ không còn hiệu lực.
        using var anonymous = host.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/api/posts")).StatusCode);
        // Cùng client còn cookie cũ cũng chỉ là khách, không bị chặn đọc public.
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/posts")).StatusCode);
    }

    [Fact]
    public async Task P13_06_locked_or_soft_deleted_user_loses_the_session_and_cannot_login_again()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p1306-{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.Created,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P11Host.Password })).StatusCode);

        // Khóa nhưng cố ý giữ dòng phiên: chính validation phải từ chối.
        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        var me = await host.Client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal("session_invalid", await CodeAsync(me));

        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Equal("invalid_credentials", await CodeAsync(login));
        Assert.False(HasAuthCookie(login));

        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            Assert.Equal(1, await db.AuthSessions.CountAsync(s => s.UserId == user.Id)); // Không cấp thêm phiên.
            // Xóa mềm cùng tài khoản, vẫn giữ dòng phiên.
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(set => set
                .SetProperty(u => u.DeletedAt, DateTime.UtcNow).SetProperty(u => u.UpdatedAt, DateTime.UtcNow));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
        var deletedLogin = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, deletedLogin.StatusCode);
        Assert.Equal("invalid_credentials", await CodeAsync(deletedLogin));

        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            Assert.Equal(1, await db.AuthSessions.CountAsync(s => s.UserId == user.Id));
        }
    }

    [Fact]
    public async Task P13_07_logout_twice_only_revokes_that_client_and_keeps_the_other_device()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p1307-{Guid.NewGuid():N}@example.test";

        // Client A đăng ký, client B đăng nhập cùng tài khoản: hai phiên độc lập.
        var register = await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        using var clientB = host.CreateClient();
        var loginB = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password }, clientB);
        Assert.Equal(HttpStatusCode.OK, loginB.StatusCode);

        // Mỗi lần logout lấy CSRF mới đúng trạng thái hiện tại của client A.
        Assert.Equal(HttpStatusCode.NoContent, (await host.SendAsync(HttpMethod.Post, "/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.SendAsync(HttpMethod.Post, "/api/auth/logout", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await clientB.GetAsync("/api/auth/me")).StatusCode);

        await using var db = await host.OpenDbAsync();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
        Assert.Equal(1, await db.AuthSessions.CountAsync(s => s.UserId == user.Id));
    }

    [Fact]
    public async Task P13_09_failed_session_insert_issues_no_cookie_and_leaves_no_partial_row()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p1309-{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.Created,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P11Host.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.SendAsync(HttpMethod.Post, "/api/auth/logout", null)).StatusCode);

        // Fixture: lỗi DB ngay khi ghi phiên.
        await using (var db = await host.OpenDbAsync())
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER __fail_session BEFORE INSERT ON AuthSessions BEGIN SELECT RAISE(ABORT, 'boom-fixture'); END");

        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.InternalServerError, login.StatusCode);
        Assert.False(HasAuthCookie(login));

        // Đọc lại từ context khác: không còn bản ghi dở dang.
        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            Assert.Equal(0, await db.AuthSessions.CountAsync(s => s.UserId == user.Id));
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER __fail_session");
        }

        // Bỏ fixture: luồng thật hoạt động lại.
        Assert.Equal(HttpStatusCode.OK,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password })).StatusCode);
    }

    [Fact]
    public async Task P13_10_repeated_requests_and_failed_logins_do_not_extend_or_reassign_sessions()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p1310-{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.Created,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P11Host.Password })).StatusCode);
        using var secondDevice = host.CreateClient();
        Assert.Equal(HttpStatusCode.OK,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password }, secondDevice)).StatusCode);

        DateTime firstExpiry;
        DateTime secondExpiry;
        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            var sessions = await db.AuthSessions.AsNoTracking().Where(s => s.UserId == user.Id).OrderBy(s => s.Id).ToListAsync();
            Assert.Equal(2, sessions.Count); // Hai thiết bị, không thu hồi nhau.
            (firstExpiry, secondExpiry) = (sessions[0].ExpiresAt, sessions[1].ExpiresAt);
        }

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await secondDevice.GetAsync("/api/auth/me")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = "sai-mật-khẩu" })).StatusCode);

        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            var sessions = await db.AuthSessions.AsNoTracking().Where(s => s.UserId == user.Id).OrderBy(s => s.Id).ToListAsync();
            // Không sliding, không đổi chủ, không thu hồi thiết bị khác.
            Assert.Equal([firstExpiry, secondExpiry], sessions.Select(s => s.ExpiresAt).ToArray());
            Assert.All(sessions, s => Assert.Equal(user.Id, s.UserId));
        }

        // Hash null/rỗng: bị từ chối và không tạo session.
        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            user.PasswordHash = null;
            await db.SaveChangesAsync();
        }
        var passwordless = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, passwordless.StatusCode);
        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            Assert.Equal(2, await db.AuthSessions.CountAsync(s => s.UserId == user.Id));
        }
    }

    [Fact]
    public async Task P13_11_csrf_is_required_for_writes_and_the_same_request_succeeds_with_it()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p1311-{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.Created,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P11Host.Password })).StatusCode);

        var withoutCsrf = await host.Client.PostAsJsonAsync("/api/auth/logout", new { });
        Assert.Equal(HttpStatusCode.BadRequest, withoutCsrf.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/auth/me")).StatusCode); // Không ghi dữ liệu.

        Assert.Equal(HttpStatusCode.NoContent, (await host.SendAsync(HttpMethod.Post, "/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task P13_12_account_change_before_session_issuance_blocks_the_session()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p1312-{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.Created,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P11Host.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.SendAsync(HttpMethod.Post, "/api/auth/logout", null)).StatusCode);

        // Điểm đồng bộ trong fixture: ngay trước khi ghi phiên, tài khoản bị khóa.
        // SessionService kiểm lại trong cùng giao dịch rồi rollback, nên phiên không được cấp.
        await using (var db = await host.OpenDbAsync())
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER __lock_before_session BEFORE INSERT ON AuthSessions BEGIN UPDATE Users SET IsActive = 0 WHERE Id = NEW.UserId; END");

        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Equal("invalid_credentials", await CodeAsync(login));
        Assert.False(HasAuthCookie(login));

        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            Assert.Equal(0, await db.AuthSessions.CountAsync(s => s.UserId == user.Id));
            // Toàn bộ giao dịch đã rollback, kể cả thay đổi của fixture.
            Assert.True(user.IsActive);
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER __lock_before_session");
        }
    }
}
