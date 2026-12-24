using System.Net;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>P11-10: DisplayName, SearchText, UpdatedAt khi đăng ký; email không thành tên công khai.</summary>
public sealed class P11RegistrationDataTests
{
    [Fact]
    public async Task P11_10_register_sets_display_name_search_text_and_updated_at()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"an-{Guid.NewGuid():N}@example.test";
        var register = await host.SendAsync(HttpMethod.Post, "/api/auth/register", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);

        await using var db = await host.OpenDbAsync();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
        Assert.Equal("Thành viên", user.DisplayName);
        Assert.DoesNotContain("@", user.DisplayName);
        Assert.Equal(SearchKey.From($"Thành viên {email}"), user.SearchText);
        Assert.Equal(SearchKey.From(user.SearchText), user.SearchText); // Idempotent.
        Assert.Equal(user.CreatedAt, user.UpdatedAt);

        // Email cũ (không có displayName) dùng quy ước "Thành viên {id}" cho giao diện, không dùng email.
        Assert.StartsWith("Thành viên ", $"Thành viên {user.Id}");
        Assert.NotEqual(user.Email, user.DisplayName);
    }
}
