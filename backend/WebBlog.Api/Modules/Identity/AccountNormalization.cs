using System.Text;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Chuẩn hóa dữ liệu hồ sơ dùng chung cho đăng ký và backfill.
/// D17: tên hiển thị khi ghi mới là NFC rồi Trim; SearchText = SearchKey.From(tên + " " + email).
/// Không dùng hàm này cho khóa đăng nhập email (NormalizedEmail vẫn Trim + ToUpperInvariant).
/// </summary>
public static class AccountNormalization
{
    public static string NormalizeDisplayName(string displayName) =>
        displayName.Normalize(NormalizationForm.FormC).Trim();

    /// <summary>
    /// Công thức hợp đồng nguyên văn: ghép tên và email rồi để SearchKey chuẩn hóa/toàn bộ chuỗi.
    /// Không trim riêng từng phần; tên lưu sẵn có khoảng trắng cuối vẫn cho khoảng trắng đôi trong khóa
    /// (đã có test ghi nhận). Tên khi ghi mới đã được NormalizeDisplayName trước khi lưu.
    /// </summary>
    public static string BuildSearchText(string displayName, string email) =>
        SearchKey.From($"{displayName} {email}");
}
