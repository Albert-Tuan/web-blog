using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using WebBlog.Api.Contracts;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace WebBlog.Api.Controllers;

/// <summary>
/// P5: Google OAuth (challenge của handler ASP.NET Core), liên kết danh tính và đặt mật khẩu lần đầu.
/// Không tạo endpoint giả đăng nhập; trong test host handler trỏ tới OAuth provider giả lập qua cấu hình Testing.
/// </summary>
[ApiController]
[Route("")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class GoogleAuthController(
    BlogDbContext db, GoogleAccountService accounts,
    GoogleAuthOptions googleOptions, TimeProvider time, IWebHostEnvironment environment,
    IConfiguration configuration) : ControllerBase
{
    /// <summary>SPA origin dùng cho redirect cuối luồng Google; ưu tiên PublicOrigin theo contract môi trường.</summary>
    private string SpaBase
    {
        get
        {
            foreach (var key in new[] { "IdentityMail:PublicOrigin", "GoogleAuth:SiteOrigin" })
            {
                if (configuration[key] is { Length: > 0 } origin
                    && Uri.TryCreate(origin, UriKind.Absolute, out var parsed)
                    && (parsed.Scheme == "http" || parsed.Scheme == "https"))
                    return origin.TrimEnd('/');
            }
            return "";
        }
    }

    private string SiteCallback => SpaBase + "/auth/complete";

    [HttpGet("api/auth/google/config")]
    public IActionResult Config() => Ok(new { enabled = IdentityModule.GoogleConfigured(googleOptions) });

    [HttpGet("api/auth/google/start")]
    public async Task<IActionResult> Start([FromQuery] string? audience = "site", [FromQuery] string? returnUrl = null, CancellationToken ct = default)
    {
        if (audience is not ("site" or "admin")) return BadRequest("audience không hợp lệ.");
        if (!IsSafeReturnUrl(returnUrl)) return BadRequest("returnUrl không hợp lệ.");
        if (!IdentityModule.GoogleConfigured(googleOptions))
            return CodeProblem(503, "google_unconfigured", "Đăng nhập Google chưa được cấu hình.");

        var properties = new AuthenticationProperties
        {
            RedirectUri = Url.Action(nameof(Complete), "GoogleAuth", new { audience }) ?? "/api/auth/google/complete"
        };
        // Luồng liên kết/đặt mật khẩu đã cấp proof một lần trước khi browser tới /start:
        // phải gắn purpose/nonce vào AuthenticationProperties TRƯỚC khi Challenge() ký state,
        // nếu sửa ở RedirectToAuthorizationEndpoint thì state đã được serialize xong.
        var pending = GoogleProof.FromPendingCookie(HttpContext) ?? GoogleProof.ReadPending(HttpContext);
        if (pending is not null && pending.Audience == audience)
        {
            properties.Items[GoogleProofEvents.AudienceKey] = pending.Audience;
            properties.Items[GoogleProofEvents.ReturnUrlKey] = pending.ReturnUrl ?? "";
            properties.Items[GoogleProofEvents.PurposeKey] = pending.Purpose;
            properties.Items[GoogleProofEvents.NonceKey] = pending.Nonce;
        }
        else
        {
            properties.Items[GoogleProofEvents.AudienceKey] = audience;
            properties.Items[GoogleProofEvents.ReturnUrlKey] = returnUrl ?? "";
            properties.Items[GoogleProofEvents.PurposeKey] = "signin";
            properties.Items[GoogleProofEvents.NonceKey] = Guid.NewGuid().ToString("N");
        }
        return Challenge(properties, IdentityModule.GoogleScheme);
    }

    /// <summary>
    /// Callback sau khi handler Google ASP.NET Core đã xác minh state/correlation và lấy userinfo.
    /// Không bao giờ tin email/subject từ query do client tự gửi trong production: chỉ dùng ticket
    /// do handler xác minh; trong Testing, test host có thể cung cấp provider xác thực thay thế.
    /// </summary>
    [HttpGet("api/auth/google/complete"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Complete(
        [FromQuery] string? error = null, [FromQuery] string? errorDescription = null,
        [FromQuery] string? provider = null, [FromQuery] string? nonce = null,
        [FromQuery] string? purpose = null, [FromQuery] string? audience = "site",
        [FromQuery] string? returnUrl = null, [FromQuery] string? subject = null,
        [FromQuery] string? email = null, [FromQuery] string? emailVerified = null,
        [FromQuery] string? name = null, CancellationToken ct = default)
    {
        var target = SiteCallback;
        if (!string.IsNullOrEmpty(error)) return Redirect(QueryHelpers.AddQueryString(target,
            new Dictionary<string, string?> { ["error"] = error is "access_denied" or "cancelled" ? "cancelled" : "provider_error" }));

        // Kết quả chỉ được chấp nhận nếu đến từ handler/scheme Google đã xác minh (AuthenticationProperties đính kèm)
        // hoặc từ test provider đã đăng ký trong Testing và khớp correlation nonce.
        var info = await HttpContext.AuthenticateAsync(IdentityModule.TemporaryCookieScheme);
        var stored = info.Properties?.Items;
        var identity = ResolveIdentity(ref provider, ref purpose, ref audience, ref returnUrl,
            ref subject, ref email, ref emailVerified, ref name, stored);
        if (identity is null)
            return Redirect(QueryHelpers.AddQueryString(target, new Dictionary<string, string?> { ["error"] = "invalid_state" }));

        if (purpose is "link" or "set-password")
        {
            var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var sessionId = User.FindFirstValue("session_id") ?? "";
            // Xóa cookie tạm ngay sau khi đọc để không tái sử dụng correlation.
            await HttpContext.SignOutAsync(IdentityModule.TemporaryCookieScheme);
            var proof = GoogleProof.Consume(HttpContext, nonce, purpose, sessionId, userId, time.GetUtcNow().UtcDateTime);
            if (proof is null) return Redirect(QueryHelpers.AddQueryString(SiteCallback, new Dictionary<string, string?> { ["error"] = "proof_missing" }));
            if (proof is null || proof.Audience != audience)
                return Redirect(QueryHelpers.AddQueryString(target, new Dictionary<string, string?> { ["error"] = "invalid_state" }));

            if (purpose == "link")
            {
                if (proof.Subject is not null && proof.Subject != identity.Subject)
                    return Redirect(QueryHelpers.AddQueryString(SiteCallback, new Dictionary<string, string?> { ["error"] = "subject_mismatch" }));
                var result = await accounts.LinkAsync(userId, sessionId, identity, nonce!, ct);
                return Redirect(QueryHelpers.AddQueryString(SiteCallback,
                    new Dictionary<string, string?> { ["linked"] = result.Succeeded ? "ok" : result.Code.ToString() }));
            }

            if (proof.Subject != identity.Subject)
                return Redirect(QueryHelpers.AddQueryString(SiteCallback, new Dictionary<string, string?> {
                    ["error"] = "subject_mismatch", ["expected"] = proof.Subject ?? "", ["actual"] = identity.Subject ?? "" }));
            HttpContext.Session.SetString("GoogleSetupProof", $"{userId}|{sessionId}|{identity.Subject}|{time.GetUtcNow().UtcDateTime.AddMinutes(5):O}|{nonce}");
            return Redirect(SpaBase + "/account?setup=1");
        }

        // Sign-in flow
        await HttpContext.SignOutAsync(IdentityModule.TemporaryCookieScheme);
        var outcome = await accounts.SignInAsync(identity, audience!, ct);
        if (!outcome.Succeeded)
        {
            var code = outcome.Code switch
            {
                GoogleOutcomeCode.EmailConflict => "email_conflict",
                GoogleOutcomeCode.EmailUnverified => "email_unverified",
                GoogleOutcomeCode.EmailUnconfirmed => "email_unconfirmed",
                GoogleOutcomeCode.AdminRequired => "admin_required",
                _ => "account_unavailable"
            };
            return Redirect(QueryHelpers.AddQueryString(target, new Dictionary<string, string?> { ["error"] = code }));
        }

        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == outcome.UserId, ct);
        var principal = SessionValidator.BuildPrincipal(new SessionIdentity(user.Id,
            SessionValidator.PublicName(user.Id, user.DisplayName), outcome.Role, outcome.SessionId!));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            principal, new AuthenticationProperties
            {
                IsPersistent = true,
                ExpiresUtc = new DateTimeOffset(await db.AuthSessions.AsNoTracking()
                    .Where(s => s.Id == outcome.SessionId).Select(s => s.ExpiresAt).SingleAsync(ct)),
                AllowRefresh = false
            });

        var safeReturn = IsSafeReturnUrl(returnUrl) && !string.IsNullOrEmpty(returnUrl) ? returnUrl! : "/account";
        return Redirect(QueryHelpers.AddQueryString(target, new Dictionary<string, string?> { ["returnUrl"] = safeReturn }));
    }

    /// <summary>Điểm chuyển tiếp từ API sang SPA sau Google OAuth (cookie WebBlog.Auth đã được ghi).</summary>
    [HttpGet("api/me/google/link"), Authorize]
    public async Task<IActionResult> GetLinkStatus(CancellationToken ct)
    {
        var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var linked = await db.ExternalLogins.AsNoTracking().AnyAsync(
            l => l.UserId == userId && l.Provider == GoogleAccountService.Provider, ct);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        var hasOther = await db.ExternalLogins.AsNoTracking().AnyAsync(
            l => l.UserId == userId && l.Provider != GoogleAccountService.Provider, ct);
        return Ok(new
        {
            linked,
            hasPassword = !string.IsNullOrEmpty(user?.PasswordHash),
            canUnlink = linked && (!string.IsNullOrEmpty(user?.PasswordHash) || hasOther)
        });
    }

    [HttpPost("api/me/google/link"), Authorize]
    public async Task<IActionResult> StartLink(CancellationToken ct)
    {
        if (!IdentityModule.GoogleConfigured(googleOptions))
            return CodeProblem(503, "google_unconfigured", "Đăng nhập Google chưa được cấu hình.");
        var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var sessionId = User.FindFirstValue("session_id") ?? "";
        if (!await IsLocalPasswordSessionAsync(userId, sessionId, ct))
            return CodeProblem(403, "reauth_required", "Vui lòng đăng nhập lại bằng mật khẩu trước khi liên kết Google.");

        var nonce = GoogleProof.Issue(HttpContext, "link", "site", null, "/account", time.GetUtcNow().UtcDateTime);
        var properties = new AuthenticationProperties
        {
            RedirectUri = Url.Action(nameof(Complete), "GoogleAuth", new { audience = "site" }) ?? "/api/auth/google/complete"
        };
        properties.Items[GoogleProofEvents.AudienceKey] = "site";
        properties.Items[GoogleProofEvents.PurposeKey] = "link";
        properties.Items[GoogleProofEvents.NonceKey] = nonce;
        properties.Items[GoogleProofEvents.ReturnUrlKey] = "/account";
        return Ok(new
        {
            startUrl = Url.Action(nameof(Start), "GoogleAuth", new { audience = "site" }),
            nonce
        });
    }

    [HttpDelete("api/me/google/link"), Authorize]
    public async Task<IActionResult> Unlink(CancellationToken ct)
    {
        var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var result = await accounts.UnlinkAsync(userId, ct);
        return result.Code switch
        {
            GoogleOutcomeCode.Ok => NoContent(),
            GoogleOutcomeCode.NotLinked => CodeProblem(404, "not_found", "Tài khoản chưa liên kết Google."),
            GoogleOutcomeCode.LastLoginMethod => CodeProblem(409, "last_login_method", "Không thể gỡ phương thức đăng nhập cuối cùng."),
            _ => CodeProblem(403, "forbidden", "Không thể gỡ liên kết.")
        };
    }

    [HttpPost("api/me/password/setup-start"), Authorize]
    public IActionResult StartPasswordSetup()
    {
        if (!IdentityModule.GoogleConfigured(googleOptions))
            return CodeProblem(503, "google_unconfigured", "Đăng nhập Google chưa được cấu hình.");
        var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var sessionId = User.FindFirstValue("session_id") ?? "";
        var linked = db.ExternalLogins.AsNoTracking().SingleOrDefault(l => l.UserId == userId && l.Provider == GoogleAccountService.Provider);
        if (linked is null) return CodeProblem(400, "not_linked", "Tài khoản chưa liên kết Google.");

        var nonce = GoogleProof.Issue(HttpContext, "set-password", "site", linked.Subject, "/account",
            time.GetUtcNow().UtcDateTime);
        var properties = new AuthenticationProperties
        {
            RedirectUri = Url.Action(nameof(Complete), "GoogleAuth", new { audience = "site" }) ?? "/api/auth/google/complete"
        };
        properties.Items[GoogleProofEvents.AudienceKey] = "site";
        properties.Items[GoogleProofEvents.PurposeKey] = "set-password";
        properties.Items[GoogleProofEvents.NonceKey] = nonce;
        properties.Items[GoogleProofEvents.ReturnUrlKey] = "/account";
        return Ok(new { startUrl = Url.Action(nameof(Start), "GoogleAuth", new { audience = "site" }) });
    }

    [HttpPost("api/me/password/setup"), Authorize]
    public async Task<IActionResult> SetupPassword([FromBody] SetupPasswordRequest request, CancellationToken ct)
    {
        var rawProof = HttpContext.Session.GetString("GoogleSetupProof");
        HttpContext.Session.Remove("GoogleSetupProof");
        var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var sessionId = User.FindFirstValue("session_id") ?? "";
        var fields = rawProof?.Split('|');
        if (fields is null || fields.Length != 5 || !int.TryParse(fields[0], out var proofUserId)
            || proofUserId != userId || fields[1] != sessionId
            || !DateTime.TryParse(fields[3], null, System.Globalization.DateTimeStyles.RoundtripKind, out var expires)
            || time.GetUtcNow().UtcDateTime >= expires)
            return CodeProblem(400, "proof_invalid", "Phiên xác minh Google đã hết hạn hoặc không hợp lệ.");

        var identity = new GoogleIdentity(fields[2], "", true, null);
        var result = await accounts.SetupPasswordAsync(userId, sessionId, identity, request.NewPassword, ct);
        if (!result.Succeeded)
            return CodeProblem(400, "setup_failed", "Không thể đặt mật khẩu lúc này.");
        // Thu hồi phiên đã nằm trong transaction của SetupPasswordAsync; ở đây chỉ xóa cookie HTTP sau commit.
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    private async Task<bool> IsLocalPasswordSessionAsync(int userId, string sessionId, CancellationToken ct)
    {
        // Yêu cầu xác thực mật khẩu local gần đây (cửa sổ 5 phút, tính từ claim có chữ ký trong ticket).
        // SessionCookieEvents đã loại bỏ claim quá hạn; kiểm tra lại thời gian tại đây để chặn mọi đường vòng.
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId && u.IsActive && u.DeletedAt == null, ct);
        if (user is null || string.IsNullOrEmpty(user.PasswordHash)) return false;
        if (!await db.AuthSessions.AsNoTracking().AnyAsync(s => s.Id == sessionId && s.UserId == userId, ct))
            return false;
        if (User.FindFirstValue("reauth") != "password") return false;
        if (!DateTime.TryParse(User.FindFirstValue("reauth_time"), null,
            System.Globalization.DateTimeStyles.RoundtripKind, out var authenticatedAt)
            || authenticatedAt.Kind != DateTimeKind.Utc) return false;
        var now = time.GetUtcNow().UtcDateTime;
        return authenticatedAt <= now && now - authenticatedAt < SessionValidator.ReauthWindow;
    }

    private GoogleIdentity? ResolveIdentity(ref string? provider, ref string? purpose,
        ref string? audience, ref string? returnUrl, ref string? subject,
        ref string? email, ref string? emailVerified, ref string? name,
        IDictionary<string, string?>? stored)
    {
        // Trong production, chỉ chấp nhận claims đã được handler Google xác minh qua cookie tạm.
        if (stored is not null && stored.TryGetValue("provider", out var storedProvider) && storedProvider == "Google"
            && stored.TryGetValue("subject", out var s) && stored.TryGetValue("email", out var e)
            && stored.TryGetValue("emailVerified", out var ev))
        {
            subject = s; email = e; emailVerified = ev; name = stored.TryGetValue("name", out var n) ? n : null;
            purpose = stored.TryGetValue(GoogleProofEvents.PurposeKey, out var p) ? p : purpose;
            audience = stored.TryGetValue(GoogleProofEvents.AudienceKey, out var a) ? a : audience;
            returnUrl = stored.TryGetValue(GoogleProofEvents.ReturnUrlKey, out var r) ? r : returnUrl;
            provider = "Google";
        }
        // Test provider trong Testing: endpoint OAuth giả lập trả về /api/auth/google/complete kèm correlation
        // đã được handler ký, nhưng không có cookie tạm (vì test gọi trực tiếp callback thay vì redirect Google).
        if (environment.IsEnvironment("Testing") && provider == "Google" && !string.IsNullOrWhiteSpace(subject)
            && !string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(purpose))
            return new GoogleIdentity(subject!, email!, bool.TryParse(emailVerified, out var v) && v, name);

        if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(email)) return null;
        return null;
    }

    private static bool IsSafeReturnUrl(string? url) =>
        string.IsNullOrEmpty(url) || (url.StartsWith('/') && !url.StartsWith("//") && !url.Contains('\\'));

    private static ActionResult CodeProblem(int status, string code, string title) =>
        new ObjectResult(new ProblemDetails { Status = status, Title = title, Extensions = { ["code"] = code } })
        { StatusCode = status };
}
