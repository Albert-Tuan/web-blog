using System.Data;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Blog.Models;
using WebBlog.Api.Modules.Blog.Services;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Blog;

public sealed record BlogBackfillReport(
    int LegacyRowsRead,
    int LegacyPostsMigrated,
    int LegacyPostsSkipped,
    int MergedDuplicateVariants,
    int PostsUpdated,
    int CommentsUpdated);

/// <summary>
/// Backfill Blog theo hợp đồng dữ liệu v1.2:
/// - Nếu tồn tại __LegacyPostTags (do migration TV3 tạo), chuyển từng lô theo PostId tăng dần
///   sang Tags/PostTags (không tự tạo hoặc drop __LegacyPostTags).
/// - Làm sạch Author dạng email / HTML không hợp lệ một lần và đồng bộ SearchTitle/SearchExcerpt/SearchContent/SearchBody.
/// - Hội tụ khi chạy lại (lần 2: 0 UPDATE); không ghi đè Version, UpdatedAt hay bài đã sửa.
/// </summary>
public static class BlogBackfill
{
    private const int BatchSize = 50;

    public static async Task<BlogBackfillReport> RunAsync(
        BlogDbContext db,
        BlogHtmlService htmlService,
        ILogger? logger,
        CancellationToken ct)
    {
        var (legacyRead, legacyMigrated, legacySkipped, mergedVariants) =
            await MigrateLegacyTagsIfPresentAsync(db, logger, ct);
        var postsUpdated = await BackfillPostsAsync(db, htmlService, ct);
        var commentsUpdated = await BackfillCommentsAsync(db, ct);

        return new BlogBackfillReport(
            legacyRead, legacyMigrated, legacySkipped, mergedVariants, postsUpdated, commentsUpdated);
    }

    private sealed record LegacyTagRow(int PostId, string TagsJson);
    private sealed record NormalizedTagItem(string DisplayName, string NormalizedName);

    private static async Task<(int Read, int Migrated, int Skipped, int Merged)> MigrateLegacyTagsIfPresentAsync(
        BlogDbContext db, ILogger? logger, CancellationToken ct)
    {
        if (!await LegacyTableExistsAsync(db, ct)) return (0, 0, 0, 0);

        var rows = await ReadLegacyRowsAsync(db, ct);
        var migrated = 0;
        var skipped = 0;
        var merged = 0;

        for (var offset = 0; offset < rows.Count; offset += BatchSize)
        {
            var batch = rows.Skip(offset).Take(BatchSize).ToList();
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            foreach (var row in batch)
            {
                var postExists = await db.Posts.AsNoTracking().AnyAsync(p => p.Id == row.PostId, ct);
                if (!postExists)
                    throw new InvalidOperationException($"__LegacyPostTags tham chiếu PostId={row.PostId} không tồn tại trong Posts.");

                var (expected, rowMerged) = ParseAndDeduplicateLegacyTags(row.PostId, row.TagsJson);
                var existingLinks = await db.Set<PostTag>()
                    .AsNoTracking()
                    .Where(pt => pt.PostId == row.PostId)
                    .OrderBy(pt => pt.Position)
                    .Select(pt => new { pt.Position, pt.Tag!.NormalizedName })
                    .ToListAsync(ct);

                if (existingLinks.Count > 0)
                {
                    var matches = existingLinks.Count == expected.Count &&
                        existingLinks.Zip(expected).Select((pair, idx) =>
                            pair.First.Position == idx + 1 &&
                            pair.First.NormalizedName == pair.Second.NormalizedName).All(ok => ok);
                    if (!matches)
                    {
                        throw new InvalidOperationException(
                            $"Xung đột thẻ trên PostId={row.PostId}: liên kết PostTags hiện có khác dữ liệu __LegacyPostTags.");
                    }
                    skipped++;
                    continue;
                }

                if (expected.Count == 0)
                {
                    skipped++;
                    continue;
                }

                var resolvedTags = new List<Tag>(expected.Count);
                foreach (var item in expected)
                {
                    var tag = await db.Set<Tag>().SingleOrDefaultAsync(t => t.NormalizedName == item.NormalizedName, ct);
                    if (tag is null)
                    {
                        tag = new Tag { Name = item.DisplayName, NormalizedName = item.NormalizedName };
                        db.Set<Tag>().Add(tag);
                        await db.SaveChangesAsync(ct);
                    }
                    else if (!string.Equals(tag.Name, item.DisplayName, StringComparison.Ordinal))
                    {
                        merged++;
                    }
                    resolvedTags.Add(tag);
                }

                merged += rowMerged;
                for (var i = 0; i < resolvedTags.Count; i++)
                {
                    db.Set<PostTag>().Add(new PostTag
                    {
                        PostId = row.PostId,
                        TagId = resolvedTags[i].Id,
                        Position = i + 1,
                    });
                }

                await db.SaveChangesAsync(ct);
                migrated++;
            }

            await tx.CommitAsync(ct);
        }

        logger?.LogInformation(
            "Blog legacy tag migration: {Read} rows read, {Migrated} migrated, {Skipped} skipped, {Merged} duplicate variants merged.",
            rows.Count, migrated, skipped, merged);

        return (rows.Count, migrated, skipped, merged);
    }

