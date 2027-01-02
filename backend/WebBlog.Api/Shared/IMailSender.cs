namespace WebBlog.Api.Shared;

/// <summary>
/// Hợp đồng gửi email dùng chung. Production do TV3 cài SMTP; test dùng fake thu link trong bộ nhớ.
/// Không ghi token hay mật khẩu vào log.
/// </summary>
public interface IMailSender
{
    /// <summary>Gửi thư xác minh tới <paramref name="email"/> kèm link đã chứa token.</summary>
    Task SendVerificationAsync(string email, string verificationUrl, CancellationToken ct);

    /// <summary>Gửi thư thông báo đã đổi mật khẩu (không chứa mật khẩu).</summary>
    Task SendPasswordChangedAsync(string email, CancellationToken ct);
}

/// <summary>
/// Mail sender khi chưa cấu hình SMTP production: báo rõ tính năng chưa sẵn sàng,
/// không giả lập gửi thành công ở production. Trong Testing, test thay bằng fake.
/// </summary>
public sealed class UnconfiguredMailSender : IMailSender
{
    public Task SendVerificationAsync(string email, string verificationUrl, CancellationToken ct) =>
        throw new MailUnavailableException();

    public Task SendPasswordChangedAsync(string email, CancellationToken ct) =>
        throw new MailUnavailableException();
}

public sealed class MailUnavailableException : Exception
{
    public MailUnavailableException() : base("Dịch vụ gửi email chưa sẵn sàng.") { }
}
