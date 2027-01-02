using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Vòng đời xác minh email (P2): tạo token ngẫu nhiên an toàn, chỉ lưu hash SHA-256 trong DB,
/// tiêu thụ đúng một lần trong cùng giao dịch với việc xác nhận user, resend có cooldown 60s
/// và thu hồi token cũ chưa dùng. Thời gian lấy từ TimeProvider để test expiry/cooldown tất định.
/// Mọi lời gọi IMailSender diễn ra SAU khi write transaction đã commit/rollback.
/// </summary>
public sealed class EmailVerificationService(
    WriteTransaction writes, TimeProvider time, IMailSender mail, Microsoft.Extensions.Options.IOptions<IdentityMailOptions> options)
{
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);

    public enum IssueResult { Issued, Cooldown, MailUnavailable }

    /// <summary>
    /// Tạo token cho user chưa xác nhận (gọi sau khi user đã có Id thật).
    /// Trả token thô để gửi mail SAU KHI commit; không lưu token thô vào DB hay log.
    /// </summary>
    public static string CreateToken(BlogDbContext db, int userId, DateTime now)
    {
        var raw = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        db.EmailVerifications.Add(new EmailVerification
        {
            UserId = userId,
            TokenHash = Hash(raw),
            CreatedAt = now,
            ExpiresAt = now.Add(TokenLifetime),
            UsedAt = null,
            RevokedAt = null
        });
        return raw;
    }

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    /// <summary>
    /// Lỗi có thể phục hồi từ IMailSender: mail chưa cấu hình/thất bại/hủy. Không nuốt lỗi lập trình.
    /// Cancellation của client được propagate nguyên (không biến thành 503 giả).
    /// </summary>
    public static bool IsMailFailure(Exception error, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || error is OperationCanceledException && ct.IsCancellationRequested) return false;
        return error is MailUnavailableException or HttpRequestException or TimeoutException or IOException
            or InvalidOperationException || error.InnerException is MailUnavailableException or HttpRequestException
            or TimeoutException or IOException or InvalidOperationException;
    }

    /// <summary>Gửi mail chứa link xác minh sau khi user/token đã commit; lỗi mail không rollback user.</summary>
    public async Task SendAsync(string email, string rawToken, CancellationToken ct)
    {
        var origin = options.Value.PublicOrigin.TrimEnd('/');
        await mail.SendVerificationAsync(email, $"{origin}/verify-email#token={rawToken}", ct);
    }

    /// <summary>Tiêu thụ token đúng một lần và xác nhận EmailConfirmed trong cùng giao dịch.</summary>
    public async Task<bool> VerifyAsync(string? rawToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawToken) || rawToken.Length > 128) return false;
        var hash = Hash(rawToken);
        return await writes.RunAsync(async (db, token) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            // Chỉ nhận token còn hiệu lực, chưa dùng, chưa thu hồi và user còn dùng được.
            var row = await db.EmailVerifications.AsNoTracking()
                .Where(v => v.TokenHash == hash && v.UsedAt == null && v.RevokedAt == null && v.ExpiresAt > now)
                .Join(db.Users.Where(u => u.IsActive && u.DeletedAt == null && !u.EmailConfirmed),
                    v => v.UserId, u => u.Id, (v, u) => new { v.Id, UserId = u.Id })
                .SingleOrDefaultAsync(token);
            if (row is null) return false;

            var consumed = await db.EmailVerifications
                .Where(v => v.Id == row.Id && v.UsedAt == null && v.RevokedAt == null && v.ExpiresAt > now)
                .ExecuteUpdateAsync(set => set.SetProperty(v => v.UsedAt, now), token);
            if (consumed != 1) return false;

            await db.Users.Where(u => u.Id == row.UserId)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(u => u.EmailConfirmed, true)
                    .SetProperty(u => u.UpdatedAt, now)
                    .SetProperty(u => u.Version, u => u.Version + 1), token);

            // Thu hồi mọi token cũ chưa dùng của user trong cùng transaction.
            await db.EmailVerifications
                .Where(v => v.UserId == row.UserId && v.Id != row.Id && v.UsedAt == null && v.RevokedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(v => v.RevokedAt, now), token);
            return true;
        }, result => result, ct);
    }

    /// <summary>
    /// Gửi lại token cho email chưa xác nhận. Mọi trạng thái tài khoản đều cùng 202, cùng body;
    /// riêng cooldown 60s chỉ xảy ra với email chưa xác nhận có token gần nhất → 429.
    /// Không giữ write transaction trong lúc gọi SMTP; lỗi mail trả MailUnavailable để resend lại sau.
    /// </summary>
    public async Task<IssueResult> ResendAsync(string email, CancellationToken ct)
    {
        var normalized = email.Trim().ToUpperInvariant();
        var outcome = await writes.RunAsync(async (db, token) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            var user = await db.Users.AsNoTracking()
                .SingleOrDefaultAsync(u => u.NormalizedEmail == normalized && u.DeletedAt == null, token);
            if (user is null || user.EmailConfirmed || !user.IsActive)
                return (IssueResult.Issued, (string?)null, (string?)null);

            var latest = await db.EmailVerifications.AsNoTracking()
                .Where(v => v.UserId == user.Id && v.RevokedAt == null)
                .OrderByDescending(v => v.CreatedAt)
                .Select(v => v.CreatedAt)
                .FirstOrDefaultAsync(token);
            if (latest != default && now < latest.Add(ResendCooldown))
                return (IssueResult.Cooldown, (string?)null, (string?)null);

            await db.EmailVerifications
                .Where(v => v.UserId == user.Id && v.UsedAt == null && v.RevokedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(v => v.RevokedAt, now), token);
            var raw = CreateToken(db, user.Id, now);
            await db.SaveChangesAsync(token);
            return (IssueResult.Issued, user.Email, raw);
        }, result => result.Item1 != IssueResult.Cooldown, ct);

        if (outcome.Item1 != IssueResult.Issued || outcome.Item2 is null || outcome.Item3 is null)
            return outcome.Item1;

        try
        {
            await SendAsync(outcome.Item2, outcome.Item3, ct);
            return IssueResult.Issued;
        }
        catch (Exception error) when (IsMailFailure(error, ct))
        {
            return IssueResult.MailUnavailable;
        }
    }

    /// <summary>Thu hồi token chưa dùng khi khóa/xóa tài khoản (dùng chung với AdminAccountService).</summary>
    public static Task RevokePendingAsync(BlogDbContext db, int userId, DateTime now, CancellationToken ct) =>
        db.EmailVerifications
            .Where(v => v.UserId == userId && v.UsedAt == null && v.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(v => v.RevokedAt, now), ct);
}
