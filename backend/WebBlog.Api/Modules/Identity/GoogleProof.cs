using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Bằng chứng một lần do server cấp cho luồng liên kết và đặt mật khẩu lần đầu (Spec I4.4–I4.5).
/// Lưu dạng băm trong phiên đăng nhập; gắn chặt với session_id, user, mục đích, provider/subject
/// và hết hạn 5 phút. Không chấp nhận chỉ email, không dùng lại và không lưu token phiên ở URL.
/// </summary>
public sealed record GoogleProof(
    string Purpose,
    string Audience,
    string? Subject,
    string? ReturnUrl,
    DateTime ExpiresAt,
    string Nonce,
    string SessionId,
    int UserId)
{
    public const string SessionKey = "GoogleProof";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    public static string Issue(HttpContext context, string purpose, string audience,
        string? subject, string? returnUrl, DateTime now)
    {
        var nonce = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(24));
        var userId = int.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var sessionId = context.User.FindFirstValue("session_id") ?? "";
        var record = new GoogleProof(purpose, audience, subject, returnUrl,
            now.Add(Lifetime), nonce, sessionId, userId);
        context.Session.SetString(SessionKey, record.Serialize());
        // Đánh dấuproof đang chờ OAuth challenge; GoogleProofEvents đọc để giữ đúng purpose/nonce.
        context.Session.SetString(GoogleProofEvents.PendingProofKey, record.Serialize());
        // Bảo đảm cookie phiên tạm được ghi ngay trong response của StartLink/StartPasswordSetup,
        // trước khi browser chuyển tới /api/auth/google/start.
        context.Response.Cookies.Append(GoogleProofEvents.PendingProofKey, record.Serialize(), new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", MaxAge = Lifetime
        });
        return nonce;
    }

    internal static GoogleProof? Deserialize(string stored) => DeserializeRecord(stored);

    public static GoogleProof? ReadPending(HttpContext context)
    {
        var stored = context.Session.GetString(GoogleProofEvents.PendingProofKey);
        return string.IsNullOrEmpty(stored) ? null : DeserializeRecord(stored);
    }

    public static GoogleProof? FromPendingCookie(HttpContext context)
    {
        var raw = context.Request.Cookies[GoogleProofEvents.PendingProofKey];
        return string.IsNullOrEmpty(raw) ? null : DeserializeRecord(raw);
    }

    public static void ClearPendingCookie(HttpContext context) =>
        context.Response.Cookies.Delete(GoogleProofEvents.PendingProofKey,
            new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/" });

    /// <summary>Tiêu thụ proof đúng một lần; trả null nếu sai nonce, sai phiên, sai mục đích hoặc hết hạn.</summary>
    public static GoogleProof? Consume(HttpContext context, string? nonce, string purpose, string sessionId, int userId, DateTime now)
    {
        if (string.IsNullOrEmpty(nonce)) return null;
        var stored = context.Session.GetString(SessionKey);
        context.Session.Remove(SessionKey); // Một lần dùng: luôn xóa dù sai nonce.
        if (string.IsNullOrEmpty(stored)) return null;

        var record = Deserialize(stored);
        if (record is null) return null;
        if (record.Purpose != purpose || record.Nonce != nonce || record.SessionId != sessionId
            || record.UserId != userId || now >= record.ExpiresAt) return null;
        return record;
    }

    private string Serialize()
    {
        var payload = string.Join('\n', Purpose, Audience, Subject ?? "", ReturnUrl ?? "",
            ExpiresAt.ToString("O"), Nonce, SessionId, UserId);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
        return hash + "." + Convert.ToBase64String(Encoding.UTF8.GetBytes(payload));
    }

    private static GoogleProof? DeserializeRecord(string stored)
    {
        try
        {
            var parts = stored.Split('.', 2);
            if (parts.Length != 2 || parts[0].Length != 64) return null;
            var payload = Encoding.UTF8.GetString(Convert.FromBase64String(parts[1]));
            if (!string.Equals(parts[0],
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant(),
                StringComparison.OrdinalIgnoreCase)) return null;
            var fields = payload.Split('\n');
            if (fields.Length != 8 || !int.TryParse(fields[7], out var userId)) return null;
            return new GoogleProof(fields[0], fields[1], fields[2] == "" ? null : fields[2],
                fields[3] == "" ? null : fields[3], DateTime.Parse(fields[4], null,
                    System.Globalization.DateTimeStyles.RoundtripKind), fields[5], fields[6], userId);
        }
        catch (FormatException) { return null; }
    }
}
