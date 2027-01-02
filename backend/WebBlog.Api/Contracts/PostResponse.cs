namespace WebBlog.Api.Contracts;

/// <summary>Thẻ bài viết trên danh sách: không chứa content, canReadFull hay các cột Search*; Author luôn là tên công khai.</summary>
public sealed record PostCardResponse(
    int Id,
    string Title,
    string Excerpt,
    string Author,
    int? AuthorId,
    int CategoryId,
    string CategoryName,
    IReadOnlyList<string> Tags,
    string? ThumbnailUrl,
    DateTime? PublishedAt,
    DateTime UpdatedAt,
    string Status,
    bool IsPremium,
    int Version,
    bool CanEdit,
    bool CanDelete);

/// <summary>Chi tiết bài viết (PostDetail): bổ sung content nullable và canReadFull; Author luôn là tên công khai.</summary>
public sealed record PostResponse(
    int Id,
    string Title,
    string Excerpt,
    string Author,
    int? AuthorId,
    int CategoryId,
    string CategoryName,
    IReadOnlyList<string> Tags,
    string? ThumbnailUrl,
    DateTime? PublishedAt,
    DateTime UpdatedAt,
    string Status,
    bool IsPremium,
    int Version,
    bool CanEdit,
    bool CanDelete,
    string? Content,
    bool CanReadFull);
