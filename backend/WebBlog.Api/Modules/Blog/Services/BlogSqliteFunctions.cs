using System.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Blog.Services;

/// <summary>
/// Đăng ký hàm SQLite Unicode cho UPPER trên kết nối hiện hành của BlogDbContext,
/// giúp truy vấn trên các trường không có cột Search* riêng (Author, Category.Description, AuthorName)
/// hỗ trợ tiếng Việt có dấu đồng nhất với <see cref="SearchKey.From"/>.
/// </summary>
public static class BlogSqliteFunctions
{
    public static async Task EnsureRegisteredAsync(BlogDbContext db, CancellationToken ct)
    {
        if (db.Database.GetDbConnection() is not SqliteConnection sqlite) return;
        if (sqlite.State != ConnectionState.Open) await db.Database.OpenConnectionAsync(ct);
        sqlite.CreateFunction("upper", (string? input) => input is null ? null : SearchKey.From(input), isDeterministic: true);
    }
}
