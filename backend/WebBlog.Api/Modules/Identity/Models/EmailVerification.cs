namespace WebBlog.Api.Modules.Identity.Models;

/// <summary>Token xác minh email đã băm. Không bao giờ lưu token thô; việc gửi thư thuộc P2.</summary>
public class EmailVerification
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
