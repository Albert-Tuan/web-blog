using System.Globalization;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Contracts;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Blog.Contracts;
using WebBlog.Api.Modules.Blog.Models;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Blog.Services;

/// <summary>
/// Phân tích/kiểm tra tham số danh sách (page, pageSize 1..50, search <= 100, filter, whitelist sortBy)
/// và thực thi truy vấn phân trang trên SQLite sau khi đã áp quyền và bộ lọc.
/// </summary>
public sealed class BlogQueryService(BlogDbContext db, BlogPermissionService permissions)
{
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 50;
    private const int MaxSearchLength = 100;

    public sealed record BadQuery(string Field, string Message);

    public sealed record PostListQuery(
        int Page, int PageSize, string? Search, int? CategoryId, string? Tag,
        bool? IsPremium, string? Status, string SortBy, string SortOrder);

    public sealed record CategoryListQuery(
        int Page, int PageSize, string? Search, bool? HasPosts, string SortBy, string SortOrder);

    public sealed record TagListQuery(
        int Page, int PageSize, string? Search, int? MinCount, string SortBy, string SortOrder);

    public sealed record CommentListQuery(
        int Page, int PageSize, string? Search, DateTime? FromDateUtc, bool? Mine,
        int? PostId, string SortBy, string SortOrder);

    private static readonly string[] PublicPostSorts = ["publishedAt", "title"];
    private static readonly string[] ManagePostSorts = ["updatedAt", "title", "publishedAt"];
    private static readonly string[] CategorySorts = ["name", "postCount"];
    private static readonly string[] TagSorts = ["count", "name"];
    private static readonly string[] CommentSorts = ["createdAt", "updatedAt"];

    public static PostListQuery? ParsePosts(IQueryCollection q, bool allowStatus, out BadQuery? bad)
    {
        bad = null;
        if (!TryPaging(q, out var page, out var pageSize, out bad)) return null;
        var allowedSorts = allowStatus ? ManagePostSorts : PublicPostSorts;
        var defaultSort = allowStatus ? "updatedAt" : "publishedAt";
        if (!TrySort(q, allowedSorts, defaultSort, "desc", out var sortBy, out var sortOrder, out bad)) return null;
        if (!TrySearch(q, out var search, out bad)) return null;
        if (!TryPositiveInt(q, "categoryId", out var categoryId, out bad)) return null;
        if (!TryBool(q, "isPremium", out var isPremium, out bad)) return null;

        string? tag = null;
        if (q.TryGetValue("tag", out var tagVal))
        {
            var raw = tagVal.ToString().Trim();
            if (raw.Length > 40) { bad = new BadQuery("tag", "Tham số 'tag' tối đa 40 ký tự."); return null; }
            tag = raw.Length == 0 ? null : raw;
        }

        string? status = null;
        if (q.TryGetValue("status", out var statusVal))
        {
            if (!allowStatus) { bad = new BadQuery("status", "Tham số 'status' không hợp lệ trên danh sách công khai."); return null; }
            var raw = statusVal.ToString().Trim();
            if (raw.Length > 0 && !PostStatus.IsValidFilterStatus(raw))
            {
                bad = new BadQuery("status", "Tham số 'status' phải là Draft, Published hoặc Hidden.");
                return null;
            }
            status = raw.Length == 0 ? null : raw;
        }

        return new PostListQuery(page, pageSize, search, categoryId, tag, isPremium, status, sortBy, sortOrder);
    }

    public static CategoryListQuery? ParseCategories(IQueryCollection q, out BadQuery? bad)
    {
        bad = null;
        if (!TryPaging(q, out var page, out var pageSize, out bad)) return null;
        var sortByCandidate = q.TryGetValue("sortBy", out var sb) ? sb.ToString().Trim() : "";
        var defaultOrder = sortByCandidate == "postCount" ? "desc" : "asc";
        if (!TrySort(q, CategorySorts, "name", defaultOrder, out var sortBy, out var sortOrder, out bad)) return null;
        if (!TrySearch(q, out var search, out bad)) return null;
        if (!TryBool(q, "hasPosts", out var hasPosts, out bad)) return null;
        return new CategoryListQuery(page, pageSize, search, hasPosts, sortBy, sortOrder);
    }

