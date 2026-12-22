namespace WebBlog.Api.Shared;

/// <summary>
/// Người gọi của request hiện tại sau khi xác thực.
/// Khách chưa đăng nhập luôn là <c>(null, null, false)</c>.
/// IsAdmin chỉ được dựng từ dữ liệu đã xác minh, không lấy từ form hay cache.
/// </summary>
public sealed record Actor(int? Id, string? DisplayName, bool IsAdmin);
