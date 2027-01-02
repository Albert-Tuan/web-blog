using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Contracts;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Blog.Contracts;
using WebBlog.Api.Modules.Blog.Models;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Blog.Services;

/// <summary>
/// Optional fault-injection hook for tests (never registered in production) to simulate failures
/// between tag link deletion flush and re-insertion (XB04).
/// </summary>
public interface IBlogWriteFaultHook
{
    void BeforeTagReinsert(int postId);
}

/// <summary>
/// Toàn bộ thao tác ghi của module Blog: CRUD bài viết (tác giả & admin), toggle visibility/premium,
/// CRUD danh mục, CRUD bình luận và ghi thẻ theo thứ tự Position 1..10 trong transaction BEGIN IMMEDIATE.
/// </summary>
public sealed class BlogWriteService(
    BlogWriteTransaction tx,
    BlogHtmlService htmlService,
    TimeProvider timeProvider,
    IBlogWriteFaultHook? faultHook = null)
{
    private DateTime NowUtc => timeProvider.GetUtcNow().UtcDateTime;

    private sealed record NormalizedPostInput(
        string Title,
        string Excerpt,
        string SanitizedContent,
        string PlainText,
        int CategoryId,
        List<(string Name, string NormalizedName)> Tags,
        string? ThumbnailUrl,
        string Status);

    public async Task<BlogResult<PostResponse>> CreatePostAsync(PostRequest request, Actor actor, CancellationToken ct)
    {
        if (actor.Id is not int actorId)
            return BlogResult<PostResponse>.Fail(new(BlogErrorKind.Forbidden, "forbidden", "Bạn cần đăng nhập để viết bài."));

        var (input, validationFailure) = ValidatePostWrite(request, requireVersion: false, allowHiddenStatus: false);
        if (validationFailure is not null) return BlogResult<PostResponse>.Fail(validationFailure);

        var now = NowUtc;

        return await tx.RunAsync(async (db, token) =>
        {
            var category = await db.Set<Category>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == input!.CategoryId, token);
            if (category is null)
            {
                return BlogResult<PostResponse>.Fail(ValidationError("categoryId", "Danh mục không tồn tại."));
            }

            var authorName = await BlogAuthorName.ResolveAsync(db, actor.DisplayName, actorId, token);

            var post = new Post
            {
                AuthorId = actorId,
                Author = authorName,
                Title = input!.Title,
                Excerpt = input.Excerpt,
                Content = input.SanitizedContent,
                CategoryId = input.CategoryId,
                Status = input.Status,
                IsPremium = false,
                ThumbnailUrl = input.ThumbnailUrl,
                PublishedAt = input.Status == PostStatus.Published ? now : null,
                UpdatedAt = now,
                DeletedAt = null,
                Version = 1,
                SearchTitle = SearchKey.From(input.Title),
                SearchExcerpt = SearchKey.From(input.Excerpt),
                SearchContent = SearchKey.From(input.PlainText),
            };

            db.Posts.Add(post);
            await db.SaveChangesAsync(token);

            var tagNames = await ReplacePostTagsAsync(db, post.Id, input.Tags, replaceExisting: false, token);
            return BlogResult<PostResponse>.Ok(ToDetail(post, category.Name, tagNames, actor, adminContext: false));
        }, r => r.Succeeded, ct);
    }

    public async Task<BlogResult<PostResponse>> UpdatePostAsync(
        int id, PostRequest request, Actor actor, bool adminContext, CancellationToken ct)
    {
        if (actor.Id is null)
            return BlogResult<PostResponse>.Fail(new(BlogErrorKind.Forbidden, "forbidden", "Bạn cần đăng nhập."));

        var (input, validationFailure) = ValidatePostWrite(request, requireVersion: true, allowHiddenStatus: adminContext);
        if (validationFailure is not null) return BlogResult<PostResponse>.Fail(validationFailure);

        var now = NowUtc;
        return await tx.RunAsync(async (db, token) =>
        {
            var post = await db.Posts.SingleOrDefaultAsync(p => p.Id == id && p.DeletedAt == null, token);
            if (post is null)
                return BlogResult<PostResponse>.Fail(new(BlogErrorKind.NotFound, "not_found", "Không tìm thấy bài viết."));

            if (!BlogPermissionService.CanEditPost(post, actor, adminContext))
                return BlogResult<PostResponse>.Fail(new(BlogErrorKind.Forbidden, "forbidden", "Bạn không có quyền sửa bài viết này."));

            if (post.Version != request.Version!.Value)
                return BlogResult<PostResponse>.Fail(StaleVersion());

            var category = await db.Set<Category>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == input!.CategoryId, token);
            if (category is null)
                return BlogResult<PostResponse>.Fail(ValidationError("categoryId", "Danh mục không tồn tại."));

            // Đối với Hidden, Admin PUT giữ nguyên trạng thái Hidden (không unhide qua PUT nội dung).
            var nextStatus = post.Status == PostStatus.Hidden
                ? PostStatus.Hidden
                : input!.Status == PostStatus.Hidden
                    ? post.Status
                    : input.Status;

            if (post.Status != PostStatus.Hidden && input!.Status == PostStatus.Hidden)
                return BlogResult<PostResponse>.Fail(ValidationError("status", "Dùng chức năng ẩn/hiện riêng để đổi trạng thái Hidden."));

            post.Title = input!.Title;
            post.Excerpt = input.Excerpt;
            post.Content = input.SanitizedContent;
            post.CategoryId = input.CategoryId;
            post.ThumbnailUrl = input.ThumbnailUrl;
            post.Status = nextStatus;
            if (nextStatus == PostStatus.Published && post.PublishedAt is null)
                post.PublishedAt = now;
            post.UpdatedAt = now;
            post.SearchTitle = SearchKey.From(input.Title);
            post.SearchExcerpt = SearchKey.From(input.Excerpt);
            post.SearchContent = SearchKey.From(input.PlainText);
            post.Version += 1;

            var tagNames = await ReplacePostTagsAsync(db, post.Id, input.Tags, replaceExisting: true, token);
            await db.SaveChangesAsync(token);

            return BlogResult<PostResponse>.Ok(ToDetail(post, category.Name, tagNames, actor, adminContext));
        }, r => r.Succeeded, ct);
    }

    public async Task<BlogResult<bool>> DeletePostAsync(int id, int version, Actor actor, bool adminContext, CancellationToken ct)
    {
        if (version < 1)
            return BlogResult<bool>.Fail(ValidationError("version", "Thiếu version hợp lệ để xóa bài viết."));

        var now = NowUtc;
        return await tx.RunAsync(async (db, token) =>
        {
            var post = await db.Posts.SingleOrDefaultAsync(p => p.Id == id && p.DeletedAt == null, token);
            if (post is null)
                return BlogResult<bool>.Fail(new(BlogErrorKind.NotFound, "not_found", "Không tìm thấy bài viết."));

            if (!BlogPermissionService.CanDeletePost(post, actor, adminContext))
                return BlogResult<bool>.Fail(new(BlogErrorKind.Forbidden, "forbidden", "Bạn không có quyền xóa bài viết này."));

            if (post.Version != version)
                return BlogResult<bool>.Fail(StaleVersion());

            post.DeletedAt = now;
            post.UpdatedAt = now;
            post.Version += 1;
            await db.SaveChangesAsync(token);
            return BlogResult<bool>.Ok(true);
        }, r => r.Succeeded, ct);
    }

    public async Task<BlogResult<PostResponse>> SetVisibilityAsync(int id, SetPostVisibilityRequest request, Actor actor, CancellationToken ct)
    {
        if (request.Version < 1)
            return BlogResult<PostResponse>.Fail(ValidationError("version", "Version phải >= 1."));

        var now = NowUtc;
        return await tx.RunAsync(async (db, token) =>
        {
            var post = await db.Posts.SingleOrDefaultAsync(p => p.Id == id && p.DeletedAt == null, token);
            if (post is null)
                return BlogResult<PostResponse>.Fail(new(BlogErrorKind.NotFound, "not_found", "Không tìm thấy bài viết."));

            if (post.Version != request.Version)
                return BlogResult<PostResponse>.Fail(StaleVersion());

            if (request.Hidden)
            {
                if (post.Status != PostStatus.Published)
                    return BlogResult<PostResponse>.Fail(new(BlogErrorKind.Conflict, "invalid_status", "Chỉ có thể ẩn bài viết đang ở trạng thái Published."));
                post.Status = PostStatus.Hidden;
            }
            else
            {
                if (post.Status != PostStatus.Hidden)
                    return BlogResult<PostResponse>.Fail(new(BlogErrorKind.Conflict, "invalid_status", "Chỉ có thể hiện lại bài viết đang ở trạng thái Hidden."));
                post.Status = PostStatus.Published;
                post.PublishedAt ??= now;
            }

            post.UpdatedAt = now;
            post.Version += 1;
            await db.SaveChangesAsync(token);

            return BlogResult<PostResponse>.Ok(await BuildDetailInTxAsync(db, post, actor, adminContext: true, token));
        }, r => r.Succeeded, ct);
    }

    public async Task<BlogResult<PostResponse>> SetPremiumAsync(int id, SetPostPremiumRequest request, Actor actor, CancellationToken ct)
    {
        if (request.Version < 1)
            return BlogResult<PostResponse>.Fail(ValidationError("version", "Version phải >= 1."));

        var now = NowUtc;
        return await tx.RunAsync(async (db, token) =>
        {
            var post = await db.Posts.SingleOrDefaultAsync(p => p.Id == id && p.DeletedAt == null, token);
            if (post is null)
                return BlogResult<PostResponse>.Fail(new(BlogErrorKind.NotFound, "not_found", "Không tìm thấy bài viết."));

            if (post.Version != request.Version)
                return BlogResult<PostResponse>.Fail(StaleVersion());

            post.IsPremium = request.IsPremium;
            post.UpdatedAt = now;
            post.Version += 1;
            await db.SaveChangesAsync(token);

            return BlogResult<PostResponse>.Ok(await BuildDetailInTxAsync(db, post, actor, adminContext: true, token));
        }, r => r.Succeeded, ct);
    }

    public async Task<BlogResult<CategorySummaryDto>> CreateCategoryAsync(CategoryWriteRequest request, CancellationToken ct)
    {
        var (name, desc, err) = ValidateCategoryWrite(request, requireVersion: false);
        if (err is not null) return BlogResult<CategorySummaryDto>.Fail(err);

        var normalized = SearchKey.From(name);
        var now = NowUtc;
        return await tx.RunAsync(async (db, token) =>
        {
            if (await db.Set<Category>().AsNoTracking().AnyAsync(c => c.NormalizedName == normalized, token))
                return BlogResult<CategorySummaryDto>.Fail(new(BlogErrorKind.Conflict, "duplicate_category", "Tên danh mục đã tồn tại."));

            var category = new Category
            {
                Name = name,
                NormalizedName = normalized,
                Description = desc,
                CreatedAt = now,
                Version = 1,
            };
            db.Set<Category>().Add(category);
            await db.SaveChangesAsync(token);
            return BlogResult<CategorySummaryDto>.Ok(new CategorySummaryDto(category.Id, category.Name, category.Description, 0, category.Version));
        }, r => r.Succeeded, ct);
    }

    public async Task<BlogResult<CategorySummaryDto>> UpdateCategoryAsync(int id, CategoryWriteRequest request, CancellationToken ct)
    {
        var (name, desc, err) = ValidateCategoryWrite(request, requireVersion: true);
        if (err is not null) return BlogResult<CategorySummaryDto>.Fail(err);

        var normalized = SearchKey.From(name);
        return await tx.RunAsync(async (db, token) =>
        {
            var category = await db.Set<Category>().SingleOrDefaultAsync(c => c.Id == id, token);
            if (category is null)
                return BlogResult<CategorySummaryDto>.Fail(new(BlogErrorKind.NotFound, "not_found", "Không tìm thấy danh mục."));

            if (category.Version != request.Version!.Value)
                return BlogResult<CategorySummaryDto>.Fail(StaleVersion());

            if (await db.Set<Category>().AsNoTracking().AnyAsync(c => c.Id != id && c.NormalizedName == normalized, token))
                return BlogResult<CategorySummaryDto>.Fail(new(BlogErrorKind.Conflict, "duplicate_category", "Tên danh mục đã tồn tại."));

            category.Name = name;
            category.NormalizedName = normalized;
            category.Description = desc;
            category.Version += 1;
            await db.SaveChangesAsync(token);

            var count = await db.Posts.CountAsync(p => p.CategoryId == id && p.DeletedAt == null, token);
            return BlogResult<CategorySummaryDto>.Ok(new CategorySummaryDto(category.Id, category.Name, category.Description, count, category.Version));
        }, r => r.Succeeded, ct);
    }

    public async Task<BlogResult<bool>> DeleteCategoryAsync(int id, int version, CancellationToken ct)
    {
        if (version < 1)
            return BlogResult<bool>.Fail(ValidationError("version", "Thiếu version hợp lệ để xóa danh mục."));

        if (id == Category.UncategorizedId)
            return BlogResult<bool>.Fail(new(BlogErrorKind.CategoryProtected, "category_protected",
                "Không thể xóa danh mục mặc định 'Chưa phân loại'."));

        return await tx.RunAsync(async (db, token) =>
        {
            var category = await db.Set<Category>().SingleOrDefaultAsync(c => c.Id == id, token);
            if (category is null)
                return BlogResult<bool>.Fail(new(BlogErrorKind.NotFound, "not_found", "Không tìm thấy danh mục."));

            if (category.Version != version)
                return BlogResult<bool>.Fail(StaleVersion());

            // Kiểm tra cả bài viết đã xóa mềm vì CategoryId là FK RESTRICT.
            if (await db.Posts.AnyAsync(p => p.CategoryId == id, token))
                return BlogResult<bool>.Fail(new(BlogErrorKind.CategoryInUse, "category_in_use",
                    "Danh mục đang có bài viết (bao gồm cả tham chiếu lịch sử). Hãy chuyển các bài viết sang danh mục khác hoặc giữ lại danh mục này."));

            db.Set<Category>().Remove(category);
            await db.SaveChangesAsync(token);
            return BlogResult<bool>.Ok(true);
        }, r => r.Succeeded, ct);
    }

    public async Task<BlogResult<CommentDto>> CreateCommentAsync(int postId, CommentWriteRequest request, Actor actor, CancellationToken ct)
    {
        if (actor.Id is not int userId)
            return BlogResult<CommentDto>.Fail(new(BlogErrorKind.Forbidden, "forbidden", "Bạn cần đăng nhập để bình luận."));

        var body = (request.Body ?? "").Normalize(NormalizationForm.FormC).Trim();
        if (body.Length is < 1 or > 2000)
            return BlogResult<CommentDto>.Fail(ValidationError("body", "Nội dung bình luận phải từ 1 đến 2000 ký tự."));

        var now = NowUtc;

        return await tx.RunAsync(async (db, token) =>
        {
            var postExists = await db.Posts.AsNoTracking()
                .AnyAsync(p => p.Id == postId && p.DeletedAt == null && p.Status == PostStatus.Published, token);
            if (!postExists)
                return BlogResult<CommentDto>.Fail(new(BlogErrorKind.NotFound, "not_found", "Không tìm thấy bài viết."));

            var authorName = await BlogAuthorName.ResolveAsync(db, actor.DisplayName, userId, token);

            var comment = new Comment
            {
                PostId = postId,
                UserId = userId,
                AuthorName = authorName,
                Body = body,
                SearchBody = SearchKey.From(body),
                CreatedAt = now,
                UpdatedAt = now,
                DeletedAt = null,
                Version = 1,
            };

            db.Set<Comment>().Add(comment);
            await db.SaveChangesAsync(token);
            return BlogResult<CommentDto>.Ok(new CommentDto(
                comment.Id, comment.PostId, comment.AuthorName, comment.Body,
                comment.CreatedAt, comment.UpdatedAt, comment.Version,
                CanEdit: true, CanDelete: true));
        }, r => r.Succeeded, ct);
    }

    public async Task<BlogResult<CommentDto>> UpdateCommentAsync(int id, CommentWriteRequest request, Actor actor, CancellationToken ct)
    {
        if (actor.Id is not int userId)
            return BlogResult<CommentDto>.Fail(new(BlogErrorKind.Forbidden, "forbidden", "Bạn cần đăng nhập."));
        if (request.Version is not int expectedVersion || expectedVersion < 1)
            return BlogResult<CommentDto>.Fail(ValidationError("version", "Version phải >= 1."));

        var body = (request.Body ?? "").Normalize(NormalizationForm.FormC).Trim();
        if (body.Length is < 1 or > 2000)
            return BlogResult<CommentDto>.Fail(ValidationError("body", "Nội dung bình luận phải từ 1 đến 2000 ký tự."));

        var now = NowUtc;
        return await tx.RunAsync(async (db, token) =>
        {
            var comment = await db.Set<Comment>().SingleOrDefaultAsync(c => c.Id == id && c.DeletedAt == null, token);
            if (comment is null)
                return BlogResult<CommentDto>.Fail(new(BlogErrorKind.NotFound, "not_found", "Không tìm thấy bình luận."));

            var post = await db.Posts.AsNoTracking()
                .SingleOrDefaultAsync(p => p.Id == comment.PostId && p.DeletedAt == null && p.Status == PostStatus.Published, token);
            if (post is null)
                return BlogResult<CommentDto>.Fail(new(BlogErrorKind.NotFound, "not_found", "Bài viết không còn khả dụng."));

            if (comment.UserId != userId)
                return BlogResult<CommentDto>.Fail(new(BlogErrorKind.Forbidden, "forbidden", "Chỉ tác giả bình luận mới được sửa."));

            if (comment.Version != expectedVersion)
                return BlogResult<CommentDto>.Fail(StaleVersion());

            comment.Body = body;
            comment.SearchBody = SearchKey.From(body);
            comment.UpdatedAt = now;
            comment.Version += 1;
            await db.SaveChangesAsync(token);

            return BlogResult<CommentDto>.Ok(new CommentDto(
                comment.Id, comment.PostId, comment.AuthorName, comment.Body,
                comment.CreatedAt, comment.UpdatedAt, comment.Version,
                CanEdit: true, CanDelete: true));
        }, r => r.Succeeded, ct);
    }

    public async Task<BlogResult<bool>> DeleteCommentAsync(int id, int version, Actor actor, CancellationToken ct)
    {
        if (actor.Id is not int userId)
            return BlogResult<bool>.Fail(new(BlogErrorKind.Forbidden, "forbidden", "Bạn cần đăng nhập."));
        if (version < 1)
            return BlogResult<bool>.Fail(ValidationError("version", "Version phải >= 1."));

        var now = NowUtc;
        return await tx.RunAsync(async (db, token) =>
        {
            var comment = await db.Set<Comment>().SingleOrDefaultAsync(c => c.Id == id && c.DeletedAt == null, token);
            if (comment is null)
                return BlogResult<bool>.Fail(new(BlogErrorKind.NotFound, "not_found", "Không tìm thấy bình luận."));

            var post = await db.Posts.AsNoTracking()
                .SingleOrDefaultAsync(p => p.Id == comment.PostId && p.DeletedAt == null, token);
            if (post is null)
                return BlogResult<bool>.Fail(new(BlogErrorKind.NotFound, "not_found", "Bài viết không còn khả dụng."));

            if (!actor.IsAdmin && post.Status != PostStatus.Published)
                return BlogResult<bool>.Fail(new(BlogErrorKind.NotFound, "not_found", "Bài viết không còn khả dụng."));

            if (!actor.IsAdmin && comment.UserId != userId)
                return BlogResult<bool>.Fail(new(BlogErrorKind.Forbidden, "forbidden", "Bạn không có quyền xóa bình luận này."));

            if (comment.Version != version)
                return BlogResult<bool>.Fail(StaleVersion());

            comment.DeletedAt = now;
            comment.UpdatedAt = now;
            comment.Version += 1;
            await db.SaveChangesAsync(token);
            return BlogResult<bool>.Ok(true);
        }, r => r.Succeeded, ct);
    }

    private async Task<List<string>> ReplacePostTagsAsync(
        BlogDbContext db,
        int postId,
        List<(string Name, string NormalizedName)> normalizedTags,
        bool replaceExisting,
        CancellationToken ct)
    {
        if (replaceExisting)
        {
            var existing = await db.Set<PostTag>().Where(pt => pt.PostId == postId).ToListAsync(ct);
            if (existing.Count > 0)
            {
                db.Set<PostTag>().RemoveRange(existing);
                // Flush trong cùng transaction trước khi chèn lại để tránh xung đột UQ (PostId, Position).
                await db.SaveChangesAsync(ct);
            }
        }

        faultHook?.BeforeTagReinsert(postId);

        if (normalizedTags.Count == 0) return [];

        var resultNames = new List<string>(normalizedTags.Count);
        for (var i = 0; i < normalizedTags.Count; i++)
        {
            var (displayName, key) = normalizedTags[i];
            var tag = await ResolveOrCreateTagAsync(db, displayName, key, ct);
            db.Set<PostTag>().Add(new PostTag
            {
                PostId = postId,
                TagId = tag.Id,
                Position = i + 1,
            });
            resultNames.Add(tag.Name);
        }

        await db.SaveChangesAsync(ct);
        return resultNames;
    }

    private static async Task<Tag> ResolveOrCreateTagAsync(
        BlogDbContext db, string displayName, string normalizedKey, CancellationToken ct)
    {
        var existing = await db.Set<Tag>().SingleOrDefaultAsync(t => t.NormalizedName == normalizedKey, ct);
        if (existing is not null) return existing;

        var tag = new Tag { Name = displayName, NormalizedName = normalizedKey };
        db.Set<Tag>().Add(tag);
        try
        {
            await db.SaveChangesAsync(ct);
            return tag;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            db.Entry(tag).State = EntityState.Detached;
            return await db.Set<Tag>().SingleAsync(t => t.NormalizedName == normalizedKey, ct);
        }
    }

    private (NormalizedPostInput? Input, BlogFailure? Failure) ValidatePostWrite(
        PostRequest request, bool requireVersion, bool allowHiddenStatus)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void AddError(string field, string msg)
        {
            if (!errors.TryGetValue(field, out var list))
            {
                list = [];
                errors[field] = list;
            }
            list.Add(msg);
        }

        var title = (request.Title ?? "").Normalize(NormalizationForm.FormC).Trim();
        if (title.Length is < 1 or > 200)
            AddError("title", "Tiêu đề phải từ 1 đến 200 ký tự.");

        var excerpt = (request.Excerpt ?? "").Normalize(NormalizationForm.FormC).Trim();
        if (excerpt.Length is < 1 or > 500)
            AddError("excerpt", "Tóm tắt phải từ 1 đến 500 ký tự.");

        var rawContent = request.Content ?? "";
        if (rawContent.Length > 100000)
            AddError("content", "Nội dung vượt quá 100000 ký tự.");

        var sanitized = htmlService.Sanitize(rawContent);
        var plainText = htmlService.ExtractPlainText(sanitized);
        if (string.IsNullOrWhiteSpace(plainText))
            AddError("content", "Nội dung bài viết không được trống sau khi lọc HTML.");

        if (request.CategoryId < 1)
            AddError("categoryId", "Danh mục không hợp lệ.");

        var status = string.IsNullOrWhiteSpace(request.Status) ? PostStatus.Draft : request.Status.Trim();
        if (!PostStatus.IsValidWriteStatus(status) && !(allowHiddenStatus && status == PostStatus.Hidden))
            AddError("status", "Trạng thái bài viết phải là Draft hoặc Published.");

        string? thumbnailUrl = null;
        if (!string.IsNullOrWhiteSpace(request.ThumbnailUrl))
        {
            thumbnailUrl = BlogHtmlService.NormalizeThumbnailUrl(request.ThumbnailUrl);
            if (thumbnailUrl is null)
                AddError("thumbnailUrl", "Ảnh minh họa phải là đường dẫn /api/media/images/... hoặc URL http/https hợp lệ (không nhận SVG/data URI).");
        }

        if (requireVersion && request.Version is not >= 1)
            AddError("version", "Thiếu version hợp lệ để cập nhật.");

        var normalizedTags = new List<(string Name, string NormalizedName)>();
        if (request.Tags is null)
        {
            AddError("tags", "Danh sách thẻ không được null.");
        }
        else
        {
            if (request.Tags.Count > 10)
                AddError("tags", "Mỗi bài viết tối đa 10 thẻ.");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rawTag in request.Tags)
            {
                if (rawTag is null)
                {
                    AddError("tags", "Thẻ không được null.");
                    continue;
                }
                var display = rawTag.Normalize(NormalizationForm.FormC).Trim();
                if (display.Length is < 1 or > 40)
                {
                    AddError("tags", "Mỗi thẻ phải từ 1 đến 40 ký tự sau khi bỏ khoảng trắng.");
                    continue;
                }
                var key = SearchKey.From(display);
                if (!seen.Add(key))
                {
                    AddError("tags", $"Thẻ '{display}' bị trùng sau chuẩn hóa.");
                    continue;
                }
                normalizedTags.Add((display, key));
            }
        }

        if (errors.Count > 0)
        {
            var dict = errors.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
            return (null, new BlogFailure(BlogErrorKind.Validation, "validation_error", "Dữ liệu bài viết không hợp lệ.", dict));
        }

        return (new NormalizedPostInput(title, excerpt, sanitized, plainText, request.CategoryId, normalizedTags, thumbnailUrl, status), null);
    }

    private static (string Name, string Description, BlogFailure? Failure) ValidateCategoryWrite(
        CategoryWriteRequest request, bool requireVersion)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void AddError(string field, string msg)
        {
            if (!errors.TryGetValue(field, out var list))
            {
                list = [];
                errors[field] = list;
            }
            list.Add(msg);
        }

        var name = (request.Name ?? "").Normalize(NormalizationForm.FormC).Trim();
        if (name.Length is < 2 or > 80)
            AddError("name", "Tên danh mục phải từ 2 đến 80 ký tự.");

        var description = (request.Description ?? "").Normalize(NormalizationForm.FormC).Trim();
        if (description.Length > 300)
            AddError("description", "Mô tả danh mục tối đa 300 ký tự.");

        if (requireVersion && request.Version is not >= 1)
            AddError("version", "Thiếu version hợp lệ để cập nhật danh mục.");

        if (errors.Count > 0)
        {
            var dict = errors.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
            return ("", "", new BlogFailure(BlogErrorKind.Validation, "validation_error", "Dữ liệu danh mục không hợp lệ.", dict));
        }

        return (name, description, null);
    }

    private static async Task<PostResponse> BuildDetailInTxAsync(
        BlogDbContext db, Post post, Actor actor, bool adminContext, CancellationToken ct)
    {
        var categoryName = await db.Set<Category>().AsNoTracking()
            .Where(c => c.Id == post.CategoryId)
            .Select(c => c.Name)
            .SingleOrDefaultAsync(ct) ?? Category.UncategorizedName;
        var tags = await db.Set<PostTag>().AsNoTracking()
            .Where(pt => pt.PostId == post.Id)
            .OrderBy(pt => pt.Position)
            .Select(pt => pt.Tag!.Name)
            .ToListAsync(ct);
        var publicAuthor = await BlogAuthorName.ResolveAsync(db, post.Author, post.AuthorId, ct);
        return ToDetail(post, publicAuthor, categoryName, tags, actor, adminContext);
    }

    private static PostResponse ToDetail(
        Post post, string categoryName, IReadOnlyList<string> tags, Actor actor, bool adminContext) =>
        ToDetail(post, BlogAuthorName.Resolve(post.Author, post.AuthorId, null), categoryName, tags, actor, adminContext);

    private static PostResponse ToDetail(
        Post post, string publicAuthor, string categoryName, IReadOnlyList<string> tags, Actor actor, bool adminContext)
    {
        var canMutate = BlogPermissionService.CanEditPost(post, actor, adminContext);
        return new PostResponse(
            post.Id, post.Title, post.Excerpt, publicAuthor, post.AuthorId,
            post.CategoryId, categoryName, tags, post.ThumbnailUrl,
            post.PublishedAt, post.UpdatedAt, post.Status, post.IsPremium, post.Version,
            canMutate, canMutate, post.Content, CanReadFull: true);
    }

    private static BlogFailure ValidationError(string field, string message) =>
        new(BlogErrorKind.Validation, "validation_error", message, new Dictionary<string, string[]> { [field] = [message] });

    private static BlogFailure StaleVersion() =>
        new(BlogErrorKind.StaleVersion, "stale_version", "Dữ liệu đã được cập nhật ở nơi khác. Vui lòng tải lại trước khi lưu.");
}
