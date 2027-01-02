using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Blog.Models;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Blog;

/// <summary>Thống kê Blog cho dashboard: đếm bài Published chưa xóa mềm (bao gồm Premium).</summary>
public sealed class BlogStats(BlogDbContext db) : IBlogStats
{
    public Task<int> PublishedPostsAsync(CancellationToken ct) =>
        db.Posts.CountAsync(p => p.Status == PostStatus.Published && p.DeletedAt == null, ct);
}
