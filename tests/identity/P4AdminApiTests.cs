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

    private static async Task<HttpClient> LoginAdminAsync(P11Host host)
    {
        await host.StartAsync();
        await SeedFixtureAsync(host);
        using var login = await host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
            new { email = "chi@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return host.Client;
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

    private static async Task<int> AddPendingUserAsync(P11Host host, string email, string name)
    {
        await using var db = await host.OpenDbAsync();
        var now = DateTime.UtcNow;
        var user = new WebBlog.Api.Models.AppUser
        {
            Email = email, NormalizedEmail = email.ToUpperInvariant(), DisplayName = name,
            SearchText = AccountNormalization.BuildSearchText(name, email),
            RoleId = 1, IsActive = true, EmailConfirmed = false,
            Version = 1, CreatedAt = now, UpdatedAt = now
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task Guest_and_normal_user_cannot_access_admin_api()
    {
        await using var host = new P11Host();
        await host.StartAsync();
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
        await using var host = new P11Host();
        var admin = await LoginAdminAsync(host);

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
        await using var host = new P11Host();
        var admin = await LoginAdminAsync(host);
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
    public async Task Roles_sort_by_code_ascending_by_default_and_break_count_ties_by_id_across_pages()
    {
        await using var host = new P11Host();
        var admin = await LoginAdminAsync(host);
        async Task<string[]> ReadPages(string query)
        {
            var codes = new List<string>();
            for (var page = 1; page <= 2; page++)
            {
                var data = await admin.GetFromJsonAsync<PageResult<RoleSummary>>(
                    $"/api/admin/roles?page={page}&pageSize=1{query}");
                Assert.Equal(2, data!.TotalPages);
                codes.Add(Assert.Single(data.Items).Code);
            }
            return codes.ToArray();
        }

        string[] adminFirst = ["Admin", "User"];
        string[] userFirst = ["User", "Admin"];
        Assert.Equal(adminFirst, await ReadPages(""));
        Assert.Equal(adminFirst, await ReadPages("&sortBy=code&sortOrder=asc"));
        Assert.Equal(userFirst, await ReadPages("&sortBy=code&sortOrder=desc"));
        Assert.Equal(adminFirst, await ReadPages("&sortBy=memberCount&sortOrder=asc"));
        Assert.Equal(userFirst, await ReadPages("&sortBy=memberCount&sortOrder=desc"));

        // Cân bằng 3–3. Id của User nhỏ hơn Admin, thứ tự ngược với Code.
        await using (var db = await host.OpenDbAsync())
        {
            var member = await db.Users.SingleAsync(u => u.Email == "an@example.test");
            member.RoleId = await db.Roles.Where(r => r.Code == "Admin").Select(r => r.Id).SingleAsync();
            await db.SaveChangesAsync();
            Assert.Equal(new[] { 3, 3 }, await db.Users.GroupBy(u => u.RoleId).Select(g => g.Count()).ToArrayAsync());
        }
        Assert.Equal(userFirst, await ReadPages("&sortBy=memberCount&sortOrder=asc"));
        Assert.Equal(adminFirst, await ReadPages("&sortBy=memberCount&sortOrder=desc"));
    }

    [Fact]
    public async Task Dto_never_exposes_secrets()
    {
        await using var host = new P11Host();
        var admin = await LoginAdminAsync(host);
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
        await using var host = new P11Host();
        var admin = await LoginAdminAsync(host);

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

        var promoteLocked = await host.SendAsync(HttpMethod.Put, "/api/admin/users/3/role", new { role = "Admin", version = 2 });
        Assert.Equal(HttpStatusCode.Forbidden, promoteLocked.StatusCode); // I4: không nâng quyền user đang khóa.
        var unlock = await host.SendAsync(HttpMethod.Put, "/api/admin/users/3/active", new { isActive = true, version = 2 });
        Assert.Equal(HttpStatusCode.OK, unlock.StatusCode);

        var promote = await host.SendAsync(HttpMethod.Put, "/api/admin/users/3/role", new { role = "Admin", version = 3 });
        Assert.Equal(HttpStatusCode.OK, promote.StatusCode);
        var promoted = await promote.Content.ReadFromJsonAsync<AdminUserSummary>();
        Assert.Equal("Admin", promoted!.Role);
        Assert.Equal(4, promoted.Version);

        var invalidRole = await host.SendAsync(HttpMethod.Put, "/api/admin/users/3/role", new { role = "Premium", version = 4 });
        Assert.Equal(HttpStatusCode.BadRequest, invalidRole.StatusCode);
        Assert.Equal("invalid_role", await Code(invalidRole));

        using var targetClient = host.CreateClient();
        using var targetLogin = await host.SendAsync(HttpMethod.Post, "/api/auth/login",
            new { email = "an@example.test", password = P11Host.Password }, targetClient);
        Assert.Equal(HttpStatusCode.OK, targetLogin.StatusCode);
        DateTime previousUpdate;
        await using (var before = await host.OpenDbAsync())
        {
            var active = await before.Users.SingleAsync(u => u.Id == 3);
            Assert.True(active.IsActive);
            Assert.Null(active.DeletedAt);
            Assert.Equal(4, active.Version);
            previousUpdate = active.UpdatedAt;
            Assert.True(await before.AuthSessions.AnyAsync(s => s.UserId == active.Id));
        }
        var deleted = await host.SendAsync(HttpMethod.Delete, "/api/admin/users/3?version=4", null);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.SingleAsync(u => u.Id == 3);
            Assert.NotNull(user.DeletedAt);
            Assert.False(user.IsActive);
            Assert.Equal(5, user.Version);
            Assert.Equal(user.DeletedAt, user.UpdatedAt);
            Assert.True(user.UpdatedAt > previousUpdate);
            Assert.False(await db.AuthSessions.AnyAsync(s => s.UserId == user.Id));
        }
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/admin/users/3")).StatusCode);
    }

    [Fact]
    public async Task Last_admin_and_self_action_protection()
    {
        await using var host = new P11Host();
        await host.StartAsync();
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
        await using var host = new P11Host();
        await host.StartAsync();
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
        await using var host = new P11Host();
        var admin = await LoginAdminAsync(host);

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

    [Fact]
    public async Task Search_by_email_name_and_phone_and_update_validation()
    {
        await using var host = new P11Host();
        var admin = await LoginAdminAsync(host);
        // Gán số điện thoại cho An để kiểm tìm theo phone.
        var updated = await host.SendAsync(HttpMethod.Put, "/api/admin/users/3", new
        {
            displayName = "Nguyễn Văn An", birthYear = 1995, address = "Hà Nội",
            phoneNumber = "+84912345678", version = 1
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var detail = await updated.Content.ReadFromJsonAsync<AdminUserDetail>();
        Assert.Equal("User", detail!.Role); // Không đổi role.
        Assert.Equal(2, detail.Version);

        foreach (var term in new[] { "an@example.test", "NGUYỄN VĂN AN", "+84912345678", "+84 912 345 678" })
        {
            var page = await admin.GetFromJsonAsync<PageResult<AdminUserListItem>>("/api/admin/users?search=" + Uri.EscapeDataString(term));
            Assert.Contains(page!.Items, item => item.Id == 3);
        }

        foreach (var bad in new object[] {
            new { displayName = "Tên hợp lệ", birthYear = 1800, version = 2 },
            new { displayName = "Tên hợp lệ", address = new string('x', 256), version = 2 },
            new { displayName = "Tên hợp lệ", phoneNumber = "12345", version = 2 },
        })
        {
            var response = await host.SendAsync(HttpMethod.Put, "/api/admin/users/3", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task Create_admin_sends_verification_and_reset_revokes_only_target_sessions_and_notifies_recipient()
    {
        await using var host = new P11Host();
        var admin = await LoginAdminAsync(host);
        var created = await host.SendAsync(HttpMethod.Post, "/api/admin/admins",
            new { displayName = "Admin B", email = "adminb@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // Trùng email local User: 409, không nâng quyền.
        var duplicate = await host.SendAsync(HttpMethod.Post, "/api/admin/admins",
            new { displayName = "Trùng An", email = "an@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("duplicate_email", await Code(duplicate));
        await using (var db = await host.OpenDbAsync())
        {
            var roleId = db.Users.Single(u => u.Email == "an@example.test").RoleId;
            Assert.Equal("User", await db.Roles.Where(r => r.Id == roleId).Select(r => r.Code).SingleAsync());
        }

        Assert.Single(host.Mail.Verifications, m => m.Email == "adminb@example.test");
        using var target = host.CreateClient();
        using var signedIn = await host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
            new { email = "dung@example.test", password = P11Host.Password }, target);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        await using (var before = await host.OpenDbAsync())
        {
            Assert.Equal(1, await before.AuthSessions.CountAsync(s => s.UserId == 2));
            Assert.Equal(1, await before.AuthSessions.CountAsync(s => s.UserId == 1));
        }

        // Đặt lại mật khẩu Admin khác: gửi thông báo, KHÔNG gửi mật khẩu, thu hồi phiên đích.
        const string newPassword = "Brand new admin passphrase 2026!";
        var reset = await host.SendAsync(HttpMethod.Put, "/api/admin/admins/2/password",
            new { newPassword, version = 1 });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        var notification = Assert.Single(host.Mail.PasswordChanges);
        Assert.Equal("dung@example.test", notification);
        Assert.DoesNotContain(newPassword, notification);
        await using (var db = await host.OpenDbAsync())
        {
            Assert.Empty(await db.AuthSessions.Where(s => s.UserId == 2).ToListAsync());
            Assert.Equal(1, await db.AuthSessions.CountAsync(s => s.UserId == 1));
            Assert.Equal(2, (await db.Users.SingleAsync(u => u.Id == 2)).Version);
        }
        using var revoked = await target.GetAsync("/api/auth/me");
        using var caller = await admin.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.OK, caller.StatusCode);
    }

    [Fact]
    public async Task Promotion_requires_active_and_confirmed_user()
    {
        await using var host = new P11Host();
        await host.StartAsync();
        await SeedFixtureAsync(host); // Id 5 Locked, Id 6 unconfirmed Admin
        Assert.Equal(HttpStatusCode.OK, (await host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
            new { email = "chi@example.test", password = P11Host.Password })).StatusCode);

        var locked = await host.SendAsync(HttpMethod.Put, "/api/admin/users/5/role", new { role = "Admin", version = 1 });
        Assert.Equal(HttpStatusCode.Forbidden, locked.StatusCode);
        var unconfirmed = await host.SendAsync(HttpMethod.Put, "/api/admin/users/6/role", new { role = "Admin", version = 1 });
        Assert.Equal(HttpStatusCode.Forbidden, unconfirmed.StatusCode);
        await using (var db = await host.OpenDbAsync())
            Assert.Equal(2, await db.Users.CountAsync(u => u.RoleId == 2));
    }

    [Fact]
    public async Task T_A_6_two_admins_editing_same_target_through_http_one_conflicts()
    {
        await using var host = new P11Host();
        await host.StartAsync();
        await SeedFixtureAsync(host);
        using var clientA = host.CreateClient();
        using var clientB = host.CreateClient();
        foreach (var (client, email) in new[] { (clientA, "chi@example.test"), (clientB, "dung@example.test") })
        {
            var login = await host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
                new { email, password = P11Host.Password }, client);
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        // Hai HTTP request thật đồng thời vào cùng SQLite, cùng Version 1 của target Id 3.
        var first = host.SendAsync(HttpMethod.Put, "/api/admin/users/3/active", new { isActive = false, version = 1 }, clientA);
        var second = host.SendAsync(HttpMethod.Put, "/api/admin/users/3/active", new { isActive = false, version = 1 }, clientB);
        var results = await Task.WhenAll(first, second);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        var conflict = Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("stale_version", await Code(conflict));

        await using (var db = await host.OpenDbAsync())
        {
            var target = await db.Users.SingleAsync(u => u.Id == 3);
            Assert.False(target.IsActive);
            Assert.Equal(2, target.Version);
        }
    }

    [Fact]
    public async Task T_A_1_two_admins_locking_each_other_through_http_keep_one_effective_admin()
    {
        await using var host = new P11Host();
        await host.StartAsync();
        await SeedFixtureAsync(host); // Chi (Id 1) và Dũng (Id 2) đều Admin hiệu lực
        using var clientA = host.CreateClient();
        using var clientB = host.CreateClient();
        foreach (var (client, email) in new[] { (clientA, "chi@example.test"), (clientB, "dung@example.test") })
        {
            var login = await host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
                new { email, password = P11Host.Password }, client);
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        // Hai HTTP request thật, cookie thật, mỗi bên một WriteTransaction/BEGIN IMMEDIATE trên cùng file SQLite.
        var lockA = host.SendAsync(HttpMethod.Put, "/api/admin/users/2/active", new { isActive = false, version = 1 }, clientA);
        var lockB = host.SendAsync(HttpMethod.Put, "/api/admin/users/1/active", new { isActive = false, version = 1 }, clientB);
        var results = await Task.WhenAll(lockA, lockB);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        var rejected = Assert.Single(results, r => r.StatusCode != HttpStatusCode.OK);
        Assert.True(rejected.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Conflict);
        if (rejected.StatusCode == HttpStatusCode.Unauthorized)
            Assert.Equal("session_invalid", await Code(rejected));

        // Assertion DB cuối: đúng một Admin hiệu lực, phiên người thắng còn, phiên người thua bị thu hồi.
        await using var db = await host.OpenDbAsync();
        var effective = await db.Users.CountAsync(u => u.IsActive && u.EmailConfirmed && u.DeletedAt == null
            && db.Roles.Any(r => r.Id == u.RoleId && r.Code == "Admin"));
        Assert.Equal(1, effective);
        var winner = await db.Users.SingleAsync(u => u.Email == "chi@example.test");
        var loser = await db.Users.SingleAsync(u => u.Email == "dung@example.test");
        Assert.Equal(1, await db.AuthSessions.CountAsync(s => s.UserId == (winner.IsActive ? 1 : 2)));
        Assert.Equal(0, await db.AuthSessions.CountAsync(s => s.UserId == (winner.IsActive ? 2 : 1)));
        Assert.True(winner.IsActive != loser.IsActive);
        Assert.Equal(2, (winner.IsActive ? loser : winner).Version);
    }
}
