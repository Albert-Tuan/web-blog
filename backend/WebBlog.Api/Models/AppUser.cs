using WebBlog.Api.Modules.Identity.Models;

namespace WebBlog.Api.Models;

public class AppUser
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";

    // Tài khoản Google-only chưa có mật khẩu. Null/rỗng luôn bị từ chối đăng nhập bằng mật khẩu.
    public string? PasswordHash { get; set; }

    public string DisplayName { get; set; } = "";
    public int? BirthYear { get; set; }
    public string? Address { get; set; }
    public string? PhoneNumber { get; set; }
    public int RoleId { get; set; } = Role.UserId;
    public bool IsActive { get; set; } = true;
    public bool EmailConfirmed { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    // Concurrency token do ứng dụng tăng, không phải rowversion tự sinh.
    public int Version { get; set; } = 1;
    public string SearchText { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
