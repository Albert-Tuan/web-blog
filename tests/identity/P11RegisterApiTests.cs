using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>P11-03: đăng ký qua API HTTPS thật giữ 201 + phiên + đúng ba field, rồi me/logout/login.</summary>
public sealed class P11RegisterApiTests
{
    [Fact]
    public async Task P11_03_register_keeps_201_session_and_three_fields_then_me_logout_login()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"an-{Guid.NewGuid():N}@example.test";

        var register = await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        host.AssertSessionCookie(register);

        // Đúng ba trường id, email, createdAt (không thêm field vào response F0).
        using var body = System.Text.Json.JsonDocument.Parse(await register.Content.ReadAsStringAsync());
        Assert.Equal(["createdAt", "email", "id"], body.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal(email, body.RootElement.GetProperty("email").GetString());

        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/auth/me")).StatusCode);

        var logout = await host.SendAsync(HttpMethod.Post, "/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);

        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        // Đọc lại bản ghi từ context khác: giá trị khởi tạo P1 đúng như thiết kế.
        await using var db = await host.OpenDbAsync();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
        Assert.Equal(1, user.RoleId);
        Assert.True(user.IsActive);
        Assert.False(user.EmailConfirmed);
        Assert.Equal(1, user.Version);
        Assert.Null(user.DeletedAt);
        Assert.Equal(user.CreatedAt, user.UpdatedAt);
        Assert.Equal(DateTimeKind.Utc, user.CreatedAt.Kind);
        Assert.Equal(DateTimeKind.Utc, user.UpdatedAt.Kind);
        Assert.Equal("Thành viên", user.DisplayName);
        Assert.Equal(SearchKey.From($"Thành viên {email}"), user.SearchText);
        Assert.False(string.IsNullOrEmpty(user.PasswordHash));
    }
}
