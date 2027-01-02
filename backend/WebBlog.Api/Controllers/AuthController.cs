using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Auth;
using WebBlog.Api.Contracts;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Controllers;

[ApiController]
[Route("api")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AuthController(BlogDbContext db, IPasswordHasher<AppUser> hasher,
    DummyPasswordHash dummyHash, IAntiforgery antiforgery, SessionService sessions,
    EmailVerificationService verifications, TimeProvider time) : ControllerBase
{
    [HttpGet("auth/csrf")]
    public IActionResult Csrf()
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new { Token = tokens.RequestToken });
    }

    [HttpPost("auth/register"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct)
    {
        var normalizedEmail = request.Email.ToUpperInvariant();
        if (await db.Users.AnyAsync(user => user.NormalizedEmail == normalizedEmail, ct))
            return Problem(statusCode: 409, title: "Email đã được đăng ký.");

        var displayName = AccountNormalization.NormalizeDisplayName(request.DisplayName);
        var now = time.GetUtcNow().UtcDateTime;
        var user = new AppUser
        {
            Email = request.Email, NormalizedEmail = normalizedEmail,
            DisplayName = displayName,
            SearchText = AccountNormalization.BuildSearchText(displayName, request.Email),
            RoleId = Role.UserId, IsActive = true, EmailConfirmed = false, DeletedAt = null,
            Version = 1, CreatedAt = now, UpdatedAt = now
        };
        user.PasswordHash = hasher.HashPassword(user, request.Password);
        db.Users.Add(user);
        string rawToken;
        try
        {
            await db.SaveChangesAsync(ct);
            // UserId có thật sau khi insert; token được ghi cùng transaction nếu transmitter hỗ trợ.
            rawToken = EmailVerificationService.CreateToken(db, user.Id, now);
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteErrorCode: 19, SqliteExtendedErrorCode: 2067 })
        {
            return Problem(statusCode: 409, title: "Email đã được đăng ký.");
        }

        // P2: commit user + token TRƯỚC, gửi mail SAU (không giữ SQLite write transaction khi gọi SMTP).
        // Lỗi mail trả 503 có đường phục hồi rõ ràng qua resend (không tạo user thứ hai, không phát phiên).
        try
        {
            await verifications.SendAsync(user.Email, rawToken, ct);
        }
        catch (Exception error) when (EmailVerificationService.IsMailFailure(error, ct))
        {
            // Không log token, verificationUrl hay mật khẩu; chỉ báo trạng thái dịch vụ.
            return CodeProblem(503, "mail_unavailable", "Không gửi được email xác minh. Vui lòng dùng Gửi lại thư.");
        }
        return StatusCode(202, new { verificationRequired = true, resendAfterSeconds = 60 });
    }

    [HttpPost("auth/verify-email"), EnableRateLimiting("auth")]
    public async Task<IActionResult> VerifyEmail(VerifyEmailRequest request, CancellationToken ct)
    {
        if (!await verifications.VerifyAsync(request.Token, ct))
            return CodeProblem(400, "verification_invalid", "Mã xác minh không hợp lệ, đã dùng hoặc đã hết hạn.");
        return NoContent();
    }

    [HttpPost("auth/resend-verification"), EnableRateLimiting("auth")]
    public async Task<IActionResult> ResendVerification(ResendVerificationRequest request, CancellationToken ct)
    {
        var result = await verifications.ResendAsync(request.Email, ct);
        // Mọi trạng thái tài khoản (không tồn tại/chưa xác nhận/đã xác nhận/khóa/xóa mềm) đều cùng 202,
        // cùng body. Riêng cooldown 60s của email chưa xác nhận trả 429 (không phụ thuộc tồn tại).
        if (result == EmailVerificationService.IssueResult.Cooldown)
            return CodeProblem(429, "resend_cooldown", "Vui lòng đợi 60 giây trước khi gửi lại.");
        if (result == EmailVerificationService.IssueResult.MailUnavailable)
            return CodeProblem(503, "mail_unavailable", "Không gửi được email xác minh. Vui lòng thử lại sau.");
        return StatusCode(202, new { verificationRequired = true, resendAfterSeconds = 60 });
    }

    [HttpPost("auth/login"), EnableRateLimiting("auth")]
    public async Task<ActionResult<UserResponse>> Login(LoginRequest request, CancellationToken ct) =>
        await AuthenticateAsync(request, adminOnly: false, ct);

    [HttpPost("auth/admin-login"), EnableRateLimiting("auth")]
    public async Task<ActionResult<UserResponse>> AdminLogin(LoginRequest request, CancellationToken ct) =>
        await AuthenticateAsync(request, adminOnly: true, ct);

    private async Task<ActionResult<UserResponse>> AuthenticateAsync(LoginRequest request, bool adminOnly, CancellationToken ct)
    {
        var email = request.Email.ToUpperInvariant();
        var user = await db.Users.SingleOrDefaultAsync(user => user.NormalizedEmail == email, ct);
        var hasPassword = !string.IsNullOrEmpty(user?.PasswordHash);
        var verification = hasher.VerifyHashedPassword(user ?? new AppUser(),
            hasPassword ? user!.PasswordHash! : dummyHash.Value, request.Password);
        if (user is null || !hasPassword || verification == PasswordVerificationResult.Failed)
            return InvalidCredentials();

        // D19: chỉ sau khi đúng mật khẩu mới phân biệt trạng thái tài khoản.
        if (user.DeletedAt is not null || !user.IsActive) return InvalidCredentials();
        if (!user.EmailConfirmed) return CodeProblem(403, "email_unconfirmed", "Vui lòng xác minh email trước khi đăng nhập.");

        var roleCode = await db.Roles.Where(role => role.Id == user.RoleId).Select(role => role.Code)
            .SingleOrDefaultAsync(ct);
        if (roleCode is not ("Admin" or "User")) return InvalidCredentials();
        if (adminOnly && roleCode != "Admin") return CodeProblem(403, "admin_required", "Tài khoản không có quyền quản trị.");

        var authProperties = new AuthenticationProperties
        {
            IsPersistent = true, ExpiresUtc = null, AllowRefresh = false
        };
        authProperties.Items["reauth"] = "password";
        authProperties.Items["reauth_time"] = time.GetUtcNow().UtcDateTime.ToString("O");
        var rehashed = verification == PasswordVerificationResult.SuccessRehashNeeded
            ? hasher.HashPassword(user, request.Password) : null;
        var session = await sessions.StartAsync(user.Id, CurrentSessionId, ct, async () =>
        {
            if (rehashed is null) return;
            user.PasswordHash = rehashed;
            await db.SaveChangesAsync(ct);
        });
        if (session is null) return InvalidCredentials();

        await SignInAsync(user, roleCode, session, authProperties);
        return Ok(UserResponse.From(user, roleCode));
    }

    [HttpGet("auth/me"), Authorize]
    public async Task<ActionResult<UserResponse>> Me(CancellationToken ct)
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == id, ct);
        if (user is null || !user.EmailConfirmed) return Unauthorized();
        var role = await RoleCodeAsync(user.RoleId, ct);
        return Ok(UserResponse.From(user, role));
    }

    [HttpPost("auth/logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var sessionId = User.FindFirstValue("session_id");
        if (sessionId is not null && int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            await db.AuthSessions.Where(session => session.Id == sessionId && session.UserId == userId).ExecuteDeleteAsync(ct);
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    [HttpGet("me/profile"), Authorize]
    public async Task<ActionResult<ProfileResponse>> GetProfile(CancellationToken ct)
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id && u.DeletedAt == null, ct);
        if (user is null || !user.EmailConfirmed) return Unauthorized();
        var role = await RoleCodeAsync(user.RoleId, ct);
        return Ok(ProfileResponse.From(user, role));
    }

    [HttpPut("me/profile"), Authorize]
    public async Task<ActionResult<ProfileResponse>> UpdateProfile(UpdateProfileRequest request, CancellationToken ct)
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var displayName = AccountNormalization.NormalizeDisplayName(request.DisplayName);
        var normalizedPhone = request.PhoneNumber?.Trim();
        var address = request.Address?.Trim();
        var now = time.GetUtcNow().UtcDateTime;

        var rows = await db.Users
            .Where(u => u.Id == id && u.Version == request.Version && u.IsActive && u.DeletedAt == null && u.EmailConfirmed)
            .ExecuteUpdateAsync(set => set
                .SetProperty(u => u.DisplayName, displayName)
                .SetProperty(u => u.BirthYear, request.BirthYear)
                .SetProperty(u => u.Address, address)
                .SetProperty(u => u.PhoneNumber, normalizedPhone)
                .SetProperty(u => u.SearchText, AccountNormalization.BuildSearchText(displayName, ""))
                .SetProperty(u => u.Version, u => u.Version + 1)
                .SetProperty(u => u.UpdatedAt, now), ct);
        if (rows == 0)
        {
            var exists = await db.Users.AnyAsync(u => u.Id == id && u.DeletedAt == null, ct);
            return exists
                ? CodeProblem(409, "stale_version", "Hồ sơ đã thay đổi ở nơi khác. Vui lòng tải lại.")
                : Unauthorized();
        }
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == id, ct);
        // SearchText = SearchKey.From(DisplayName + " " + Email) theo hợp đồng D17.
        var expected = AccountNormalization.BuildSearchText(user.DisplayName, user.Email);
        if (user.SearchText != expected)
        {
            await db.Users.Where(u => u.Id == id && u.Version == user.Version)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.SearchText, expected), ct);
            user.SearchText = expected;
        }
        var role = await RoleCodeAsync(user.RoleId, ct);
        return Ok(ProfileResponse.From(user, role));
    }

    [HttpPut("me/password"), Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id && u.IsActive && u.DeletedAt == null, ct);
        if (user is null || string.IsNullOrEmpty(user.PasswordHash)) return BadRequest("Tài khoản chưa có mật khẩu để đổi.");
        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword);
        if (result == PasswordVerificationResult.Failed)
            return CodeProblem(400, "invalid_current_password", "Mật khẩu hiện tại không đúng.");

        var newHash = hasher.HashPassword(user, request.NewPassword);
        var now = time.GetUtcNow().UtcDateTime;
        // Cập nhật hash, tăng Version và thu hồi mọi phiên trong CÙNG giao dịch.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            user.PasswordHash = newHash;
            user.Version++;
            user.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await sessions.RevokeAllAsync(user.Id, ct);
            await transaction.CommitAsync(ct);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    private string? CurrentSessionId => User.FindFirstValue("session_id");

    private async Task<string?> RoleCodeAsync(int roleId, CancellationToken ct) =>
        await db.Roles.AsNoTracking().Where(r => r.Id == roleId).Select(r => r.Code).SingleOrDefaultAsync(ct);

    private static ActionResult InvalidCredentials() =>
        new ObjectResult(new ProblemDetails
        {
            Status = StatusCodes.Status401Unauthorized,
            Title = "Email hoặc mật khẩu không đúng.",
            Extensions = { ["code"] = "invalid_credentials" }
        }) { StatusCode = StatusCodes.Status401Unauthorized };

    private static ActionResult CodeProblem(int status, string code, string title) =>
        new ObjectResult(new ProblemDetails
        {
            Status = status, Title = title, Extensions = { ["code"] = code }
        }) { StatusCode = status };

    private async Task SignInAsync(AppUser user, string? roleCode, AuthSession session,
        AuthenticationProperties? properties = null)
    {
        // Admin claim chỉ khi đã xác nhận email (P2 đã chặn chưa xác nhận ở login).
        var reauthTime = properties is not null && properties.Items.TryGetValue("reauth_time", out var raw)
            ? raw : null;
        properties?.Items.Remove("reauth_time");
        var reauthAt = properties?.Items.Remove("reauth") == true ? reauthTime : null;
        // Chỉ giữ again_time nếu là timestamp UTC hợp lệ từ server (không tin frontend).
        if (reauthAt is not null && (!DateTime.TryParse(reauthAt, null,
            System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)
            || parsed.Kind != DateTimeKind.Utc || parsed > time.GetUtcNow().UtcDateTime))
            reauthAt = null;
        var principal = SessionValidator.BuildPrincipal(new SessionIdentity(user.Id,
            SessionValidator.PublicName(user.Id, user.DisplayName),
            SessionValidator.ResolvedRole(roleCode, user.EmailConfirmed), session.Id), reauthAt);
        properties ??= new AuthenticationProperties
        {
            IsPersistent = true, ExpiresUtc = new DateTimeOffset(session.ExpiresAt), AllowRefresh = false
        };
        properties.ExpiresUtc ??= new DateTimeOffset(session.ExpiresAt);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, properties);
    }
}
