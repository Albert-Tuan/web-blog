using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Blog;
using WebBlog.Api.Modules.Blog.Models;
using WebBlog.Api.Modules.Blog.Services;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Shared;

namespace BlogModule.Tests;

public sealed class BlogModuleTests
{
    [Fact]
    public void Schema_mapping_removes_legacy_tags_and_maps_all_five_blog_tables()
    {
        using var host = new BlogHost().CreateSchema();
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();

        var post = db.Model.FindEntityType(typeof(Post))!;
        Assert.Equal(200, post.FindProperty(nameof(Post.Title))!.GetMaxLength());
        Assert.Equal(500, post.FindProperty(nameof(Post.Excerpt))!.GetMaxLength());
        Assert.Equal(100000, post.FindProperty(nameof(Post.Content))!.GetMaxLength());
        Assert.Equal(254, post.FindProperty(nameof(Post.Author))!.GetMaxLength());
        Assert.Null(post.FindProperty("Tags"));
        Assert.True(post.FindProperty(nameof(Post.PublishedAt))!.IsNullable);
        Assert.NotNull(post.FindProperty(nameof(Post.SearchTitle)));
        Assert.NotNull(post.FindProperty(nameof(Post.SearchExcerpt)));
        Assert.NotNull(post.FindProperty(nameof(Post.SearchContent)));

        Assert.NotNull(db.Model.FindEntityType(typeof(Category)));
        Assert.NotNull(db.Model.FindEntityType(typeof(Comment)));
        Assert.NotNull(db.Model.FindEntityType(typeof(Tag)));
        Assert.NotNull(db.Model.FindEntityType(typeof(PostTag)));
    }

    [Fact]
    public async Task XB06_Seed_contains_8_posts_21_tags_24_links_and_default_category()
    {
        using var host = new BlogHost().CreateSchema();
        await using var db = host.OpenDb();

        var categories = await db.Set<Category>().AsNoTracking().ToListAsync();
        var posts = await db.Posts.AsNoTracking().OrderBy(p => p.Id).ToListAsync();
        var tags = await db.Set<Tag>().AsNoTracking().OrderBy(t => t.Id).ToListAsync();
        var links = await db.Set<PostTag>().AsNoTracking().OrderBy(pt => pt.PostId).ThenBy(pt => pt.Position).ToListAsync();

        Assert.Single(categories);
        Assert.Equal(Category.UncategorizedId, categories[0].Id);
        Assert.Equal("Chưa phân loại", categories[0].Name);

        Assert.Equal(8, posts.Count);
        Assert.Equal(21, tags.Count);
        Assert.Equal(24, links.Count);
        Assert.All(posts, p => Assert.Equal(PostStatus.Published, p.Status));
        Assert.All(posts, p => Assert.NotEmpty(p.SearchTitle));
    }

