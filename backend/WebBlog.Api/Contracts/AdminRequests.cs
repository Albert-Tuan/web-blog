using System.ComponentModel.DataAnnotations;

namespace WebBlog.Api.Contracts;

/// <summary>Đổi trạng thái khóa/mở khóa (I3). Không thay thế EmailConfirmed.</summary>
public sealed class SetActiveRequest
{
    public bool IsActive { get; set; }

    [Range(1, int.MaxValue)]
    public int Version { get; set; }
}

/// <summary>Đổi vai trò giữa hai role hệ thống (I3). Không nhận role tùy ý.</summary>
public sealed class SetRoleRequest
{
    [Required(ErrorMessage = "Vui lòng chọn vai trò."), StringLength(20)]
    public string Role { get; set; } = "";

    [Range(1, int.MaxValue)]
    public int Version { get; set; }
}

/// <summary>Tạo Admin mới (I3): trạng thái chờ xác minh email, không tự nâng quyền tài khoản trùng.</summary>
public sealed class CreateAdminRequest : IValidatableObject
{
    private string email = "";
    private string displayName = "";

    [Required(ErrorMessage = "Vui lòng nhập email."), EmailAddress(ErrorMessage = "Email không hợp lệ."), StringLength(254)]
    public string Email { get => email; set => email = value?.Trim() ?? ""; }

    [Required(ErrorMessage = "Vui lòng nhập tên hiển thị."), StringLength(80, MinimumLength = 2,
        ErrorMessage = "Tên hiển thị phải có 2–80 ký tự.")]
    public string DisplayName { get => displayName; set => displayName = value?.Trim() ?? ""; }

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu."), StringLength(128)]
    public string Password { get; set; } = "";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Password is not null && Password.Length < 12)
            yield return new ValidationResult("Mật khẩu phải có ít nhất 12 ký tự.", [nameof(Password)]);
    }
}

/// <summary>Đặt lại mật khẩu cho Admin khác (I3): chỉ gửi thông báo, không gửi mật khẩu.</summary>
public sealed class ResetAdminPasswordRequest : IValidatableObject
{
    [Required(ErrorMessage = "Vui lòng nhập mật khẩu mới."), StringLength(128)]
    public string NewPassword { get; set; } = "";

    [Range(1, int.MaxValue)]
    public int Version { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (NewPassword is not null && NewPassword.Length < 12)
            yield return new ValidationResult("Mật khẩu mới phải có ít nhất 12 ký tự.", [nameof(NewPassword)]);
    }
}
