using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

/// <summary>
/// Bootstrap Admin đầu tiên qua CLI (Spec I1): email do cấu hình, mật khẩu nhập kín (không log),
/// chạy lại không ghi đè mật khẩu hay nâng quyền email trùng, gửi xác nhận đến đúng email.
/// Không có API bootstrap công khai; lỗi mail sau commit có đường phục hồi qua resend.
/// </summary>
public static class BootstrapAdmin
{
    public static async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        var configuration = services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();
        var email = configuration["BootstrapAdmin:Email"]?.Trim();
        var password = configuration["BootstrapAdmin:Password"];
        var displayName = configuration["BootstrapAdmin:DisplayName"]?.Trim() ?? "Quản trị viên";
        var db = services.GetRequiredService<BlogDbContext>();
        var time = services.GetRequiredService<TimeProvider>();
        var mail = services.GetRequiredService<IMailSender>();
        var verifications = services.GetRequiredService<EmailVerificationService>();

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
            throw new InvalidOperationException("Thiếu BootstrapAdmin:Email hoặc BootstrapAdmin:Password.");
        if (password.Length is < 12 or > 128)
            throw new InvalidOperationException("BootstrapAdmin:Password phải có 12–128 ký tự.");
        if (displayName.Length is < 2 or > 80)
            throw new InvalidOperationException("BootstrapAdmin:DisplayName phải có 2–80 ký tự.");

        var normalized = email.ToUpperInvariant();
        var now = time.GetUtcNow().UtcDateTime;
        string? rawToken = null;
        string? adminEmail = null;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            try
            {
                var existing = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);
                if (existing is not null)
                {
                    // Chạy lại an toàn: không ghi đè mật khẩu, không nâng quyền, không mở khóa,
                    // không tự đánh dấu EmailConfirmed và không gửi lại thư xác nhận.
                    await transaction.RollbackAsync(CancellationToken.None);
                    return;
                }
                var adminRoleId = await db.Roles.Where(r => r.Code == "Admin").Select(r => r.Id).SingleAsync(ct);
                var user = new WebBlog.Api.Models.AppUser
                {
                    Email = email, NormalizedEmail = normalized,
                    DisplayName = AccountNormalization.NormalizeDisplayName(displayName),
                    SearchText = "", RoleId = adminRoleId, IsActive = true, EmailConfirmed = false,
                    DeletedAt = null, Version = 1, CreatedAt = now, UpdatedAt = now
                };
                user.PasswordHash = services.GetRequiredService<Microsoft.AspNetCore.Identity.IPasswordHasher<WebBlog.Api.Models.AppUser>>()
                    .HashPassword(user, password);
                user.SearchText = AccountNormalization.BuildSearchText(user.DisplayName, email);
                db.Users.Add(user);
                await db.SaveChangesAsync(ct);
                rawToken = EmailVerificationService.CreateToken(db, user.Id, now);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                adminEmail = user.Email;
            }
            catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteErrorCode: 19, SqliteExtendedErrorCode: 2067 })
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return;
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
        }

        // Gửi mail SAU khi transaction đã đóng: không giữ SQLite write lock trong lúc gọi SMTP.
        // Lỗi mail không rollback Admin/token; resend là đường phục hồi (không tạo admin thứ hai).
        try
        {
            await verifications.SendAsync(adminEmail!, rawToken!, ct);
        }
        catch (Exception error) when (EmailVerificationService.IsMailFailure(error, ct))
        {
            throw new InvalidOperationException("Không gửi được email xác minh Admin; hãy dùng resend khi mail sẵn sàng.");
        }
    }
}