    private static (List<NormalizedTagItem> Items, int WithinPostMerged) ParseAndDeduplicateLegacyTags(int postId, string tagsJson)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(tagsJson);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"JSON thẻ lỗi ở PostId={postId}: {ex.Message}", ex);
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException($"__LegacyPostTags.TagsJson ở PostId={postId} không phải mảng JSON.");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var items = new List<NormalizedTagItem>();
            var merged = 0;

            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.String)
                    throw new InvalidOperationException($"__LegacyPostTags.TagsJson ở PostId={postId} chứa phần tử không phải chuỗi.");

                var raw = element.GetString() ?? "";
                var display = raw.Normalize(NormalizationForm.FormC).Trim();
                if (display.Length is < 1 or > 40)
                    throw new InvalidOperationException($"Thẻ không hợp lệ (rỗng hoặc >40 ký tự) ở PostId={postId}.");

                var normalized = SearchKey.From(display);
                if (!seen.Add(normalized))
                {
                    merged++;
                    continue;
                }

                if (items.Count >= 10)
                    throw new InvalidOperationException($"PostId={postId} vượt quá giới hạn 10 thẻ phân biệt.");

                items.Add(new NormalizedTagItem(display, normalized));
            }

            return (items, merged);
        }
    }

    private static async Task<int> BackfillPostsAsync(BlogDbContext db, BlogHtmlService htmlService, CancellationToken ct)
    {
        var updatedCount = 0;
        var lastId = 0;

        while (true)
        {
            var batch = await db.Posts
                .Where(p => p.Id > lastId)
                .OrderBy(p => p.Id)
                .Take(100)
                .ToListAsync(ct);

            if (batch.Count == 0) break;
            lastId = batch[^1].Id;

            var fallbackNames = await BlogAuthorName.LoadFallbackDisplayNamesAsync(
                db, batch.Select(p => ((string?)p.Author, p.AuthorId)), ct);

            var batchChanged = false;
            foreach (var post in batch)
            {
                var rowChanged = false;
                if (BlogAuthorName.IsMissingOrEmail(post.Author))
                {
                    var displayName = post.AuthorId is int aid ? fallbackNames.GetValueOrDefault(aid) : null;
                    post.Author = BlogAuthorName.Resolve(post.Author, post.AuthorId, displayName);
                    rowChanged = true;
                }

                var sanitized = htmlService.Sanitize(post.Content);
                if (!string.IsNullOrWhiteSpace(htmlService.ExtractPlainText(sanitized))
                    && !string.Equals(sanitized, post.Content, StringComparison.Ordinal))
                {
                    post.Content = sanitized;
                    rowChanged = true;
                }

                var searchTitle = SearchKey.From(post.Title);
                if (!string.Equals(post.SearchTitle, searchTitle, StringComparison.Ordinal))
                {
                    post.SearchTitle = searchTitle;
                    rowChanged = true;
                }

                var searchExcerpt = SearchKey.From(post.Excerpt);
                if (!string.Equals(post.SearchExcerpt, searchExcerpt, StringComparison.Ordinal))
                {
                    post.SearchExcerpt = searchExcerpt;
                    rowChanged = true;
                }

                var plain = htmlService.ExtractPlainText(post.Content);
                var searchContent = SearchKey.From(plain);
                if (!string.Equals(post.SearchContent, searchContent, StringComparison.Ordinal))
                {
                    post.SearchContent = searchContent;
                    rowChanged = true;
                }

                if (rowChanged)
                {
                    batchChanged = true;
                    updatedCount++;
                }
            }

            if (batchChanged)
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            db.ChangeTracker.Clear();
        }

        return updatedCount;
    }

    private static async Task<int> BackfillCommentsAsync(BlogDbContext db, CancellationToken ct)
    {
        var updatedCount = 0;
        var lastId = 0;

        while (true)
        {
            var batch = await db.Set<Comment>()
                .Where(c => c.Id > lastId)
                .OrderBy(c => c.Id)
                .Take(100)
                .ToListAsync(ct);

            if (batch.Count == 0) break;
            lastId = batch[^1].Id;

            var batchChanged = false;
            foreach (var comment in batch)
            {
                var searchBody = SearchKey.From(comment.Body);
                if (!string.Equals(comment.SearchBody, searchBody, StringComparison.Ordinal))
                {
                    comment.SearchBody = searchBody;
                    batchChanged = true;
                    updatedCount++;
                }
            }

            if (batchChanged)
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            db.ChangeTracker.Clear();
        }

        return updatedCount;
    }

    private static async Task<bool> LegacyTableExistsAsync(BlogDbContext db, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened) await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__LegacyPostTags'";
            var count = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
            return count > 0;
        }
        finally
        {
            if (opened) await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task<List<LegacyTagRow>> ReadLegacyRowsAsync(BlogDbContext db, CancellationToken ct)
    {
        var rows = new List<LegacyTagRow>();
        var connection = db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened) await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT PostId, TagsJson FROM __LegacyPostTags ORDER BY PostId ASC";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                rows.Add(new LegacyTagRow(reader.GetInt32(0), reader.GetString(1)));
            }
            return rows;
        }
        finally
        {
            if (opened) await db.Database.CloseConnectionAsync();
        }
    }
}
