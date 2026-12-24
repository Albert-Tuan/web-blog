using WebBlog.Api.Models;

namespace WebBlog.Api.Contracts;

/// <summary>
/// CurrentUser/UserResponse mở rộng theo Spec I3 mục 5 (P2/P3).
/// Không gồm Premium hay bất kỳ thông tin nhạy cảm nào (hash/token).
/// </summary>
public record UserResponse(
    int Id,
    string Email,
    string DisplayName,
    string? Role,
    DateTime CreatedAt,
    bool EmailConfirmed,
    bool HasPassword)
{
    public static UserResponse From(AppUser user, string? role) => new(
        user.Id, user.Email, user.DisplayName, role, user.CreatedAt,
        user.EmailConfirmed, !string.IsNullOrEmpty(user.PasswordHash));
}
