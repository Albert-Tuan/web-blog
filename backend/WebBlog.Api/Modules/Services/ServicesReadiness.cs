using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WebBlog.Api.Data;

namespace WebBlog.Api.Modules.Services;

/// <summary>Kết quả kiểm tra sẵn sàng. Checks chỉ chứa trạng thái, không chứa đường dẫn hay lỗi nội bộ.</summary>
public sealed record ReadinessReport(bool Ready, IReadOnlyDictionary<string, string> Checks);

/// <summary>
/// Kiểm tra điều kiện phục vụ: DB kết nối được, schema hiện hành (không migration chờ), media ghi được.
/// Mọi lỗi được quy về trạng thái "unhealthy"; chi tiết chỉ ghi log phía server.
/// </summary>
public sealed class ServicesReadiness(
    BlogDbContext db,
    IOptions<StorageOptions> storage,
    IWebHostEnvironment environment,
    ILogger<ServicesReadiness> logger)
{
    private static readonly string[] RequiredTables = ["Posts", "Users", "AuthSessions"];

    public async Task<ReadinessReport> ReportAsync(CancellationToken ct)
    {
        var checks = new Dictionary<string, string>(StringComparer.Ordinal);
        var ready = true;

        try
        {
            if (!await db.Database.CanConnectAsync(ct))
            {
                checks["database"] = "unhealthy";
                ready = false;
            }
            else
            {
                checks["database"] = "ok";
                var schema = await CheckSchemaAsync(ct);
                checks["schema"] = schema;
                ready &= schema == "ok";
            }
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "Health ready: không đọc được database.");
            checks["database"] = "unhealthy";
            ready = false;
        }

        try
        {
            var root = MediaRoot();
            Directory.CreateDirectory(root);
            var probe = Path.Combine(root, $".health-{Guid.NewGuid():N}");
            await File.WriteAllTextAsync(probe, "ok", ct);
            File.Delete(probe);
            checks["media"] = "ok";
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "Health ready: media root không ghi được.");
            checks["media"] = "unhealthy";
            ready = false;
        }

        return new ReadinessReport(ready, checks);
    }

    /// <summary>Thư mục media thật sự dùng: cấu hình nếu có, ngược lại App_Data/media dưới content root.</summary>
    public string MediaRoot()
    {
        var configured = storage.Value.MediaRoot;
        return string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(environment.ContentRootPath, "App_Data", "media")
            : configured;
    }

    private async Task<string> CheckSchemaAsync(CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            // Bảng nghiệp vụ phải có; thiếu nghĩa là DB trống hoặc chưa migrate.
            if (!await TableExistsAsync(connection, "Posts", ct)
                || !await TableExistsAsync(connection, "Users", ct)
                || !await TableExistsAsync(connection, "AuthSessions", ct))
                return "unhealthy";

            // Chỉ khi DB đã có lịch sử migration mới kết luận được có bản chờ hay không.
            // DB test dựng bằng EnsureCreated không có bảng lịch sử và không bị coi là thiếu.
            if (await TableExistsAsync(connection, "__EFMigrationsHistory", ct)
                && (await db.Database.GetPendingMigrationsAsync(ct)).Any())
                return "pendingMigration";

            return "ok";
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task<bool> TableExistsAsync(
        System.Data.Common.DbConnection connection, string table, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "$name";
        parameter.Value = table;
        command.Parameters.Add(parameter);
        var count = await command.ExecuteScalarAsync(ct);
        return Convert.ToInt64(count) > 0;
    }
}
