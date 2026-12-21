namespace WebBlog.Api.Modules.Identity.Models;

/// <summary>Liên kết một tài khoản với danh tính nhà cung cấp ngoài (Google ở P5). Không lưu access token.</summary>
public class ExternalLogin
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Provider { get; set; } = "";
    public string Subject { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
