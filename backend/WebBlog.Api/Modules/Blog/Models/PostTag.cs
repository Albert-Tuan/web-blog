using WebBlog.Api.Models;

namespace WebBlog.Api.Modules.Blog.Models;

/// <summary>Liên kết có thứ tự (Position 1..10) giữa bài viết và thẻ dùng chung.</summary>
public class PostTag
{
    public int PostId { get; set; }
    public int TagId { get; set; }
    public int Position { get; set; }

    public Post? Post { get; set; }
    public Tag? Tag { get; set; }
}
