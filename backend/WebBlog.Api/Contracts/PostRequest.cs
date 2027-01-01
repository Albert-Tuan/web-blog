namespace WebBlog.Api.Contracts;

/// <summary>DTO ghi bài viết (PostWrite). Không nhận AuthorId, Author, IsPremium hay Timestamps từ client.</summary>
public class PostRequest
{
    public string Title { get; set; } = "";
    public string Excerpt { get; set; } = "";
    public string Content { get; set; } = "";
    public int CategoryId { get; set; } = 1;
    public List<string> Tags { get; set; } = [];
    public string? ThumbnailUrl { get; set; }
    public string Status { get; set; } = "Draft";
    public int? Version { get; set; }
}
