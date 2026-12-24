using System.Text.Json;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Mail sender dùng riêng khi biến TestingMail__OutboxDir được đặt (UI test P2/P3).
/// Ghi link xác minh vào file JSON trong thư mục tạm để Playwright đọc token,
/// không in token ra stdout/log, không tồn tại ở cấu hình production.
/// </summary>
public sealed class OutboxMailSender(IConfiguration configuration) : IMailSender
{
    public async Task SendVerificationAsync(string email, string verificationUrl, CancellationToken ct)
    {
        var dir = configuration["TestingMail:OutboxDir"];
        if (string.IsNullOrWhiteSpace(dir)) throw new MailUnavailableException();
        Directory.CreateDirectory(dir);
        var fileName = $"verify-{Guid.NewGuid():N}.json";
        await File.WriteAllTextAsync(Path.Combine(dir, fileName),
            JsonSerializer.Serialize(new { email, url = verificationUrl }), ct);
    }

    public Task SendPasswordChangedAsync(string email, CancellationToken ct) => Task.CompletedTask;
}
