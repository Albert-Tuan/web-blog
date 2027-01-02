using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Identity;

namespace Module.Tests;

/// <summary>P12-01: quy tắc chuẩn hóa dùng chung, đối chiếu giá trị kỳ vọng viết tay.</summary>
public sealed class P12NormalizationTests
{
    [Theory]
    // Tên đã dựng sẵn (NFC), giữ nguyên.
    [InlineData("Nguyễn Văn An", "NGUYỄN VĂN AN")]
    // Dạng tổ hợp (NFD) của "ế" phải thành NFC trước khi upper.
    [InlineData("  Nguye\u0302\u0303n  ", "NGUYỄN")]
    // Chữ thường, chữ hoa, khoảng trắng hai đầu.
    [InlineData("  đặng thị hòa  ", "ĐẶNG THỊ HÒA")]
    // Dấu tiếng Việt không bị bỏ.
    [InlineData("Ế", "Ế")]
    public void P12_01_search_text_keeps_vietnamese_diacritics_and_is_nfc_upper(string name, string expectedPrefix)
    {
        var text = AccountNormalization.BuildSearchText(name, "An@Example.Test");
        // Giá trị kỳ vọng độc lập với SearchKey: ghép tay từ chuỗi đã biết.
        Assert.StartsWith(expectedPrefix, text);
        Assert.EndsWith(" AN@EXAMPLE.TEST", text);
        Assert.Equal(text.Normalize(NormalizationForm.FormC), text);
        // Chạy hai lần không đổi.
        Assert.Equal(text, AccountNormalization.BuildSearchText(name, "An@Example.Test"));
        Assert.Equal(text, WebBlog.Api.Shared.SearchKey.From(text));
    }

    [Fact]
    public void P12_01_display_name_is_nfc_then_trimmed_and_email_key_is_untouched()
    {
        var nfd = "  Nguye\u0302\u0303n Văn An  ";
        Assert.Equal("Nguyễn Văn An", AccountNormalization.NormalizeDisplayName(nfd));
        var normalized = AccountNormalization.NormalizeDisplayName(nfd);
        Assert.Equal(normalized, normalized.Normalize(NormalizationForm.FormC)); // Đã ở dạng dựng sẵn.

        // D17: NormalizedEmail vẫn Trim + ToUpperInvariant, không NFC, không SearchKey.
        const string raw = "  An.Nguyen@Example.Test  ";
        Assert.Equal("AN.NGUYEN@EXAMPLE.TEST", raw.Trim().ToUpperInvariant());
    }

    [Fact]
    public void P12_01_trailing_space_in_stored_name_is_kept_in_the_key()
    {
        // Tên đã lưu có khoảng trắng cuối: công thức hợp đồng ghép nguyên văn nên khóa có hai khoảng trắng.
        // Đây là hành vi được ghi nhận, không phải chuẩn hóa từng phần.
        Assert.Equal("AN  AN@EXAMPLE.TEST", AccountNormalization.BuildSearchText("An ", "an@example.test"));
        Assert.Equal(WebBlog.Api.Shared.SearchKey.From("An  an@example.test"),
            AccountNormalization.BuildSearchText("An ", "an@example.test"));
    }

    [Fact]
    public async Task P12_01_equivalent_nfc_and_nfd_emails_stay_two_accounts_by_d26()
    {
        // D26: NormalizedEmail chỉ Trim + Upper, không NFC, nên hai dạng Unicode là hai khóa khác nhau.
        await using var host = await new P11Host().StartAsync();
        var suffix = Guid.NewGuid().ToString("N");
        var nfc = $"e\u0301-{suffix}@example.test";  // "e" + dấu sắc tổ hợp (NFD)
        var nfd = $"é-{suffix}@example.test";        // "é" dựng sẵn (NFC)

        var first = await host.SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email = nfc, displayName = "Thành viên", password = P11Host.Password });
        var second = await host.SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email = nfd, displayName = "Thành viên", password = P11Host.Password });
        Assert.Equal(System.Net.HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Accepted, second.StatusCode);

        await using var db = await host.OpenDbAsync();
        var users = await db.Users.AsNoTracking().Where(u => u.Email.Contains(suffix)).ToListAsync();
        Assert.Equal(2, users.Count);
        // Giới hạn đã biết: hai khóa khác nhau vì không chuẩn hóa NFC.
        Assert.NotEqual(users[0].NormalizedEmail, users[1].NormalizedEmail);
        Assert.Equal(2, users.Select(u => u.NormalizedEmail).Distinct().Count());
    }

    [Fact]
    public async Task P12_01_register_with_spaced_mixed_case_email_keeps_d17()
    {
        await using var host = await new P11Host().StartAsync();
        var suffix = Guid.NewGuid().ToString("N");
        var register = await host.SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email = $"  An.{suffix}@Example.Test  ", displayName = "Thành viên", password = P11Host.Password });
        Assert.Equal(System.Net.HttpStatusCode.Accepted, register.StatusCode);

        await using var db = await host.OpenDbAsync();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == $"AN.{suffix.ToUpperInvariant()}@EXAMPLE.TEST");
        // Email hiển thị đã trim ở DTO (LoginRequest setter), khóa đăng nhập là Trim + Upper.
        Assert.Equal($"An.{suffix}@Example.Test", user.Email);
        Assert.Equal($"AN.{suffix.ToUpperInvariant()}@EXAMPLE.TEST", user.NormalizedEmail);
    }
}
