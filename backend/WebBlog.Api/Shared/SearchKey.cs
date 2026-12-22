using System.Text;

namespace WebBlog.Api.Shared;

/// <summary>
/// Khóa tìm kiếm dùng chung cho mọi module.
/// Quy ước (docs/contract/backend-contract.md): NFC → Trim → ToUpperInvariant → NFC.
/// Bước NFC đầu tiên gộp dấu tổ hợp; bước NFC cuối đảm bảo kết quả luôn ở dạng dựng sẵn,
/// vì ToUpperInvariant có thể trả về dạng tổ hợp. Không bỏ dấu tiếng Việt.
/// </summary>
public static class SearchKey
{
    public static string From(string input) =>
        input.Normalize(NormalizationForm.FormC)
            .Trim()
            .ToUpperInvariant()
            .Normalize(NormalizationForm.FormC);
}
