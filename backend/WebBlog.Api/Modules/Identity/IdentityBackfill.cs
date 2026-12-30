using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;

namespace WebBlog.Api.Modules.Identity;

/// <summary>Kết quả một lượt backfill: số dòng đọc, số dòng ghi và số dòng bỏ qua.</summary>
public sealed record BackfillResult(int Read, int Updated, int Unchanged);

/// <summary>
/// P1.2 · Chuẩn hóa dữ liệu dẫn xuất. Chỉ tính lại Users.SearchText; không đụng cột nguồn,
/// Version, UpdatedAt hay bảng khác. Chạy lại nhiều lần hội tụ: lần hai ghi 0 dòng.
/// </summary>
public static class IdentityBackfill
{
    public const int BatchSize = 200;

    public static async Task<BackfillResult> RunAsync(BlogDbContext db, CancellationToken ct)
    {
        var read = 0;
        var updated = 0;
        var unchanged = 0;
        int? lastId = null;

        while (true)
        {
            // Keyset theo Id tăng: xử lý được ID không liên tục. Lô đầu không có điều kiện Id > lastId
            // nên không bỏ qua Id đầu hợp lệ (kể cả 0 hoặc âm nếu DB cho phép).
            var query = db.Users.AsNoTracking();
            if (lastId is not null) query = query.Where(user => user.Id > lastId);
            // Chỉ tải trường cần thiết, materialize hết rồi mới ghi nên reader đã được giải phóng.
            var batch = await query
                .OrderBy(user => user.Id)
                .Select(user => new { user.Id, user.DisplayName, user.Email, user.SearchText })
                .Take(BatchSize)
                .ToListAsync(ct);
            if (batch.Count == 0) break;
            lastId = batch[^1].Id;
            read += batch.Count;

            var changes = batch
                .Select(row => (row.Id, Expected: AccountNormalization.BuildSearchText(row.DisplayName, row.Email), row.SearchText))
                .Where(row => !string.Equals(row.SearchText, row.Expected, StringComparison.Ordinal))
                .Select(row => (row.Id, row.Expected))
                .ToList();
            unchanged += batch.Count - changes.Count;
            if (changes.Count == 0) continue;

            // Ghi nguyên tử cả lô: lỗi giữa lô rollback toàn bộ, lô trước đã commit giữ nguyên.
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            try
            {
                foreach (var (id, expected) in changes)
                {
                    var affected = await db.Users
                        .Where(user => user.Id == id)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.SearchText, expected), ct);
                    // Cập nhật theo PK phải tác động đúng một dòng; nếu không, dừng thay vì báo thành công giả.
                    if (affected != 1)
                        throw new InvalidOperationException($"Backfill expected one row for user {id}, affected {affected}.");
                    updated += affected;
                }
                await transaction.CommitAsync(ct);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
        }

        return new BackfillResult(read, updated, unchanged);
    }
}
