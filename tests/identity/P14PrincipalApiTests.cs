using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Module.Tests;

/// <summary>
/// P14-01, 02, 03, 04, 07 qua HTTP thật (cookie, CSRF, middleware, policy thật);
/// P14-05, 06, 10 phần bảo mật có phiên thật. Fixture chỉ dùng dữ liệu thử.
/// </summary>
public sealed class P14PrincipalApiTests
{
    private static string Code(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(response.Content.ReadAsStringAsync().Result);
        return body.RootElement.TryGetProperty("code", out var code) ? code.GetString()! : "";
    }

    [Fact]
    public async Task P14_01_guest_reads_publicly_and_is_challenged_on_admin_resources()
    {
        await using var host = await new P14Host().StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/posts")).StatusCode);
        var guest = await host.ActorAsync();
        Assert.Equal(((int?)null, (string?)null, false), (guest.Id, guest.DisplayName, guest.IsAdmin));
        Assert.Null(guest.Name);
        Assert.Empty(guest.Roles);

        var admin = await host.Client.GetAsync(P14Host.AdminOnlyPath);
        Assert.Equal(HttpStatusCode.Unauthorized, admin.StatusCode);
        Assert.Equal("session_invalid", Code(admin));
    }

    [Fact]
    public async Task P14_02_a_user_who_looks_like_an_admin_is_still_only_a_user()
    {
        await using var host = await new P14Host().StartAsync();
        var email = $"admin-{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.Created,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P14Host.Password })).StatusCode);
        // Tên giống quản trị viên: không bao giờ là bằng chứng quyền.
        await using (var db = await host.OpenDbAsync())
            await db.Users.ExecuteUpdateAsync(set => set.SetProperty(u => u.DisplayName, "Admin Quản Trị"));

        var actor = await host.ActorAsync();
        Assert.False(actor.IsAdmin);
        Assert.Equal(["User"], actor.Roles);
        Assert.True((await host.ActorAsync()).Roles.Contains("User"));
        Assert.DoesNotContain("Admin", actor.Roles);

        var admin = await host.Client.GetAsync(P14Host.AdminOnlyPath);
        Assert.Equal(HttpStatusCode.Forbidden, admin.StatusCode);
        Assert.Equal("forbidden", Code(admin));
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task P14_03_a_confirmed_admin_passes_the_real_policy_with_a_real_cookie()
    {
        await using var host = await new P14Host().StartAsync();
        var email = $"real-admin-{Guid.NewGuid():N}@example.test";
        int id;
        await using (var db = await host.OpenDbAsync())
        {
            var user = P11Db.NewUser(email, roleId: 2, displayName: "Chi Quản Trị");
            user.EmailConfirmed = true;
            user.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<WebBlog.Api.Models.AppUser>()
                .HashPassword(user, P14Host.Password);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            id = user.Id;
        }

        Assert.Equal(HttpStatusCode.OK,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P14Host.Password })).StatusCode);
        var actor = await host.ActorAsync();
        Assert.Equal(((int?)id, "Chi Quản Trị", true), (actor.Id, actor.DisplayName, actor.IsAdmin));
        Assert.Equal(["Admin"], actor.Roles);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync(P14Host.AdminOnlyPath)).StatusCode);
    }

    [Fact]
    public async Task P14_04_unconfirmed_user_keeps_201_session_but_unconfirmed_admin_gets_no_admin_rights()
    {
        await using var host = await new P14Host().StartAsync();
        // User thường chưa xác nhận: register 201 + phiên như P1.
        var email = $"p1404-{Guid.NewGuid():N}@example.test";
        var register = await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P14Host.Password });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/auth/me")).StatusCode);

        // Admin chưa xác nhận trong fixture: login được nhưng không có quyền Admin.
        using var adminClient = host.CreateClient();
        var adminEmail = $"unconfirmed-admin-{Guid.NewGuid():N}@example.test";
        await using (var db = await host.OpenDbAsync())
        {
            var user = P11Db.NewUser(adminEmail, roleId: 2, displayName: "Admin Chưa Xác Nhận");
            user.EmailConfirmed = false;
            user.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<WebBlog.Api.Models.AppUser>()
                .HashPassword(user, P14Host.Password);
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email = adminEmail, password = P14Host.Password }, adminClient)).StatusCode);
        Assert.False((await host.ActorAsync(adminClient)).IsAdmin);
        Assert.DoesNotContain("Admin", (await host.ActorAsync(adminClient)).Roles);
        // Không tự gán role khác và không đổi RoleId trong DB.
        await using (var db = await host.OpenDbAsync())
            Assert.Equal(2, (await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == adminEmail.ToUpperInvariant())).RoleId);
        Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.GetAsync(P14Host.AdminOnlyPath)).StatusCode);
    }

    [Fact]
    public async Task P14_05_display_name_changes_apply_next_request_without_extending_the_session()
    {
        await using var host = await new P14Host().StartAsync();
        var email = $"p1405-{Guid.NewGuid():N}@example.test";
        var register = await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P14Host.Password });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        // Ticket thật giải mã từ Set-Cookie của login (không in nội dung).
        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P14Host.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var ticketBefore = host.AuthenticationTicketExpiry(
            string.Join(",", login.Headers.GetValues("Set-Cookie")));

        DateTime expiresAt;
        await using (var db = await host.OpenDbAsync())
        {
            expiresAt = (await db.AuthSessions.AsNoTracking().SingleAsync()).ExpiresAt;
            // Tên giống email phải rơi về fallback trung tính, không lộ email.
            await db.Users.ExecuteUpdateAsync(set => set.SetProperty(u => u.DisplayName, email));
        }
        var fallback = await host.ActorAsync();
        Assert.DoesNotContain("@", fallback.DisplayName);
        Assert.StartsWith("Thành viên ", fallback.DisplayName);

        await using (var db = await host.OpenDbAsync())
            await db.Users.ExecuteUpdateAsync(set => set.SetProperty(u => u.DisplayName, "Tên Mới"));
        var response = await host.Client.GetAsync(P14Host.ActorPath);
        // Antiforgery có thể phát cookie riêng; chỉ cấm phát lại cookie xác thực.
        Assert.DoesNotContain("WebBlog.Auth=", response.Headers.TryGetValues("Set-Cookie", out var cookies) ? string.Join(";", cookies) : "");
        Assert.Equal("Tên Mới", (await host.ActorAsync()).DisplayName);

        // Không gia hạn DB; ticket không đổi được nếu không có Set-Cookie mới (đã kiểm ở trên),
        // nên so hạn ticket giải mã với hạn DB để chứng minh hai tầng nhất quán.
        await using (var db = await host.OpenDbAsync())
            Assert.Equal(expiresAt, (await db.AuthSessions.AsNoTracking().SingleAsync()).ExpiresAt);
        // Ticket lưu độ chính xác tới giây, nên so ở mức giây với hạn DB.
        Assert.Equal(new DateTimeOffset(expiresAt, TimeSpan.Zero).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss"),
            DateTime.Parse(ticketBefore, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal).ToString("yyyy-MM-ddTHH:mm:ss"));

        // Login lại vẫn đúng tên.
        Assert.Equal(HttpStatusCode.OK,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P14Host.Password })).StatusCode);
        Assert.Equal("Tên Mới", (await host.ActorAsync()).DisplayName);
    }

    [Fact]
    public async Task P14_06_demoted_or_locked_or_deleted_user_loses_admin_rights_immediately()
    {
        await using var host = await new P14Host().StartAsync();
        var email = $"p1406-{Guid.NewGuid():N}@example.test";
        int id;
        await using (var db = await host.OpenDbAsync())
        {
            var user = P11Db.NewUser(email, roleId: 2, displayName: "Admin Tạm");
            user.EmailConfirmed = true;
            user.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<WebBlog.Api.Models.AppUser>()
                .HashPassword(user, P14Host.Password);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            id = user.Id;
        }
        Assert.Equal(HttpStatusCode.OK,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P14Host.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync(P14Host.AdminOnlyPath)).StatusCode);

        // Hạ role trực tiếp trong fixture khi phiên vẫn tồn tại.
        await using (var db = await host.OpenDbAsync())
            await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(set => set.SetProperty(u => u.RoleId, 1));
        var demoted = await host.ActorAsync();
        Assert.False(demoted.IsAdmin);
        Assert.Equal(["User"], demoted.Roles);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync(P14Host.AdminOnlyPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/auth/me")).StatusCode);

        // Khóa: mất phiên hợp lệ.
        await using (var db = await host.OpenDbAsync())
            await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(set => set.SetProperty(u => u.IsActive, false));
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);

        // Mở khóa + xóa mềm: vẫn mất phiên.
        await using (var db = await host.OpenDbAsync())
            await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(set => set
                .SetProperty(u => u.IsActive, true).SetProperty(u => u.DeletedAt, DateTime.UtcNow));
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task P14_07_a_new_post_stores_the_public_display_name_as_author()
    {
        await using var host = await new P14Host().StartAsync();
        var email = $"p1407-{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.Created,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P14Host.Password })).StatusCode);
        await using (var db = await host.OpenDbAsync())
            await db.Users.ExecuteUpdateAsync(set => set.SetProperty(u => u.DisplayName, "Tác Giả Công Khai"));
        var actor = await host.ActorAsync();

        var create = await host.SendAsync(HttpMethod.Post, "/api/posts",
            new { title = "Bài P14", excerpt = "e", content = "c", tags = Array.Empty<string>() });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        // Response POST: AuthorId đúng tài khoản, Author là tên công khai, không phải email.
        using (var body = JsonDocument.Parse(await create.Content.ReadAsStringAsync()))
        {
            var root = body.RootElement;
            Assert.Equal(actor.Id, root.GetProperty("authorId").GetInt32());
            Assert.Equal("Tác Giả Công Khai", root.GetProperty("author").GetString());
            Assert.NotEqual(email, root.GetProperty("author").GetString());
            Assert.DoesNotContain("@", root.GetProperty("author").GetString());
        }

        await using var check = await host.OpenDbAsync();
        var post = await check.Posts.AsNoTracking().SingleAsync(p => p.Title == "Bài P14");
        Assert.Equal(actor.Id, post.AuthorId);
        Assert.Equal("Tác Giả Công Khai", post.Author);

        // GET lại bằng ID: cùng Author/AuthorId.
        var get = await host.Client.GetAsync($"/api/posts/{post.Id}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var getBody = JsonDocument.Parse(await get.Content.ReadAsStringAsync());
        Assert.Equal(actor.Id, getBody.RootElement.GetProperty("authorId").GetInt32());
        Assert.Equal("Tác Giả Công Khai", getBody.RootElement.GetProperty("author").GetString());
    }

    [Fact]
    public async Task P14_13_user_role_claim_is_user_and_admin_claim_requires_confirmation()
    {
        await using var host = await new P14Host().StartAsync();
        var email = $"p1413-{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.Created,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P14Host.Password })).StatusCode);

        // User chưa xác nhận (P1) vẫn có phiên hợp lệ và role User.
        var user = await host.ActorAsync();
        Assert.Equal(["User"], user.Roles);
        Assert.False(user.IsAdmin);

        // Admin chưa xác nhận: không claim Admin, không tự thành role khác.
        using var adminClient = host.CreateClient();
        var adminEmail = $"p1413-admin-{Guid.NewGuid():N}@example.test";
        await using (var db = await host.OpenDbAsync())
        {
            var admin = P11Db.NewUser(adminEmail, roleId: 2, displayName: "Admin Chưa Xác Nhận");
            admin.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<WebBlog.Api.Models.AppUser>()
                .HashPassword(admin, P14Host.Password);
            db.Users.Add(admin);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email = adminEmail, password = P14Host.Password }, adminClient)).StatusCode);
        var unconfirmed = await host.ActorAsync(adminClient);
        Assert.DoesNotContain("Admin", unconfirmed.Roles);
        Assert.False(unconfirmed.IsAdmin);

        // Xác nhận email: claim Admin xuất hiện ở request kế tiếp.
        await using (var db = await host.OpenDbAsync())
            await db.Users.Where(u => u.NormalizedEmail == adminEmail.ToUpperInvariant())
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.EmailConfirmed, true));
        var confirmed = await host.ActorAsync(adminClient);
        Assert.Equal(["Admin"], confirmed.Roles);
        Assert.True(confirmed.IsAdmin);
    }
}