    public static TagListQuery? ParseTags(IQueryCollection q, out BadQuery? bad)
    {
        bad = null;
        if (!TryPaging(q, out var page, out var pageSize, out bad)) return null;
        var sortByCandidate = q.TryGetValue("sortBy", out var sb) ? sb.ToString().Trim() : "";
        var defaultOrder = sortByCandidate == "name" ? "asc" : "desc";
        if (!TrySort(q, TagSorts, "count", defaultOrder, out var sortBy, out var sortOrder, out bad)) return null;
        if (!TrySearch(q, out var search, out bad)) return null;
        if (!TryNonNegativeInt(q, "minCount", out var minCount, out bad)) return null;
        return new TagListQuery(page, pageSize, search, minCount, sortBy, sortOrder);
    }

    public static CommentListQuery? ParseComments(IQueryCollection q, bool adminMode, out BadQuery? bad)
    {
        bad = null;
        if (!TryPaging(q, out var page, out var pageSize, out bad)) return null;
        if (!TrySort(q, CommentSorts, "createdAt", "desc", out var sortBy, out var sortOrder, out bad)) return null;
        if (!TrySearch(q, out var search, out bad)) return null;
        if (!TryUtcDate(q, "fromDate", out var fromDateUtc, out bad)) return null;

        bool? mine = null;
        int? postId = null;
        if (!adminMode)
        {
            if (!TryBool(q, "mine", out mine, out bad)) return null;
            if (q.ContainsKey("postId")) { bad = new BadQuery("postId", "Tham số 'postId' không hợp lệ trên danh sách bài viết."); return null; }
        }
        else
        {
            if (!TryPositiveInt(q, "postId", out postId, out bad)) return null;
            if (q.ContainsKey("mine")) { bad = new BadQuery("mine", "Tham số 'mine' không hợp lệ trên màn quản trị."); return null; }
        }

        return new CommentListQuery(page, pageSize, search, fromDateUtc, mine, postId, sortBy, sortOrder);
    }

    public async Task<BlogResult<PageResult<PostCardResponse>>> QueryPublicPostsAsync(
        PostListQuery q, Actor actor, CancellationToken ct)
    {
        var searchKey = q.Search is null ? null : SearchKey.From(q.Search);
        var hasPremium = false;

        // Chỉ gọi IPremiumReader khi người dùng thường đã đăng nhập thực sự tìm kiếm và có thể khớp bài Premium của người khác.
        if (searchKey is not null && !actor.IsAdmin && actor.Id is int userId && q.IsPremium != false)
        {
            var (allowed, failure) = await permissions.HasActivePremiumAsync(userId, ct);
            if (failure is not null) return BlogResult<PageResult<PostCardResponse>>.Fail(failure);
            hasPremium = allowed == true;
        }

        var query = db.Posts.AsNoTracking()
            .Where(p => p.DeletedAt == null && p.Status == PostStatus.Published);

        if (q.CategoryId is int catId) query = query.Where(p => p.CategoryId == catId);
        if (q.IsPremium is bool prem) query = query.Where(p => p.IsPremium == prem);
        if (q.Tag is not null)
        {
            var tagKey = SearchKey.From(q.Tag);
            query = query.Where(p => db.Set<PostTag>().Any(pt => pt.PostId == p.Id && pt.Tag!.NormalizedName == tagKey));
        }

        if (searchKey is not null)
        {
            var isAdmin = actor.IsAdmin;
            var actorId = actor.Id;
            query = query.Where(p =>
                p.SearchTitle.Contains(searchKey)
                || p.SearchExcerpt.Contains(searchKey)
                || ((isAdmin || !p.IsPremium || (actorId != null && p.AuthorId == actorId) || hasPremium)
                    && p.SearchContent.Contains(searchKey)));
        }

        return BlogResult<PageResult<PostCardResponse>>.Ok(
            await ExecutePostPageAsync(query, q, actor, adminContext: false, ct));
    }

