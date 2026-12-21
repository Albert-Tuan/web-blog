namespace WebBlog.Api.Shared;

/// <summary>
/// Đọc hạn Premium đang có hiệu lực của một user.
/// TV3 hiện thực trong ServicesModule; trả null khi chưa mua hoặc đã hết hạn.
/// </summary>
public interface IPremiumReader
{
    Task<DateTime?> ActiveUntilAsync(int userId, DateTime nowUtc, CancellationToken ct);
}
