namespace WebBlog.Api.Shared;

/// <summary>Kết quả phân trang dùng chung cho các màn danh sách.</summary>
public sealed record PageResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalItems, int TotalPages);