    public async Task<PageResult<PostCardResponse>> QueryScopedPostsAsync(
        PostListQuery q, Actor actor, bool adminContext, CancellationToken ct)
    {
        var searchKey = q.Search is null ? null : SearchKey.From(q.Search);
        if (searchKey is not null) await BlogSqliteFunctions.EnsureRegisteredAsync(db, ct);

        var query = db.Posts.AsNoTracking().Where(p => p.DeletedAt == null);
        if (!adminContext)
            query = query.Where(p => p.AuthorId == actor.Id);

        if (q.Status is not null) query = query.Where(p => p.Status == q.Status);
        if (q.CategoryId is int catId) query = query.Where(p => p.CategoryId == catId);
        if (q.IsPremium is bool prem) query = query.Where(p => p.IsPremium == prem);
        if (q.Tag is not null)
        {
            var tagKey = SearchKey.From(q.Tag);
            query = query.Where(p => db.Set<PostTag>().Any(pt => pt.PostId == p.Id && pt.Tag!.NormalizedName == tagKey));
        }
        if (searchKey is not null)
        {
            query = query.Where(p =>
                p.SearchTitle.Contains(searchKey)
                || p.SearchExcerpt.Contains(searchKey)
                || p.SearchContent.Contains(searchKey)
                || p.Author.ToUpper().Contains(searchKey));
        }

        return await ExecutePostPageAsync(query, q, actor, adminContext, ct);
    }

    private async Task<PageResult<PostCardResponse>> ExecutePostPageAsync(
        IQueryable<Post> filtered, PostListQuery q, Actor actor, bool adminContext, CancellationToken ct)
    {
        var totalItems = await filtered.CountAsync(ct);
        var totalPages = totalItems == 0 ? 0 : (int)Math.Ceiling(totalItems / (double)q.PageSize);

        var ordered = (q.SortBy, q.SortOrder) switch
        {
            ("title", "asc") => filtered.OrderBy(p => p.Title).ThenBy(p => p.Id),
            ("title", _) => filtered.OrderByDescending(p => p.Title).ThenByDescending(p => p.Id),
            ("updatedAt", "asc") => filtered.OrderBy(p => p.UpdatedAt).ThenBy(p => p.Id),
            ("updatedAt", _) => filtered.OrderByDescending(p => p.UpdatedAt).ThenByDescending(p => p.Id),
            ("publishedAt", "asc") => filtered.OrderBy(p => p.PublishedAt == null ? 1 : 0).ThenBy(p => p.PublishedAt).ThenBy(p => p.Id),
            _ => filtered.OrderBy(p => p.PublishedAt == null ? 1 : 0).ThenByDescending(p => p.PublishedAt).ThenByDescending(p => p.Id),
        };

        var rows = await ordered
            .Skip((q.Page - 1) * q.PageSize)
            .Take(q.PageSize)
            .Select(p => new
            {
                p.Id, p.Title, p.Excerpt, p.Author, p.AuthorId, p.CategoryId,
                CategoryName = db.Set<Category>().Where(c => c.Id == p.CategoryId).Select(c => c.Name).FirstOrDefault() ?? Category.UncategorizedName,
                p.ThumbnailUrl, p.PublishedAt, p.UpdatedAt, p.Status, p.IsPremium, p.Version
            })
            .ToListAsync(ct);

        var tagsByPost = await LoadTagsForPostsAsync(rows.Select(r => r.Id).ToArray(), ct);
        var fallbackAuthors = await BlogAuthorName.LoadFallbackDisplayNamesAsync(
            db, rows.Select(r => ((string?)r.Author, r.AuthorId)), ct);

        var items = rows.Select(r =>
        {
            var canMutate = adminContext
                ? actor.IsAdmin
                : actor.IsAdmin || (actor.Id is int aid && r.AuthorId == aid && !r.IsPremium && r.Status != PostStatus.Hidden);
            var publicAuthor = BlogAuthorName.Resolve(
                r.Author,
                r.AuthorId,
                r.AuthorId is int authorId ? fallbackAuthors.GetValueOrDefault(authorId) : null);
            return new PostCardResponse(
                r.Id, r.Title, r.Excerpt, publicAuthor, r.AuthorId,
                r.CategoryId, r.CategoryName, tagsByPost.GetValueOrDefault(r.Id, []),
                r.ThumbnailUrl, r.PublishedAt, r.UpdatedAt, r.Status, r.IsPremium, r.Version,
                canMutate, canMutate);
        }).ToList();

        return new PageResult<PostCardResponse>(items, q.Page, q.PageSize, totalItems, totalPages);
    }

