using System.ComponentModel.DataAnnotations;

namespace WebBlog.Api.Modules.Services;

/// <summary>Dữ liệu form liên hệ. Cắt khoảng trắng hai đầu trước khi kiểm tra độ dài.</summary>
public class CreateContactRequest
{
    private string name = "", email = "", subject = "", message = "";

    [TextLength(2, 80, ErrorMessage = "Tên phải từ 2 đến 80 ký tự.")]
    public string Name { get => name; set => name = value?.Trim() ?? ""; }

    [TextLength(1, 254, ErrorMessage = "Vui lòng nhập email, tối đa 254 ký tự.")]
    [EmailAddress(ErrorMessage = "Email không hợp lệ.")]
    public string Email { get => email; set => email = value?.Trim() ?? ""; }

    [TextLength(3, 150, ErrorMessage = "Chủ đề phải từ 3 đến 150 ký tự.")]
    public string Subject { get => subject; set => subject = value?.Trim() ?? ""; }

    [TextLength(10, 3000, ErrorMessage = "Nội dung phải từ 10 đến 3000 ký tự.")]
    public string Message { get => message; set => message = value?.Trim() ?? ""; }
}

/// <summary>Admin đổi trạng thái; Version là bản mà Admin đang xem.</summary>
public class UpdateContactStatusRequest
{
    [AllowedValues(ContactStatus.New, ContactStatus.Read, ContactStatus.Resolved, ErrorMessage = "Trạng thái không hợp lệ.")]
    public string Status { get; set; } = "";

    [Range(1, int.MaxValue, ErrorMessage = "Thiếu phiên bản dữ liệu.")]
    public int Version { get; set; }
}

/// <summary>Tham số danh sách liên hệ: tìm kiếm, lọc, sắp xếp, phân trang.</summary>
public class ContactQuery : IValidatableObject
{
    [Range(1, 1_000_000, ErrorMessage = "Trang không hợp lệ.")]
    public int Page { get; set; } = 1;

    [Range(1, 50, ErrorMessage = "Mỗi trang từ 1 đến 50 mục.")]
    public int PageSize { get; set; } = 10;

    [StringLength(100, ErrorMessage = "Từ khóa tối đa 100 ký tự.")]
    public string? Search { get; set; }

    [AllowedValues(null, ContactStatus.New, ContactStatus.Read, ContactStatus.Resolved, ErrorMessage = "Trạng thái không hợp lệ.")]
    public string? Status { get; set; }

    /// <summary>Ngày theo UTC, tính cả ngày đầu và ngày cuối.</summary>
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }

    [AllowedValues("createdAt", "name", "status", ErrorMessage = "Cột sắp xếp không hợp lệ.")]
    public string SortBy { get; set; } = "createdAt";

    [AllowedValues("asc", "desc", ErrorMessage = "Chiều sắp xếp không hợp lệ.")]
    public string SortOrder { get; set; } = "desc";

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (FromDate > ToDate)
            yield return new ValidationResult("Từ ngày phải trước hoặc bằng đến ngày.", [nameof(FromDate)]);
        if (ToDate == DateOnly.MaxValue)
            yield return new ValidationResult("Đến ngày không hợp lệ.", [nameof(ToDate)]);
    }
}

/// <summary>
/// Đếm độ dài giống hàm length() của SQLite: emoji tính một ký tự, không nhận ký tự rỗng \0.
/// Nhờ vậy dữ liệu qua được bước này thì không bị CHECK của bảng từ chối.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class TextLengthAttribute(int min, int max) : ValidationAttribute
{
    public override bool IsValid(object? value) =>
        value is string text && !text.Contains('\0')
        && text.Length <= max && text.EnumerateRunes().Count() >= min;
}
