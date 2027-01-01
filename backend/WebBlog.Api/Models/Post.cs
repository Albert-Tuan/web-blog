using WebBlog.Api.Modules.Blog.Models;

namespace WebBlog.Api.Models;

public class Post
{
    public int Id { get; set; }
    public int? AuthorId { get; set; }
    public string Title { get; set; } = "";
    public string Excerpt { get; set; } = "";
    public string Content { get; set; } = "";
    public string Author { get; set; } = "";
    public DateTime? PublishedAt { get; set; }
    public int CategoryId { get; set; } = Category.UncategorizedId;
    public string Status { get; set; } = PostStatus.Draft;
    public bool IsPremium { get; set; }
    public string? ThumbnailUrl { get; set; }
    public string SearchTitle { get; set; } = "";
    public string SearchExcerpt { get; set; } = "";
    public string SearchContent { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public int Version { get; set; } = 1;

    public ICollection<PostTag> PostTags { get; set; } = [];
}
