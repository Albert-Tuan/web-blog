using WebBlog.Api.Models;

namespace WebBlog.Api.Contracts;

/// <summary>Hồ sơ cá nhân trả về cho /api/me/profile (P3).</summary>
public record ProfileResponse(
    int Id,
    string Email,
    string DisplayName,
    int? BirthYear,
    string? Address,
    string? PhoneNumber,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int Version,
    bool EmailConfirmed,
    bool HasPassword,
    string? Role)
{
    public static ProfileResponse From(AppUser user, string? role) => new(
        user.Id, user.Email, user.DisplayName, user.BirthYear, user.Address, user.PhoneNumber,
        user.CreatedAt, user.UpdatedAt, user.Version, user.EmailConfirmed,
        !string.IsNullOrEmpty(user.PasswordHash), role);
}