    public async Task<PostResponse?> GetPostDetailAsync(
        int id, Actor actor, bool myScope, bool adminScope, CancellationToken ct)
    {
        var query = db.Posts.AsNoTracking().Where(p => p.Id == id && p.DeletedAt == null);
        if (myScope) query = query.Where(p => p.AuthorId == actor.Id);
        else if (!adminScope) query = query.Where(p => p.Status == PostStatus.Published);

        var post = await query.SingleOrDefaultAsync(ct);
        if (post is null) return null;

        var categoryName = await db.Set<Category>().AsNoTracking()
            .Where(c => c.Id == post.CategoryId)
            .Select(c => c.Name)
            .SingleOrDefaultAsync(ct) ?? Category.UncategorizedName;

        var tags = await LoadTagsForPostAsync(post.Id, ct);
        var publicAuthor = await BlogAuthorName.ResolveAsync(db, post.Author, post.AuthorId, ct);
        var canMutate = BlogPermissionService.CanEditPost(post, actor, adminScope);

        return new PostResponse(
            post.Id, post.Title, post.Excerpt, publicAuthor, post.AuthorId,
            post.CategoryId, categoryName, tags, post.ThumbnailUrl,
            post.PublishedAt, post.UpdatedAt, post.Status, post.IsPremium, post.Version,
            canMutate, canMutate, post.Content, CanReadFull: true);
    }

    public async Task<BlogResult<PostResponse>> GetPublicPostDetailAsync(int id, Actor actor, CancellationToken ct)
    {
        var post = await db.Posts.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == id && p.DeletedAt == null && p.Status == PostStatus.Published, ct);
        if (post is null)
            return BlogResult<PostResponse>.Fail(new(BlogErrorKind.NotFound, "not_found", "Không tìm thấy bài viết."));

        var (allowed, failure) = await permissions.CanReadFullAsync(post, actor, ct);
        if (failure is not null) return BlogResult<PostResponse>.Fail(failure);

        var canReadFull = allowed == true;
        var categoryName = await db.Set<Category>().AsNoTracking()
            .Where(c => c.Id == post.CategoryId)
            .Select(c => c.Name)
            .SingleOrDefaultAsync(ct) ?? Category.UncategorizedName;

        var tags = await LoadTagsForPostAsync(post.Id, ct);
        var publicAuthor = await BlogAuthorName.ResolveAsync(db, post.Author, post.AuthorId, ct);
        var canMutate = BlogPermissionService.CanEditPost(post, actor);

