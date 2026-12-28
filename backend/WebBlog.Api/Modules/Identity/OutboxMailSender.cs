using Microsoft.Extensions.Configuration;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Mail outbox chỉ dành cho test: ghi nội dung thư (kèm link xác minh) vào thư mục tạm riêng
/// để runner lấy token. Không bao giờ được đăng ký tự động trong production.
/// </summary>
public sealed class OutboxMailSender(IConfiguration configuration, IWebHostEnvironment environment) : IMailSender
{
    private const string ConfigKey = "TestingMail:OutboxDir";

    /// <summary>
    /// Chỉ bật khi chạy trong môi trường Testing VÀ cấu hình thư mục outbox tạm.
    /// Production dù có biến TestingMail__OutboxDir vẫn dùng UnconfiguredMailSender (không ghi token ra file).
    /// </summary>
    public static bool ShouldRegister(WebApplicationBuilder builder)
    {
        if (!builder.Environment.IsEnvironment("Testing")) return false;
        return !string.IsNullOrWhiteSpace(builder.Configuration[ConfigKey]);
    }

    public Task SendVerificationAsync(string email, string verificationUrl, CancellationToken ct)
    {
        var directory = configuration[ConfigKey];
        if (string.IsNullOrWhiteSpace(directory) || !environment.IsEnvironment("Testing"))
            throw new MailUnavailableException();
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, $"verification-{Guid.NewGuid():N}.txt");
        return File.WriteAllTextAsync(file, System.Text.Json.JsonSerializer.Serialize(new { email, url = verificationUrl }), ct);
    }

    public Task SendPasswordChangedAsync(string email, CancellationToken ct)
    {
        var directory = configuration[ConfigKey];
        if (string.IsNullOrWhiteSpace(directory) || !environment.IsEnvironment("Testing"))
            throw new MailUnavailableException();
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, $"password-changed-{Guid.NewGuid():N}.txt");
        return File.WriteAllTextAsync(file, email, ct);
    }
}
