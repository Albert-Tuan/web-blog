using WebBlog.Api.Models;
using WebBlog.Api.Modules.Blog.Models;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Blog.Services;

/// <summary>
/// Kiểm tra quyền đọc toàn văn (chỉ gọi IPremiumReader khi thực sự cần; lỗi reader → 503)
/// và quyền sửa/xóa bài viết theo đúng ma trận vai trò B2.
/// </summary>
public sealed class BlogPermissionService(IPremiumReader premiumReader, TimeProvider timeProvider)
{
    public DateTime NowUtc => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<(bool? Allowed, BlogFailure? Failure)> CanReadFullAsync(
        Post post, Actor actor, CancellationToken ct)
    {
        if (!post.IsPremium) return (true, null);
        if (actor.IsAdmin) return (true, null);
        if (actor.Id is int actorId && post.AuthorId == actorId) return (true, null);
        if (actor.Id is not int userId) return (false, null);

        return await HasActivePremiumAsync(userId, ct);
    }

    public async Task<(bool? Allowed, BlogFailure? Failure)> HasActivePremiumAsync(int userId, CancellationToken ct)
    {
        try
        {
            var now = NowUtc;
            var until = await premiumReader.ActiveUntilAsync(userId, now, ct);
            // Đọc được trước thời điểm hết hạn; ngay đúng thời điểm hết hạn (until == now) chỉ còn preview.
            return (until.HasValue && until.Value > now, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return (null, new BlogFailure(
                BlogErrorKind.ServiceUnavailable,
                "premium_reader_unavailable",
                "Không thể xác minh quyền đọc bài viết chuyên sâu lúc này. Vui lòng thử lại sau."));
        }
    }

    public static bool CanEditPost(Post post, Actor actor, bool adminContext = false)
    {
        if (post.DeletedAt is not null) return false;
        if (adminContext && actor.IsAdmin) return true;
        if (actor.IsAdmin) return true;
        if (actor.Id is not int userId || post.AuthorId != userId) return false;
        return !post.IsPremium && post.Status != PostStatus.Hidden;
    }

    public static bool CanDeletePost(Post post, Actor actor, bool adminContext = false) =>
        CanEditPost(post, actor, adminContext);
}
