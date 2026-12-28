using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Blog;

/// <summary>
/// Thống kê Blog cho dashboard. B0 chưa có trạng thái/xóa mềm nên đếm mọi bài hiện có;
/// B1 thay bằng truy vấn Published chưa xóa.
/// </summary>
public sealed class BlogStats(BlogDbContext db) : IBlogStats
{
    public Task<int> PublishedPostsAsync(CancellationToken ct) => db.Posts.CountAsync(ct);
}
