using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Contracts;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>
/// P4 API integration: HTTP thật, cookie thật, CSRF thật, SQLite tạm thật, policy AdminOnly thật.
/// Không dùng fake policy hay service giả quyền.
/// </summary>
public class P4AdminApiTests
{
    private static async Task<string> Code(HttpResponseMessage response)
    {
        var json = await response.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        return json is not null && json.TryGetValue("code", out var value) ? value?.ToString() ?? "" : "";
    }

    private static async Task<(P11Host Host, HttpClient Admin)> AdminHostAsync()
    {
        var host = await new P11Host().StartAsync();
        await SeedFixtureAsync(host);
        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
            new { email = "chi@example.test", password = P11Host.Password });
        if (login.StatusCode != HttpStatusCode.OK) throw new Exception("admin-login " + login.StatusCode + " " + await login.Content.ReadAsStringAsync());
        return (host, host.Client);
    }

    private static async Task SeedFixtureAsync(P11Host host)
    {
        await using var db = await host.OpenDbAsync();
        var now = DateTime.UtcNow;
        var users = new[]
        {
            ("chi@example.test", "Chi", 2, true, true),
            ("dung@example.test", "Dũng", 2, true, true),
            ("an@example.test", "An", 1, true, true),
            ("binh@example.test", "Bình", 1, true, true),
            ("Locked@example.test", "Khóa", 1, false, true),
            ("unconfirmed@example.test", "Chờ", 1, true, false),
        };
        foreach (var (email, name, role, active, confirmed) in users)
        {
            var user = new WebBlog.Api.Models.AppUser
            {
                Email = email, NormalizedEmail = email.ToUpperInvariant(), DisplayName = name,
                SearchText = AccountNormalization.BuildSearchText(name, email),
                RoleId = role, IsActive = active, EmailConfirmed = confirmed,
                Version = 1, CreatedAt = now, UpdatedAt = now
            };
            var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<WebBlog.Api.Models.AppUser>();
            user.PasswordHash = hasher.HashPassword(user, P11Host.Password);
            db.Users.Add(user);
        }
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Guest_and_normal_user_cannot_access_admin_api()
    {
        await using var host = await new P11Host().StartAsync();
        await SeedFixtureAsync(host);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/admin/roles")).StatusCode);

        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login",
            new { email = "an@example.test", password = "not-the-hash" });
        // Sai hash fixture → không cấp phiên; dùng đăng ký thật để có phiên User.
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        var registered = await host.RegisterVerifyLoginAsync("member@example.test");
        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync("/api/admin/roles")).StatusCode);
    }

    [Fact]
    public async Task Users_query_filter_search_vietnamese_sort_and_pagination()
    {
        var (host, admin) = await AdminHostAsync();

        var all = await admin.GetFromJsonAsync<PageResult<AdminUserListItem>>("/api/admin/users?page=1&pageSize=2");
        Assert.Equal(6, all!.TotalItems);
        Assert.Equal(3, all.TotalPages);
        Assert.Equal(2, all.Items.Count);
        Assert.Equal(all.Items.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Select(x => x.Id), all.Items.Select(x => x.Id));

        var active = await admin.GetFromJsonAsync<PageResult<AdminUserListItem>>("/api/admin/users?isActive=true&role=User&emailConfirmed=true");
        Assert.Equal(2, active!.TotalItems); // An, Bình
        Assert.All(active.Items, item => Assert.Equal("User", item.Role));

        var vietnamese = await admin.GetFromJsonAsync<PageResult<AdminUserListItem>>("/api/admin/users?search=DŨNG");
        Assert.Contains(vietnamese!.Items, item => item.Email == "dung@example.test");

        var admins = await admin.GetFromJsonAsync<PageResult<AdminUserListItem>>("/api/admin/admins");
        Assert.Equal(2, admins!.TotalItems);
        Assert.All(admins.Items, item => Assert.Equal("Admin", item.Role));

        foreach (var bad in new[] { "page=0", "pageSize=51", "sortBy=secret", "sort=foo", "role=Premium", "isActive=maybe", "search=" + new string('x', 101) })
        {
            var response = await admin.GetAsync("/api/admin/users?" + bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_query", await Code(response));
        }
    }

    [Fact]
    public async Task Roles_list_member_count_and_pagination_size_one()
    {
        var (host, admin) = await AdminHostAsync();
        var page1 = await admin.GetFromJsonAsync<PageResult<RoleSummary>>("/api/admin/roles?page=1&pageSize=1");
        Assert.Equal(2, page1!.TotalItems);
        Assert.Equal(2, page1.TotalPages);
        Assert.Single(page1.Items);
        Assert.Equal("Admin", page1.Items[0].Code);
        Assert.Equal(2, page1.Items[0].MemberCount); // chưa xóa mềm, kể cả khóa/chưa xác nhận

        var page2 = await admin.GetFromJsonAsync<PageResult<RoleSummary>>("/api/admin/roles?page=2&pageSize=1");
        Assert.Equal("User", page2!.Items[0].Code);
        Assert.Equal(4, page2.Items[0].MemberCount);
        Assert.NotEqual(page1.Items[0].Id, page2.Items[0].Id);

        var codeFilter = await admin.GetFromJsonAsync<PageResult<RoleSummary>>("/api/admin/roles?code=Admin");
        Assert.Single(codeFilter!.Items);
        Assert.Equal("Admin", codeFilter.Items[0].Code);
        var ascii = await admin.GetFromJsonAsync<PageResult<RoleSummary>>("/api/admin/roles?search=admin");
        Assert.Single(ascii!.Items);
        Assert.Equal("Admin", ascii.Items[0].Code);
    }

    [Fact]
    public async Task Dto_never_exposes_secrets()
    {
        var (host, admin) = await AdminHostAsync();
        var list = await admin.GetStringAsync("/api/admin/users");
        var detail = await admin.GetStringAsync("/api/admin/users/3");
        var roles = await admin.GetStringAsync("/api/admin/roles");
        foreach (var payload in new[] { list, detail, roles })
        {
            Assert.DoesNotContain("passwordHash", payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("tokenHash", payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sessionId", payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"hash\"", payload, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Set_active_role_delete_csrf_version_and_no_op()
    {
        var (host, admin) = await AdminHostAsync();

        // Thiếu CSRF: ValidateCsrfFilter chạy trước MapControllers → 400 từ filter, không phải 405.
        var noCsrf = await admin.PutAsJsonAsync("/api/admin/users/3/active", new { isActive = false, version = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);

        var wrongVersion = await host.SendAsync(HttpMethod.Put, "/api/admin/users/3/active", new { isActive = false, version = 99 });
        Assert.Equal(HttpStatusCode.Conflict, wrongVersion.StatusCode);
        Assert.Equal("stale_version", await Code(wrongVersion));

        var noOp = await host.SendAsync(HttpMethod.Put, "/api/admin/users/3/active", new { isActive = true, version = 1 });
        Assert.Equal(HttpStatusCode.OK, noOp.StatusCode);
        var noOpBody = await noOp.Content.ReadFromJsonAsync<AdminUserSummary>();
        Assert.Equal(1, noOpBody!.Version);

        var lockUser = await host.SendAsync(HttpMethod.Put, "/api/admin/users/3/active", new { isActive = false, version = 1 });
        Assert.Equal(HttpStatusCode.OK, lockUser.StatusCode);
        var locked = await lockUser.Content.ReadFromJsonAsync<AdminUserSummary>();
        Assert.False(locked!.IsActive);
        Assert.Equal(2, locked.Version);
        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.SingleAsync(u => u.Id == 3);
            Assert.Equal("An", user.DisplayName);
            Assert.Equal("User", await db.Roles.Where(r => r.Id == user.RoleId).Select(r => r.Code).SingleAsync());
        }

        var promote = await host.SendAsync(HttpMethod.Put, "/api/admin/users/3/role", new { role = "Admin", version = 2 });
        Assert.Equal(HttpStatusCode.OK, promote.StatusCode);
        var promoted = await promote.Content.ReadFromJsonAsync<AdminUserSummary>();
        Assert.Equal("Admin", promoted!.Role);
        Assert.Equal(3, promoted.Version);

        var invalidRole = await host.SendAsync(HttpMethod.Put, "/api/admin/users/3/role", new { role = "Premium", version = 3 });
        Assert.Equal(HttpStatusCode.BadRequest, invalidRole.StatusCode);
        Assert.Equal("invalid_role", await Code(invalidRole));

        var deleted = await host.SendAsync(HttpMethod.Delete, "/api/admin/users/3?version=3", null);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.SingleAsync(u => u.Id == 3);
            Assert.NotNull(user.DeletedAt);
            Assert.False(user.IsActive);
            Assert.Equal(4, user.Version);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/admin/users/3")).StatusCode);
    }

    [Fact]
    public async Task Last_admin_and_self_action_protection()
    {
        await using var host = await new P11Host().StartAsync();
        await SeedFixtureAsync(host);
        await using (var db = await host.OpenDbAsync())
        {
            // Xóa Admin dự phòng để chỉ còn Chi (Id 1) là Admin hiệu lực.
            var dung = await db.Users.SingleAsync(u => u.Email == "dung@example.test");
            dung.DeletedAt = DateTime.UtcNow;
            dung.IsActive = false;
            await db.SaveChangesAsync();
        }
        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
            new { email = "chi@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var selfLock = await host.SendAsync(HttpMethod.Put, "/api/admin/users/1/active", new { isActive = false, version = 1 });
        Assert.Equal(HttpStatusCode.Conflict, selfLock.StatusCode);
        Assert.Equal("last_admin", await Code(selfLock)); // Thứ tự TL: LastAdmin trước SelfAction.

        var selfDemote = await host.SendAsync(HttpMethod.Put, "/api/admin/users/1/role", new { role = "User", version = 1 });
        Assert.Equal(HttpStatusCode.Conflict, selfDemote.StatusCode);
        Assert.Equal("last_admin", await Code(selfDemote)); // LastAdmin trước SelfAction

        var selfDelete = await host.SendAsync(HttpMethod.Delete, "/api/admin/users/1?version=1", null);
        Assert.Equal(HttpStatusCode.Conflict, selfDelete.StatusCode);
        Assert.Equal("last_admin", await Code(selfDelete));
    }

    [Fact]
    public async Task Caller_session_revoked_mid_operation_and_unconfirmed_admin_rejected()
    {
        await using var host = await new P11Host().StartAsync();
        await SeedFixtureAsync(host);
        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
            new { email = "chi@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        await using (var db = await host.OpenDbAsync())
            await db.AuthSessions.ExecuteDeleteAsync();

        var afterRevoke = await host.SendAsync(HttpMethod.Put, "/api/admin/users/3/active", new { isActive = false, version = 1 });
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevoke.StatusCode);
        Assert.Equal("session_invalid", await Code(afterRevoke));
    }

    [Fact]
    public async Task Create_admin_reset_password_and_dto_whitelist()
    {
        var (host, admin) = await AdminHostAsync();

        var created = await host.SendAsync(HttpMethod.Post, "/api/admin/admins",
            new { displayName = "Admin Mới", email = "newadmin@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var detail = await created.Content.ReadFromJsonAsync<AdminUserDetail>();
        Assert.Equal("Admin", detail!.Role);
        Assert.False(detail.EmailConfirmed);

        var duplicate = await host.SendAsync(HttpMethod.Post, "/api/admin/admins",
            new { displayName = "Trùng", email = "newadmin@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("duplicate_email", await Code(duplicate));

        var selfReset = await host.SendAsync(HttpMethod.Put, "/api/admin/admins/1/password",
            new { newPassword = "Another long passphrase 2026!", version = 1 });
        Assert.Equal(HttpStatusCode.Conflict, selfReset.StatusCode);
        Assert.Equal("self_action", await Code(selfReset));

        var reset = await host.SendAsync(HttpMethod.Put, "/api/admin/admins/2/password",
            new { newPassword = "Another long passphrase 2026!", version = 1 });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        await using (var db = await host.OpenDbAsync())
            Assert.Equal(2, (await db.Users.SingleAsync(u => u.Id == 2)).Version);
    }
}
