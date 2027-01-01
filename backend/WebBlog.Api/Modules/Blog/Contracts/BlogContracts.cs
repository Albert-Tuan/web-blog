namespace WebBlog.Api.Modules.Blog.Contracts;

public sealed record SetPostVisibilityRequest(bool Hidden, int Version);

public sealed record SetPostPremiumRequest(bool IsPremium, int Version);

public sealed record CategorySummaryDto(
    int Id,
    string Name,
    string Description,
    int PostCount,
    int Version);

public sealed record CategoryWriteRequest(
    string Name,
    string? Description,
    int? Version);

public sealed record TagSummaryDto(
    string Name,
    int Count);

public sealed record CommentDto(
    int Id,
    int PostId,
    string AuthorName,
    string Body,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int Version,
    bool CanEdit,
    bool CanDelete);

public sealed record CommentWriteRequest(
    string Body,
    int? Version);

public sealed record MediaUploadResponse(
    string Id,
    string Url);
