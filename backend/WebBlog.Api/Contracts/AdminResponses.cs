using WebBlog.Api.Models;

namespace WebBlog.Api.Contracts;

/// <summary>
/// Hồ sơ đầy đủ của một tài khoản trong màn quản trị (GET /api/admin/users/{id}, PUT /api/admin/users/{id}).
/// Không bao giờ chứa PasswordHash, TokenHash hay SessionId nội bộ.
/// </summary>
public sealed record AdminUserDetail(
    int Id,
    string Email,
    string DisplayName,
    int? BirthYear,
    string? Address,
    string? PhoneNumber,
    string? Role,
    bool IsActive,
    bool EmailConfirmed,
    bool HasPassword,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? DeletedAt,
    int Version)
{
    public static AdminUserDetail From(AppUser user, string? role) => new(
        user.Id, user.Email, user.DisplayName, user.BirthYear, user.Address, user.PhoneNumber,
        role, user.IsActive, user.EmailConfirmed, !string.IsNullOrEmpty(user.PasswordHash),
        user.CreatedAt, user.UpdatedAt, user.DeletedAt, user.Version);
}

/// <summary>
/// Dòng danh sách quản trị (D22): chỉ thông tin cần thiết cho bảng users/admins.
/// </summary>
public sealed record AdminUserListItem(
    int Id,
    string DisplayName,
    string Email,
    string? Role,
    bool IsActive,
    bool EmailConfirmed,
    bool HasPassword,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int Version);

/// <summary>
/// Kết quả các thao tác đổi trạng thái/quyền (D22): không kèm birthYear/address/phoneNumber.
/// </summary>
public sealed record AdminUserSummary(
    int Id,
    string DisplayName,
    string Email,
    string? Role,
    bool IsActive,
    bool EmailConfirmed,
    int Version,
    DateTime UpdatedAt);

/// <summary>
/// Tóm tắt vai trò hệ thống (D23): memberCount đếm mọi tài khoản chưa xóa mềm,
/// kể cả bị khóa và chưa xác nhận email. Không lồng danh sách thành viên.
/// </summary>
public sealed record RoleSummary(
    int Id,
    string Code,
    string Description,
    bool IsSystem,
    int MemberCount);