    [Fact]
    public async Task BlogStats_counts_only_non_deleted_published_posts_including_premium()
    {
        using var host = new BlogHost().CreateSchema();
        await host.SeedStandardUsersAsync();
        await using (var db = host.OpenDb())
        {
            var now = BlogHost.DefaultUtc;
            db.Posts.AddRange(
                new Post { Title = "Draft", Excerpt = "e", Content = "<p>c</p>", Author = "An", AuthorId = 101, CategoryId = 1, Status = PostStatus.Draft, UpdatedAt = now, SearchTitle = "D", SearchExcerpt = "E", SearchContent = "C" },
                new Post { Title = "Hidden", Excerpt = "e", Content = "<p>c</p>", Author = "An", AuthorId = 101, CategoryId = 1, Status = PostStatus.Hidden, PublishedAt = now, UpdatedAt = now, SearchTitle = "H", SearchExcerpt = "E", SearchContent = "C" },
                new Post { Title = "Deleted", Excerpt = "e", Content = "<p>c</p>", Author = "An", AuthorId = 101, CategoryId = 1, Status = PostStatus.Published, PublishedAt = now, UpdatedAt = now, DeletedAt = now, SearchTitle = "X", SearchExcerpt = "E", SearchContent = "C" },
                new Post { Title = "PubPrem", Excerpt = "e", Content = "<p>c</p>", Author = "Chi", AuthorId = 201, CategoryId = 1, Status = PostStatus.Published, IsPremium = true, PublishedAt = now, UpdatedAt = now, SearchTitle = "P", SearchExcerpt = "E", SearchContent = "C" }
            );
            await db.SaveChangesAsync();
        }

        using var scope = host.Services.CreateScope();
        var stats = scope.ServiceProvider.GetRequiredService<IBlogStats>();
        // 8 seed posts + 1 published premium post = 9
        Assert.Equal(9, await stats.PublishedPostsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task XB06_Backfill_migrates_legacy_tags_cleans_email_author_and_is_idempotent()
    {
        using var host = new BlogHost().CreateSchema();
        await host.SeedStandardUsersAsync();

        int p1, p2, p3, p4;
        await using (var db = host.OpenDb())
        {
            var now = BlogHost.DefaultUtc;
            db.Users.Add(new AppUser
            {
                Id = 103,
                Email = "deleted103@example.test",
                NormalizedEmail = "DELETED103@EXAMPLE.TEST",
                DisplayName = "Ẩn Danh",
                SearchText = "AN DANH DELETED103@EXAMPLE.TEST",
                RoleId = Role.UserId,
                IsActive = false,
                EmailConfirmed = true,
                DeletedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
                Version = 1,
            });
            var post1 = new Post
            {
                Title = "Bài cũ 1", Excerpt = "Tóm tắt", Content = "<p>Nội dung</p><script>alert(1)</script>",
                Author = "an@example.test", AuthorId = 101, CategoryId = 1, Status = PostStatus.Published,
                PublishedAt = now, UpdatedAt = now, Version = 3
            };
            var post2 = new Post
            {
                Title = "Bài cũ 2", Excerpt = "Tóm tắt 2", Content = "<p>React và SQL</p>",
                Author = "legacy@example.test", AuthorId = null, CategoryId = 1, Status = PostStatus.Published,
                PublishedAt = now, UpdatedAt = now, Version = 2
            };
            var post3 = new Post
            {
                Title = "Bài cũ 3", Excerpt = "Tóm tắt 3", Content = "<p>Nội dung 3</p>",
                Author = "deleted103@example.test", AuthorId = 103, CategoryId = 1, Status = PostStatus.Published,
                PublishedAt = now, UpdatedAt = now, Version = 1
            };
            var post4 = new Post
            {
                Title = "Bài snapshot cũ", Excerpt = "Tóm tắt 4", Content = "<p>Nội dung 4</p>",
                Author = "Snapshot Cũ", AuthorId = 101, CategoryId = 1, Status = PostStatus.Published,
                PublishedAt = now, UpdatedAt = now, Version = 1
            };
            db.Posts.AddRange(post1, post2, post3, post4);
            await db.SaveChangesAsync();
            p1 = post1.Id;
            p2 = post2.Id;
            p3 = post3.Id;
            p4 = post4.Id;

            await db.Database.ExecuteSqlRawAsync("CREATE TABLE __LegacyPostTags (PostId INTEGER PRIMARY KEY, TagsJson TEXT NOT NULL);");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO __LegacyPostTags (PostId, TagsJson) VALUES ({p1}, {JsonSerializer.Serialize(new[] { "Python", "SQL", "python" })});");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO __LegacyPostTags (PostId, TagsJson) VALUES ({p2}, {JsonSerializer.Serialize(new[] { "sql", "  e\u0302\u0301  " })});");
        }

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
            var html = scope.ServiceProvider.GetRequiredService<BlogHtmlService>();
            var first = await BlogBackfill.RunAsync(db, html, null, CancellationToken.None);
            Assert.Equal(2, first.LegacyRowsRead);
            Assert.Equal(2, first.LegacyPostsMigrated);
            Assert.True(first.MergedDuplicateVariants >= 2);
            Assert.Equal(4, first.PostsUpdated);

            // Chạy lần hai phải hội tụ: 0 UPDATE, không trùng liên kết.
            var second = await BlogBackfill.RunAsync(db, html, null, CancellationToken.None);
            Assert.Equal(2, second.LegacyRowsRead);
            Assert.Equal(0, second.LegacyPostsMigrated);
            Assert.Equal(2, second.LegacyPostsSkipped);
            Assert.Equal(0, second.PostsUpdated);
        }

        await using (var verify = host.OpenDb())
        {
            var loaded1 = await verify.Posts.AsNoTracking().SingleAsync(p => p.Id == p1);
            var loaded2 = await verify.Posts.AsNoTracking().SingleAsync(p => p.Id == p2);
            var loaded3 = await verify.Posts.AsNoTracking().SingleAsync(p => p.Id == p3);
            var loaded4 = await verify.Posts.AsNoTracking().SingleAsync(p => p.Id == p4);
            Assert.Equal("An", loaded1.Author);
            Assert.Equal(101, loaded1.AuthorId);
            Assert.Equal("Thành viên", loaded2.Author);
            Assert.Equal("Thành viên 103", loaded3.Author);
            Assert.Equal("Snapshot Cũ", loaded4.Author);
            Assert.DoesNotContain("<script>", loaded1.Content, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(3, loaded1.Version); // Backfill không tự tăng Version.
            Assert.Equal(SearchKey.From("Bài cũ 1"), loaded1.SearchTitle);

            var tags1 = await verify.Set<PostTag>().AsNoTracking()
                .Where(pt => pt.PostId == p1).OrderBy(pt => pt.Position).Select(pt => pt.Tag!.Name).ToListAsync();
            var tags2 = await verify.Set<PostTag>().AsNoTracking()
                .Where(pt => pt.PostId == p2).OrderBy(pt => pt.Position).Select(pt => pt.Tag!.Name).ToListAsync();
            Assert.Equal(["Python", "SQL"], tags1);
            Assert.Equal(["SQL", "ế"], tags2);
        }
    }

    [Fact]
    public async Task XB06_Backfill_stops_on_invalid_legacy_json()
    {
        using var host = new BlogHost().CreateSchema();
        using (var db = host.OpenDb())
        {
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE __LegacyPostTags (PostId INTEGER PRIMARY KEY, TagsJson TEXT NOT NULL);");
            var badJson = "{not-json";
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO __LegacyPostTags (PostId, TagsJson) VALUES (1, {badJson});");
        }

        using var scope = host.Services.CreateScope();
        var db2 = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var html = scope.ServiceProvider.GetRequiredService<BlogHtmlService>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => BlogBackfill.RunAsync(db2, html, null, CancellationToken.None));
    }
}