        return BlogResult<PostResponse>.Ok(new PostResponse(
            post.Id, post.Title, post.Excerpt, publicAuthor, post.AuthorId,
            post.CategoryId, categoryName, tags, post.ThumbnailUrl,
            post.PublishedAt, post.UpdatedAt, post.Status, post.IsPremium, post.Version,
            canMutate, canMutate, canReadFull ? post.Content : null, canReadFull));
    }

    public async Task<PageResult<CategorySummaryDto>> QueryCategoriesAsync(
        CategoryListQuery q, bool adminMode, CancellationToken ct)
    {
        var searchKey = q.Search is null ? null : SearchKey.From(q.Search);
        if (searchKey is not null) await BlogSqliteFunctions.EnsureRegisteredAsync(db, ct);

        var projected = db.Set<Category>().AsNoTracking()
            .Select(c => new
            {
                c.Id,
                c.Name,
                c.NormalizedName,
                c.Description,
                c.Version,
                PostCount = adminMode
                    ? db.Posts.Count(p => p.CategoryId == c.Id && p.DeletedAt == null)
                    : db.Posts.Count(p => p.CategoryId == c.Id && p.DeletedAt == null && p.Status == PostStatus.Published)
            });

        if (searchKey is not null)
            projected = projected.Where(c => c.NormalizedName.Contains(searchKey) || c.Description.ToUpper().Contains(searchKey));
        if (q.HasPosts is bool hasPosts)
            projected = hasPosts ? projected.Where(c => c.PostCount > 0) : projected.Where(c => c.PostCount == 0);

        var totalItems = await projected.CountAsync(ct);
        var totalPages = totalItems == 0 ? 0 : (int)Math.Ceiling(totalItems / (double)q.PageSize);

        var ordered = (q.SortBy, q.SortOrder) switch
        {
            ("postCount", "asc") => projected.OrderBy(c => c.PostCount).ThenBy(c => c.Id),
            ("postCount", _) => projected.OrderByDescending(c => c.PostCount).ThenByDescending(c => c.Id),
            ("name", "desc") => projected.OrderByDescending(c => c.Name).ThenByDescending(c => c.Id),
            _ => projected.OrderBy(c => c.Name).ThenBy(c => c.Id),
        };

        var items = await ordered
            .Skip((q.Page - 1) * q.PageSize)
            .Take(q.PageSize)
            .Select(c => new CategorySummaryDto(c.Id, c.Name, c.Description, c.PostCount, c.Version))
            .ToListAsync(ct);

        return new PageResult<CategorySummaryDto>(items, q.Page, q.PageSize, totalItems, totalPages);
    }

    public async Task<PageResult<TagSummaryDto>> QueryTagsAsync(TagListQuery q, CancellationToken ct)
    {
        var searchKey = q.Search is null ? null : SearchKey.From(q.Search);

        var grouped = db.Set<PostTag>().AsNoTracking()
            .Where(pt => pt.Post!.DeletedAt == null && pt.Post.Status == PostStatus.Published)
            .GroupBy(pt => new { pt.TagId, pt.Tag!.Name, pt.Tag.NormalizedName })
            .Select(g => new
            {
                g.Key.TagId,
                g.Key.Name,
                g.Key.NormalizedName,
                Count = g.Count()
            });

        if (searchKey is not null)
            grouped = grouped.Where(t => t.NormalizedName.Contains(searchKey));
        if (q.MinCount is int min)
            grouped = grouped.Where(t => t.Count >= min);

        var totalItems = await grouped.CountAsync(ct);
        var totalPages = totalItems == 0 ? 0 : (int)Math.Ceiling(totalItems / (double)q.PageSize);

        var ordered = (q.SortBy, q.SortOrder) switch
        {
            ("name", "desc") => grouped.OrderByDescending(t => t.Name).ThenByDescending(t => t.TagId),
            ("name", _) => grouped.OrderBy(t => t.Name).ThenBy(t => t.TagId),
            ("count", "asc") => grouped.OrderBy(t => t.Count).ThenBy(t => t.TagId),
            _ => grouped.OrderByDescending(t => t.Count).ThenByDescending(t => t.TagId),
        };

        var items = await ordered
            .Skip((q.Page - 1) * q.PageSize)
            .Take(q.PageSize)
            .Select(t => new TagSummaryDto(t.Name, t.Count))
            .ToListAsync(ct);

        return new PageResult<TagSummaryDto>(items, q.Page, q.PageSize, totalItems, totalPages);
    }

    public async Task<BlogResult<PageResult<CommentDto>>> QueryPostCommentsAsync(
        int postId, CommentListQuery q, Actor actor, CancellationToken ct)
    {
        var post = await db.Posts.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == postId && p.DeletedAt == null && p.Status == PostStatus.Published, ct);
        if (post is null)
            return BlogResult<PageResult<CommentDto>>.Fail(new(BlogErrorKind.NotFound, "not_found", "Không tìm thấy bài viết."));

        var (allowed, failure) = await permissions.CanReadFullAsync(post, actor, ct);
        if (failure is not null) return BlogResult<PageResult<CommentDto>>.Fail(failure);
        if (allowed != true)
            return BlogResult<PageResult<CommentDto>>.Fail(new(BlogErrorKind.Forbidden, "premium_required", "Cần quyền đọc bài chuyên sâu để xem bình luận."));

        var query = db.Set<Comment>().AsNoTracking()
            .Where(c => c.PostId == postId && c.DeletedAt == null);

        if (q.Mine == true)
            query = query.Where(c => c.UserId == actor.Id);
        if (q.Mine == false && actor.Id is int actorId)
            query = query.Where(c => c.UserId != actorId);

        return BlogResult<PageResult<CommentDto>>.Ok(
            await ExecuteCommentPageAsync(query, q, actor, ct));
    }

    public async Task<PageResult<CommentDto>> QueryAdminCommentsAsync(
        CommentListQuery q, Actor actor, CancellationToken ct)
    {
        // Admin vẫn quản lý bình luận của bài ẩn/nháp nhưng không hiển thị bình luận của bài đã xóa mềm.
        var query = db.Set<Comment>().AsNoTracking()
            .Where(c => c.DeletedAt == null && db.Posts.Any(p => p.Id == c.PostId && p.DeletedAt == null));

        if (q.PostId is int postId)
            query = query.Where(c => c.PostId == postId);

        return await ExecuteCommentPageAsync(query, q, actor, ct);
    }

    private async Task<PageResult<CommentDto>> ExecuteCommentPageAsync(
        IQueryable<Comment> query, CommentListQuery q, Actor actor, CancellationToken ct)
    {
        var searchKey = q.Search is null ? null : SearchKey.From(q.Search);
        if (searchKey is not null)
        {
            await BlogSqliteFunctions.EnsureRegisteredAsync(db, ct);
            query = query.Where(c => c.SearchBody.Contains(searchKey) || c.AuthorName.ToUpper().Contains(searchKey));
        }

        if (q.FromDateUtc is DateTime fromUtc)
            query = query.Where(c => c.CreatedAt >= fromUtc);

        var totalItems = await query.CountAsync(ct);
        var totalPages = totalItems == 0 ? 0 : (int)Math.Ceiling(totalItems / (double)q.PageSize);

        var ordered = (q.SortBy, q.SortOrder) switch
        {
            ("updatedAt", "asc") => query.OrderBy(c => c.UpdatedAt).ThenBy(c => c.Id),
            ("updatedAt", _) => query.OrderByDescending(c => c.UpdatedAt).ThenByDescending(c => c.Id),
            ("createdAt", "asc") => query.OrderBy(c => c.CreatedAt).ThenBy(c => c.Id),
            _ => query.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id),
        };

        var rows = await ordered
            .Skip((q.Page - 1) * q.PageSize)
            .Take(q.PageSize)
            .ToListAsync(ct);

        var fallbackAuthors = await BlogAuthorName.LoadFallbackDisplayNamesAsync(
            db, rows.Select(c => ((string?)c.AuthorName, (int?)c.UserId)), ct);

        var items = rows.Select(c =>
        {
            var isOwner = actor.Id is int aid && c.UserId == aid;
            var publicAuthorName = BlogAuthorName.Resolve(c.AuthorName, c.UserId, fallbackAuthors.GetValueOrDefault(c.UserId));
            return new CommentDto(
                c.Id, c.PostId, publicAuthorName, c.Body, c.CreatedAt, c.UpdatedAt, c.Version,
                CanEdit: isOwner,
                CanDelete: isOwner || actor.IsAdmin);
        }).ToList();

        return new PageResult<CommentDto>(items, q.Page, q.PageSize, totalItems, totalPages);
    }

    public async Task<IReadOnlyList<string>> LoadTagsForPostAsync(int postId, CancellationToken ct) =>
        await db.Set<PostTag>().AsNoTracking()
            .Where(pt => pt.PostId == postId)
            .OrderBy(pt => pt.Position)
            .Select(pt => pt.Tag!.Name)
            .ToListAsync(ct);

    private async Task<Dictionary<int, IReadOnlyList<string>>> LoadTagsForPostsAsync(int[] postIds, CancellationToken ct)
    {
        if (postIds.Length == 0) return [];
        var rows = await db.Set<PostTag>().AsNoTracking()
            .Where(pt => postIds.Contains(pt.PostId))
            .OrderBy(pt => pt.PostId)
            .ThenBy(pt => pt.Position)
            .Select(pt => new { pt.PostId, pt.Tag!.Name })
            .ToListAsync(ct);

        return rows.GroupBy(r => r.PostId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.Name).ToList());
    }

    private static bool TryPaging(IQueryCollection q, out int page, out int pageSize, out BadQuery? bad)
    {
        bad = null;
        page = 1;
        pageSize = DefaultPageSize;

        if (q.TryGetValue("page", out var pageVal) && !string.IsNullOrWhiteSpace(pageVal))
        {
            if (!int.TryParse(pageVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out page) || page < 1)
            {
                bad = new BadQuery("page", "Tham số 'page' phải là số nguyên >= 1.");
                return false;
            }
        }

        if (q.TryGetValue("pageSize", out var sizeVal) && !string.IsNullOrWhiteSpace(sizeVal))
        {
            if (!int.TryParse(sizeVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out pageSize)
                || pageSize < 1 || pageSize > MaxPageSize)
            {
                bad = new BadQuery("pageSize", $"Tham số 'pageSize' phải nằm trong khoảng 1..{MaxPageSize}.");
                return false;
            }
        }

        return true;
    }

    private static bool TrySort(
        IQueryCollection q, string[] whitelist, string defaultSort, string defaultOrder,
        out string sortBy, out string sortOrder, out BadQuery? bad)
    {
        bad = null;
        sortBy = defaultSort;
        sortOrder = defaultOrder;

        if (q.TryGetValue("sortBy", out var sbVal) && !string.IsNullOrWhiteSpace(sbVal))
        {
            var raw = sbVal.ToString().Trim();
            if (!whitelist.Contains(raw, StringComparer.Ordinal))
            {
                bad = new BadQuery("sortBy", $"Tham số 'sortBy' không hợp lệ. Chấp nhận: {string.Join(", ", whitelist)}.");
                return false;
            }
            sortBy = raw;
        }

        if (q.TryGetValue("sortOrder", out var soVal) && !string.IsNullOrWhiteSpace(soVal))
        {
            var raw = soVal.ToString().Trim().ToLowerInvariant();
            if (raw is not ("asc" or "desc"))
            {
                bad = new BadQuery("sortOrder", "Tham số 'sortOrder' phải là 'asc' hoặc 'desc'.");
                return false;
            }
            sortOrder = raw;
        }

        return true;
    }

    private static bool TrySearch(IQueryCollection q, out string? search, out BadQuery? bad)
    {
        bad = null;
        search = null;
        if (!q.TryGetValue("search", out var val)) return true;
        var trimmed = val.ToString().Trim();
        if (trimmed.Length > MaxSearchLength)
        {
            bad = new BadQuery("search", $"Từ khóa tìm kiếm tối đa {MaxSearchLength} ký tự.");
            return false;
        }
        search = trimmed.Length == 0 ? null : trimmed;
        return true;
    }

    private static bool TryPositiveInt(IQueryCollection q, string key, out int? value, out BadQuery? bad)
    {
        bad = null;
        value = null;
        if (!q.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw)) return true;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 1)
        {
            bad = new BadQuery(key, $"Tham số '{key}' phải là số nguyên dương.");
            return false;
        }
        value = parsed;
        return true;
    }

    private static bool TryNonNegativeInt(IQueryCollection q, string key, out int? value, out BadQuery? bad)
    {
        bad = null;
        value = null;
        if (!q.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw)) return true;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 0)
        {
            bad = new BadQuery(key, $"Tham số '{key}' phải là số nguyên >= 0.");
            return false;
        }
        value = parsed;
        return true;
    }

    private static bool TryBool(IQueryCollection q, string key, out bool? value, out BadQuery? bad)
    {
        bad = null;
        value = null;
        if (!q.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw)) return true;
        if (!bool.TryParse(raw.ToString().Trim(), out var parsed))
        {
            bad = new BadQuery(key, $"Tham số '{key}' phải là true hoặc false.");
            return false;
        }
        value = parsed;
        return true;
    }

    private static bool TryUtcDate(IQueryCollection q, string key, out DateTime? value, out BadQuery? bad)
    {
        bad = null;
        value = null;
        if (!q.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw)) return true;
        var text = raw.ToString().Trim();
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            value = d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            return true;
        }
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dto))
        {
            value = dto.UtcDateTime;
            return true;
        }
        bad = new BadQuery(key, $"Tham số '{key}' phải theo định dạng YYYY-MM-DD hoặc ISO UTC.");
        return false;
    }
}
