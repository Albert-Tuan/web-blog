namespace WebBlog.Api.Modules.Blog.Models;

/// <summary>Bình luận văn bản thuần dưới bài viết, hỗ trợ xóa mềm và Version optimistic concurrency.</summary>
public class Comment
{
    public int Id { get; set; }
    public int PostId { get; set; }
    public int UserId { get; set; }
    public string AuthorName { get; set; } = "";
    public string Body { get; set; } = "";
    public string SearchBody { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public int Version { get; set; } = 1;
}
