using System.Net;
using System.Net.Http.Json;
using WebBlog.Api.Contracts;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>Regression BUG-13: pagination offset overflow phải trả 400 invalid_query, không wrap âm/500.</summary>
public class AdminPaginationOverflowTests
{
    private static async Task<(P11Host Host, HttpClient Admin)> StartAsync()
    {
        var host = await new P11Host().StartAsync();
        await using var db = await host.OpenDbAsync();
        var now = DateTime.UtcNow;
        var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<WebBlog.Api.Models.AppUser>();
        foreach (var (email, name, role) in new[] { ("chi@example.test", "Chi", 2), ("an@example.test", "An", 1) })
        {
            var user = new WebBlog.Api.Models.AppUser
            {
                Email = email, NormalizedEmail = email.ToUpperInvariant(), DisplayName = name,
                SearchText = AccountNormalization.BuildSearchText(name, email),
                RoleId = role, IsActive = true, EmailConfirmed = true, Version = 1, CreatedAt = now, UpdatedAt = now
            };
            user.PasswordHash = hasher.HashPassword(user, P11Host.Password);
            db.Users.Add(user);
        }
        await db.SaveChangesAsync();
        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
            new { email = "chi@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (host, host.Client);
    }

    [Theory]
    [InlineData("/api/admin/users")]
    [InlineData("/api/admin/admins")]
    [InlineData("/api/admin/roles")]
    public async Task Invalid_pagination_returns_400_without_overflow(string path)
    {
        var (host, admin) = await StartAsync();
        await using var _ = host;
        foreach (var query in new[]
        {
            "page=0", "page=-1", "pageSize=0", "pageSize=-5", "pageSize=51",
            "page=2147483647&pageSize=50", "page=2147483647&pageSize=2",
            "page=4294967296", "pageSize=99999999999999999999999999999",
            "page=2147483648&pageSize=1"
        })
        {
            var response = await admin.GetAsync(path + "?" + query);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, query + " => " + response.StatusCode + " " + await response.Content.ReadAsStringAsync());
            var payload = await response.Content.ReadFromJsonAsync<Dictionary<string, object>>();
            Assert.Equal("invalid_query", payload!["code"]?.ToString());
        }
    }

    [Theory]
    [InlineData("/api/admin/users")]
    [InlineData("/api/admin/admins")]
    [InlineData("/api/admin/roles")]
    public async Task Valid_boundary_and_beyond_total_pages_return_consistent_contract(string path)
    {
        var (host, admin) = await StartAsync();
        await using var _ = host;
        // offset đúng biên Int32: (2147483647 - 1) * 1 = 2147483646 <= int.MaxValue → 200, rỗng.
        var edge = await admin.GetFromJsonAsync<PageResult<object>>(path + "?page=2147483647&pageSize=1");
        Assert.Empty(edge!.Items);
        Assert.Equal(2147483647, edge.Page);
        Assert.True(edge.TotalPages <= 2);

        foreach (var query in new[] { "page=1&pageSize=1", "page=1&pageSize=50", "page=2&pageSize=1", "page=99&pageSize=10" })
        {
            var result = await admin.GetAsync(path + "?" + query);
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        }
    }
}
