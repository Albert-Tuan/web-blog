using Microsoft.Extensions.Logging;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Blog.Services;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Blog;

/// <summary>
/// Điểm nối của module Blog. Program gọi đúng một lần mỗi hàm Add/Map và BackfillAsync khi chạy CLI.
/// </summary>
public static class BlogModule
{
    public static void Add(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<BlogHtmlService>();
        builder.Services.AddScoped<BlogImageService>();
        builder.Services.AddScoped<BlogPermissionService>();
        builder.Services.AddScoped<BlogQueryService>();
        builder.Services.AddScoped<BlogWriteTransaction>();
        builder.Services.AddScoped<BlogWriteService>();
        builder.Services.AddScoped<IBlogStats, BlogStats>();
    }

    public static void Map(WebApplication app)
    {
        // Các controller của Blog (/api/posts, /api/me/posts, /api/admin/posts, /api/categories,
        // /api/tags, /api/comments, /api/media/images) được MapControllers đăng ký qua Program.cs.
    }

    public static async Task BackfillAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<BlogDbContext>();
        var html = services.GetRequiredService<BlogHtmlService>();
        var logger = services.GetService<ILoggerFactory>()?.CreateLogger("WebBlog.Api.Modules.Blog.Backfill");
        await BlogBackfill.RunAsync(db, html, logger, ct);
    }
}
