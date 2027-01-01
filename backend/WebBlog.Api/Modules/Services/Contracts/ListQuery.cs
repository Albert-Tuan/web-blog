using System.ComponentModel.DataAnnotations;

namespace WebBlog.Api.Modules.Services;

/// <summary>Phần chung của mọi danh sách: trang, từ khóa, khoảng ngày và chiều sắp xếp.</summary>
public abstract class ListQuery : IValidatableObject
{
    [Range(1, 1_000_000, ErrorMessage = "Trang không hợp lệ.")]
    public int Page { get; set; } = 1;

    [Range(1, 50, ErrorMessage = "Mỗi trang từ 1 đến 50 mục.")]
    public int PageSize { get; set; } = 10;

    [StringLength(100, ErrorMessage = "Từ khóa tối đa 100 ký tự.")]
    public string? Search { get; set; }

    /// <summary>Ngày theo UTC, tính cả ngày đầu và ngày cuối.</summary>
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }

    [AllowedValues("asc", "desc", ErrorMessage = "Chiều sắp xếp không hợp lệ.")]
    public string SortOrder { get; set; } = "desc";

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (FromDate > ToDate)
            yield return new ValidationResult("Từ ngày phải trước hoặc bằng đến ngày.", [nameof(FromDate)]);
        if (ToDate == DateOnly.MaxValue)
            yield return new ValidationResult("Đến ngày không hợp lệ.", [nameof(ToDate)]);
    }

    /// <summary>Đầu ngày FromDate; không chọn thì lấy từ đầu.</summary>
    internal DateTime FromUtc => (FromDate ?? DateOnly.MinValue).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    /// <summary>Đầu ngày sau ToDate (không tính mốc này); không chọn thì lấy đến hết.</summary>
    internal DateTime EndUtc => ToDate is { } toDate
        ? toDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
        : DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
}
