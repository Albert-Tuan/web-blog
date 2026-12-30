using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Services;

/// <summary>Cấu hình SMTP, đọc từ biến môi trường Mail__*. Mật khẩu không ghi vào repo.</summary>
public sealed class MailOptions
{
    public const string SectionName = "Mail";

    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string From { get; set; } = "";
}

/// <summary>Gửi mail thật cho module Identity. Luôn dùng kết nối mã hóa; không ghi link xác minh vào log.</summary>
public sealed class SmtpMailSender(IOptions<MailOptions> options, ILogger<SmtpMailSender> logger) : IMailSender
{
    private readonly MailOptions mail = options.Value;

    public Task SendVerificationAsync(string email, string verificationUrl, CancellationToken ct) =>
        SendAsync(email, "Xác minh email DevDiary",
            $"Chào bạn,\n\nMở link sau để xác minh email cho tài khoản DevDiary:\n{verificationUrl}\n\nNếu bạn không đăng ký, hãy bỏ qua thư này.", ct);

    public Task SendPasswordChangedAsync(string email, CancellationToken ct) =>
        SendAsync(email, "Mật khẩu DevDiary đã được đổi",
            "Chào bạn,\n\nMật khẩu tài khoản DevDiary của bạn vừa được đổi. Nếu không phải bạn, hãy liên hệ quản trị viên ngay.", ct);

    internal static MimeMessage CreateMessage(string from, string to, string subject, string body)
    {
        var message = new MimeMessage { Subject = subject, Body = new TextPart("plain") { Text = body } };
        message.From.Add(MailboxAddress.Parse(from));
        message.To.Add(MailboxAddress.Parse(to));
        return message;
    }

    private async Task SendAsync(string to, string subject, string body, CancellationToken ct)
    {
        try
        {
            using var client = new SmtpClient { Timeout = 10_000 };
            // Cổng 465 mã hóa ngay từ đầu, cổng khác bắt buộc STARTTLS.
            var security = mail.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
            await client.ConnectAsync(mail.Host, mail.Port, security, ct);
            if (mail.Username != "") await client.AuthenticateAsync(mail.Username, mail.Password, ct);
            await client.SendAsync(new SendRequest(CreateMessage(mail.From, to, subject, body)), ct);
            await client.DisconnectAsync(true, ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Identity hiểu lỗi này là "chưa gửi được mail" và cho người dùng gửi lại.
            logger.LogError("Gửi mail thất bại: {Error}", error.GetType().Name);
            throw new MailUnavailableException();
        }
    }
}
