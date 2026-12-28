namespace WebBlog.Api.Shared;

/// <summary>Thống kê bài viết phục vụ dashboard. TV2 hiện thực trong BlogModule.</summary>
public interface IBlogStats
{
    Task<int> PublishedPostsAsync(CancellationToken ct);
}
