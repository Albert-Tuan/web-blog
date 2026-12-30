using System.Security.Cryptography;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.WebUtilities;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Mở rộng handler Google ASP.NET Core cho luồng P5: đính kèm state/correlation do thư viện quản lý
/// với mục đích và audience, rồi ủy quyền callback cho controller Identity xử lý nghiệp vụ.
/// Không tự cài đặt OAuth; correlation/state, token exchange và lấy userinfo vẫn do handler nhà cung cấp thực hiện.
/// </summary>
public sealed class GoogleProofEvents : OAuthEvents
{
    private const string CompletePath = "/api/auth/google/complete";

    /// <summary>
    /// Provider từ chối hoặc lỗi (access_denied, invalid_grant, ...): chuyển về Complete của controller
    /// để hiển thị thông báo an toàn thay vì để AuthenticationMiddleware ném 500.
    /// </summary>
    public override Task RemoteFailure(RemoteFailureContext context)
    {
        // Không log chi tiết lỗi provider (có thể chứa thông tin nhạy cảm); luôn trả mã chung an toàn.
        var failureText = context.Failure?.ToString() ?? "";
        var error = failureText.Contains("Access was denied", StringComparison.OrdinalIgnoreCase)
            ? "cancelled" : "provider_error";
        context.HandleResponse();
        context.Response.Redirect(QueryHelpers.AddQueryString(CompletePath,
            new Dictionary<string, string?> { ["error"] = error }));
        return Task.CompletedTask;
    }

    public const string PurposeKey = "purpose";
    public const string AudienceKey = "audience";
    public const string ReturnUrlKey = "returnUrl";
    public const string NonceKey = "nonce";
    public const string PendingProofKey = "GooglePendingProof";

    private static GoogleProof? ReadPendingProof(HttpContext context)
    {
        var stored = context.Session.GetString(PendingProofKey);
        if (string.IsNullOrEmpty(stored)) return null;
        return GoogleProof.Deserialize(stored);
    }

    /// <summary>
    /// Đảm bảo state luôn có nonce một lần do handler/controller chuẩn bị trước khi ký state.
    /// </summary>
    public override Task RedirectToAuthorizationEndpoint(RedirectContext<OAuthOptions> context)
    {
        var items = context.Properties.Items;
        if (!items.ContainsKey(NonceKey))
            items[NonceKey] = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(24));
        return base.RedirectToAuthorizationEndpoint(context);
    }

    /// <summary>
    /// Lưu correlation + mục đích do state mang về và trả ticket cho controller xử lý,
    /// không để CookieAuthentication tự sign-in. Không log token hay claims của provider.
    /// </summary>
    public override Task TicketReceived(TicketReceivedContext context)
    {
        var state = context.Properties?.Items ?? new Dictionary<string, string?>();
        var principal = context.Principal;
        if (principal is null || !state.TryGetValue(NonceKey, out var nonce))
        {
            context.HandleResponse();
            context.Response.Redirect("/auth/complete?error=provider_state");
            return Task.CompletedTask;
        }

        var email = principal.FindFirstValue(ClaimTypes.Email)
            ?? principal.FindFirst("email")?.Value;
        var emailVerifiedRaw = principal.FindFirst("email_verified")?.Value ?? "";
        var name = principal.FindFirstValue(ClaimTypes.Name) ?? principal.FindFirst("name")?.Value;
        var subject = principal.FindFirstValue(ClaimTypes.NameIdentifier);

        var items = context.Properties?.Items ?? new Dictionary<string, string?>();
        items["provider"] = "Google";
        items["subject"] = subject ?? "";
        items["email"] = email ?? "";
        items["emailVerified"] = emailVerifiedRaw;
        items["name"] = name ?? "";

        // Handler OAuth chuẩn sẽ không gọi SignInScheme nếu TicketReceived đã HandleResponse.
        // Vì vậy ta tự ghi ticket đã xác minh vào cookie tạm correlation để Complete đọc lại một lần.
        if (!string.IsNullOrEmpty(context.Options.SignInScheme))
            context.HttpContext.SignInAsync(context.Options.SignInScheme, principal, context.Properties!)
                .GetAwaiter().GetResult();

        context.HttpContext.Session.Remove(PendingProofKey);
        GoogleProof.ClearPendingCookie(context.HttpContext);
        context.HandleResponse();
        state.TryGetValue(PurposeKey, out var emitPurpose);
        state.TryGetValue(NonceKey, out var emitNonce);

        var query = new Dictionary<string, string?>
        {
            ["provider"] = "Google",
            ["nonce"] = nonce,
            ["purpose"] = state.TryGetValue(PurposeKey, out var purpose) ? purpose : "",
            ["audience"] = state.TryGetValue(AudienceKey, out var audience) ? audience : "",
            ["returnUrl"] = state.TryGetValue(ReturnUrlKey, out var returnUrl) ? returnUrl : "",
            ["subject"] = subject ?? "",
            ["email"] = email ?? "",
            ["emailVerified"] = emailVerifiedRaw,
            ["name"] = name ?? "",
        };
        context.Response.Redirect(QueryHelpers.AddQueryString("/api/auth/google/complete", query));
        return Task.CompletedTask;
    }
}

/// <summary>Tùy chọn cấu hình Google do TV3 cung cấp qua Authentication__Google__*.</summary>
public sealed class GoogleAuthOptions
{
    public const string SectionName = "Authentication:Google";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
}

/// <summary>Kiểm tra cấu hình Google có đủ để bật handler hay không (không đọc secret vào log).</summary>
public static class GoogleAuthConfiguration
{
    public static bool IsConfigured(GoogleAuthOptions options) =>
        !string.IsNullOrWhiteSpace(options.ClientId) && !string.IsNullOrWhiteSpace(options.ClientSecret);
}
