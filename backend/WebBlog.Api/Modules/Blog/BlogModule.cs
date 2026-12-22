using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Blog;

/// <summary>
/// Điểm nối của module Blog. Program gọi đúng một lần mỗi hàm Add/Map.
/// B0 chỉ tạo hook và đăng ký IBlogStats; nghiệp vụ bài viết giữ ở controller cũ cho tới B1–B5.
/// </summary>
public static class BlogModule
{
    public static void Add(WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<IBlogStats, BlogStats>();
    }

    public static void Map(WebApplication app)
    {
        // B0: bài viết vẫn do PostsController/TagsController cũ phục vụ; MapControllers đã đăng ký chúng.
    }

    /// <summary>
    /// Backfill dữ liệu dẫn xuất của Blog. B0 chưa có cột dẫn xuất và cơ chế chuyển thẻ thuộc B1,
    /// nên là no-op; khi cài phải chạy lại an toàn và không hạ quyền/xóa xác nhận/thu hồi phiên.
    /// </summary>
    public static Task BackfillAsync(IServiceProvider services, CancellationToken ct) => Task.CompletedTask;
}
