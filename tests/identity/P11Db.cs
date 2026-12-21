using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;

namespace Module.Tests;

/// <summary>
/// DB SQLite thật trong file tạm cho từng ca P11. Không dùng EF InMemory thay cho ràng buộc quan hệ.
/// Bật kiểm tra khóa ngoại ngay trên connection để hành vi trùng với SQLite thật.
/// </summary>
internal static class P11Db
{
    public static string NewPath() => Path.Combine(Path.GetTempPath(), $"p11-{Guid.NewGuid():N}.db");

    public static DbContextOptions<BlogDbContext> Options(string path) =>
        new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite($"Data Source={path};Pooling=False;Foreign Keys=True")
            .Options;

    public static BlogDbContext Open(string path) => new(Options(path));

    /// <summary>Tạo schema bằng EnsureCreated trên DB mới rồi đóng context.</summary>
    public static async Task CreateSchemaAsync(string path)
    {
        await using var db = Open(path);
        Assert.True(await db.Database.EnsureCreatedAsync());
    }

    public static void Delete(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    public static WebBlog.Api.Models.AppUser NewUser(string email, int roleId = 1, string displayName = "Thành viên")
    {
        var now = DateTime.UtcNow;
        return new WebBlog.Api.Models.AppUser
        {
            Email = email,
            NormalizedEmail = email.Trim().ToUpperInvariant(),
            DisplayName = displayName,
            SearchText = WebBlog.Api.Shared.SearchKey.From($"{displayName} {email}"),
            RoleId = roleId,
            IsActive = true,
            EmailConfirmed = false,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    /// <summary>Chạy một câu lệnh đọc trả về danh sách dòng (mỗi dòng là mảng chuỗi).</summary>
    public static async Task<List<string[]>> QueryAsync(BlogDbContext db, string sql)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string[]>();
        while (await reader.ReadAsync())
        {
            var values = new string[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++) values[i] = reader.IsDBNull(i) ? "" : reader.GetValue(i).ToString() ?? "";
            rows.Add(values);
        }
        return rows;
    }

    /// <summary>PRAGMA table_info: tên cột → (kiểu khai báo, nullable).</summary>
    public static async Task<Dictionary<string, (string Type, bool Nullable)>> ColumnsAsync(BlogDbContext db, string table)
    {
        var rows = await QueryAsync(db, $"PRAGMA table_info('{table}')");
        return rows.ToDictionary(row => row[1], row => (row[2], row[3] == "0"));
    }

    /// <summary>PRAGMA foreign_key_list: bảng đích và hành vi xóa.</summary>
    public static async Task<List<(string Table, string OnDelete)>> ForeignKeysAsync(BlogDbContext db, string table) =>
        (await QueryAsync(db, $"PRAGMA foreign_key_list('{table}')"))
            .Select(row => (row[2], row[6].ToUpperInvariant())).ToList();

    /// <summary>PRAGMA index_list + index_info: mỗi index là (tên, có unique, danh sách cột).</summary>
    public static async Task<List<(string Name, bool Unique, string Columns)>> IndexesAsync(BlogDbContext db, string table)
    {
        var result = new List<(string, bool, string)>();
        foreach (var index in await QueryAsync(db, $"PRAGMA index_list('{table}')"))
        {
            var columns = await QueryAsync(db, $"PRAGMA index_info('{index[1]}')");
            result.Add((index[1], index[2] == "1", string.Join(",", columns.Select(c => c[2]))));
        }
        return result;
    }
}
