using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Services;

/// <summary>
/// Bản F0 của <see cref="IPremiumReader"/>: chưa có bảng đơn/kỳ nên luôn trả null.
/// S2 thay bằng truy vấn thật từ Payments JOIN Subscriptions; giữ nguyên chữ ký.
/// </summary>
public sealed class PremiumReaderF0 : IPremiumReader
{
    public Task<DateTime?> ActiveUntilAsync(int userId, DateTime nowUtc, CancellationToken ct) =>
        Task.FromResult<DateTime?>(null);
}
