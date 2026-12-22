namespace WebBlog.Api.Modules.Services;

/// <summary>
/// Khóa cấu hình Storage (không chứa secret). MediaRoot là nơi lưu ảnh tải lên,
/// KeysRoot là nơi lưu khóa DataProtection trên volume bền vững.
/// </summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string? MediaRoot { get; set; }
    public string? KeysRoot { get; set; }
}

/// <summary>
/// Khóa cấu hình Proxy. Chỉ địa chỉ trong TrustedProxies mới được tin header X-Forwarded-*.
/// </summary>
public sealed class ProxyOptions
{
    public const string SectionName = "Proxy";

    public string[] TrustedProxies { get; set; } = [];
    public int ForwardLimit { get; set; } = 1;
}
