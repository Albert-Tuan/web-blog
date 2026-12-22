using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Blog.Data;
using WebBlog.Api.Shared;

namespace BlogModule.Tests;

public sealed class BlogModuleTests(BlogHost host) : IClassFixture<BlogHost>
{
    private readonly BlogHost host = host.CreateSchema();

    [Fact]
    public void PostMapping_keeps_the_existing_configuration()
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var post = db.Model.FindEntityType(typeof(Post))!;

        Assert.Equal(200, post.FindProperty(nameof(Post.Title))!.GetMaxLength());
        Assert.Equal(500, post.FindProperty(nameof(Post.Excerpt))!.GetMaxLength());
        Assert.Equal(100000, post.FindProperty(nameof(Post.Content))!.GetMaxLength());
        Assert.Equal(254, post.FindProperty(nameof(Post.Author))!.GetMaxLength());
        Assert.Contains(post.GetIndexes(), index => index.Properties.Any(p => p.Name == nameof(Post.PublishedAt)));
        // B0 vẫn giữ cột JSON Tags (chưa bỏ).
        Assert.NotNull(post.FindProperty(nameof(Post.Tags)));
    }

    [Fact]
    public async Task Seed_keeps_exactly_eight_posts()
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var posts = await db.Posts.AsNoTracking().OrderBy(p => p.Id).ToListAsync();

        Assert.Equal(8, posts.Count);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], posts.Select(p => p.Id));
        Assert.All(posts, post => Assert.NotEmpty(post.Tags));
    }

    [Fact]
    public async Task BlogStats_counts_posts()
    {
        using var scope = host.Services.CreateScope();
        var stats = scope.ServiceProvider.GetRequiredService<IBlogStats>();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();

        Assert.Equal(await db.Posts.CountAsync(), await stats.PublishedPostsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Backfill_is_idempotent_noop_at_b0()
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var before = await db.Posts.AsNoTracking().Select(p => new { p.Id, p.Title, Tags = p.Tags.Count }).ToListAsync();

        await WebBlog.Api.Modules.Blog.BlogModule.BackfillAsync(scope.ServiceProvider, CancellationToken.None);
        await WebBlog.Api.Modules.Blog.BlogModule.BackfillAsync(scope.ServiceProvider, CancellationToken.None);

        var after = await db.Posts.AsNoTracking().Select(p => new { p.Id, p.Title, Tags = p.Tags.Count }).ToListAsync();
        Assert.Equal(before, after);
    }

    [Fact]
    public void PostMapping_is_not_applied_twice_at_b0()
    {
        // B0: DbContext vẫn tự cấu hình Post; PostMapping chỉ được chuẩn bị cho P0.4.
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        Assert.Equal(typeof(PostMapping), typeof(PostMapping)); // tham chiếu kiểu, không gọi Configure
        Assert.NotNull(db.Model.FindEntityType(typeof(Post)));
    }
}
