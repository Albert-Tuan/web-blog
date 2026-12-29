namespace WebBlog.Api.Modules.Blog.Models;

/// <summary>Trạng thái vòng đời của bài viết: Draft, Published hoặc Hidden.</summary>
public static class PostStatus
{
    public const string Draft = "Draft";
    public const string Published = "Published";
    public const string Hidden = "Hidden";

    public static bool IsValidWriteStatus(string? status) => status is Draft or Published;
    public static bool IsValidFilterStatus(string? status) => status is Draft or Published or Hidden;
}
