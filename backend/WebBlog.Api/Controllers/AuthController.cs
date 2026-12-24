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

namespace WebBlog.Api.Controllers;

[ApiController]
[Route("api/auth")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AuthController(BlogDbContext db, IPasswordHasher<AppUser> hasher,
    DummyPasswordHash dummyHash, IAntiforgery antiforgery, SessionService sessions, TimeProvider time) : ControllerBase
{
    [HttpGet("csrf")]
    public IActionResult Csrf()
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new { Token = tokens.RequestToken });
    }

    [HttpPost("register"), EnableRateLimiting("auth")]
    public async Task<ActionResult<UserResponse>> Register(RegisterRequest request, CancellationToken ct)
    {
        var normalizedEmail = request.Email.ToUpperInvariant();
        if (await db.Users.AnyAsync(user => user.NormalizedEmail == normalizedEmail, ct))
            return Problem(statusCode: 409, title: "Email đã được đăng ký.");

        // F0 chưa gửi displayName: dùng tên trung tính thay vì email. TV3 đổi dữ liệu cũ thành "Thành viên {id}".
        const string defaultDisplayName = "Thành viên";
        var now = time.GetUtcNow().UtcDateTime;
        var user = new AppUser
        {
            Email = request.Email, NormalizedEmail = normalizedEmail,
            DisplayName = AccountNormalization.NormalizeDisplayName(defaultDisplayName),
            SearchText = AccountNormalization.BuildSearchText(defaultDisplayName, request.Email),
            RoleId = Role.UserId, IsActive = true, EmailConfirmed = false, DeletedAt = null,
            Version = 1, CreatedAt = now, UpdatedAt = now
        };
        user.PasswordHash = hasher.HashPassword(user, request.Password);
        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteErrorCode: 19, SqliteExtendedErrorCode: 2067 })
        {
            // The unique index also protects concurrent registrations of the same email.
            return Problem(statusCode: 409, title: "Email đã được đăng ký.");
        }
        // P1: register vẫn cấp phiên và trả 201 (chỉ P2 mới tách sang 202 + xác nhận email).
        var session = await sessions.StartAsync(user.Id, CurrentSessionId, ct);
        if (session is not null) await SignInAsync(user, session);
        return CreatedAtAction(nameof(Me), UserResponse.From(user));
    }

    [HttpPost("login"), EnableRateLimiting("auth")]
    public async Task<ActionResult<UserResponse>> Login(LoginRequest request, CancellationToken ct)
    {
        var email = request.Email.ToUpperInvariant();
        var user = await db.Users.SingleOrDefaultAsync(user => user.NormalizedEmail == email, ct);
        // Tài khoản không có hash thật (Google-only) vẫn chạy phép tính giả để giữ luồng xử lý tương tự,
        // nhưng luôn bị từ chối đăng nhập bằng mật khẩu: không tạo phiên, không rehash.
        var hasPassword = !string.IsNullOrEmpty(user?.PasswordHash);
        var verification = hasher.VerifyHashedPassword(user ?? new AppUser(),
            hasPassword ? user!.PasswordHash! : dummyHash.Value, request.Password);
        if (user is null || !hasPassword || verification == PasswordVerificationResult.Failed)
            return InvalidCredentials();

        // D19: tài khoản khóa hoặc xóa mềm trả cùng 401 chung, không lộ email_unconfirmed.
        // Hash mới (nếu cần rehash) tính trước, không giữ khóa ghi khi băm; sau đó cấp phiên và
        // ghi rehash trong CÙNG giao dịch: lỗi ghi rehash rollback cả phiên, không để dòng phiên mồ côi.
        var rehashed = verification == PasswordVerificationResult.SuccessRehashNeeded
            ? hasher.HashPassword(user!, request.Password) : null;
        var session = await sessions.StartAsync(user!.Id, CurrentSessionId, ct, async () =>
        {
            if (rehashed is null) return;
            user.PasswordHash = rehashed;
            await db.SaveChangesAsync(ct);
        });
        if (session is null) return InvalidCredentials();

        await SignInAsync(user, session);
        return Ok(UserResponse.From(user));
    }

    [HttpGet("me"), Authorize]
    public async Task<ActionResult<UserResponse>> Me(CancellationToken ct)
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == id, ct);
        return user is null ? Unauthorized() : Ok(UserResponse.From(user));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        // Idempotent: an expired/missing session can still be signed out.
        // Chỉ thu hồi đúng phiên hiện tại của đúng chủ phiên, không đụng thiết bị khác.
        var sessionId = User.FindFirstValue("session_id");
        if (sessionId is not null && int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            await db.AuthSessions.Where(session => session.Id == sessionId && session.UserId == userId).ExecuteDeleteAsync(ct);
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    private string? CurrentSessionId => User.FindFirstValue("session_id");

    private static ActionResult InvalidCredentials() =>
        new ObjectResult(new ProblemDetails
        {
            Status = StatusCodes.Status401Unauthorized,
            Title = "Email hoặc mật khẩu không đúng.",
            Extensions = { ["code"] = "invalid_credentials" }
        }) { StatusCode = StatusCodes.Status401Unauthorized };

    private async Task SignInAsync(AppUser user, AuthSession session)
    {
        // Cùng quy tắc dựng principal với SessionValidator ở request sau (tên công khai, role hợp lệ).
        var roleCode = await db.Roles.Where(role => role.Id == user.RoleId).Select(role => role.Code)
            .SingleOrDefaultAsync();
        var principal = SessionValidator.BuildPrincipal(new SessionIdentity(user.Id,
            SessionValidator.PublicName(user.Id, user.DisplayName),
            SessionValidator.ResolvedRole(roleCode, user.EmailConfirmed), session.Id));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            principal, new AuthenticationProperties
            {
                IsPersistent = true, ExpiresUtc = new DateTimeOffset(session.ExpiresAt), AllowRefresh = false
            });
    }
}
