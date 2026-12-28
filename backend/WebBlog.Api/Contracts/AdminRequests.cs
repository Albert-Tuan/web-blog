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

/// <summary>Cập nhật hồ sơ trong quản trị (I3/I4): không chứa role, email hay trạng thái.</summary>
public sealed class AdminUpdateUserRequest : IValidatableObject
{
    [Required(ErrorMessage = "Vui lòng nhập tên hiển thị."), StringLength(80, MinimumLength = 2,
        ErrorMessage = "Tên hiển thị phải có 2–80 ký tự.")]
    public string DisplayName { get; set; } = "";

    public int? BirthYear { get; set; }
    public string? Address { get; set; }
    public string? PhoneNumber { get; set; }

    [Range(1, int.MaxValue)]
    public int Version { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var currentYear = TimeProvider.System.GetUtcNow().UtcDateTime.Year;
        if (BirthYear < 1900 || BirthYear > currentYear)
            yield return new ValidationResult($"Năm sinh phải từ 1900 đến {currentYear}.", [nameof(BirthYear)]);
        if (Address is { Length: > 255 })
            yield return new ValidationResult("Địa chỉ tối đa 255 ký tự.", [nameof(Address)]);
        var phone = PhoneNumber?.Trim();
        if (!string.IsNullOrEmpty(phone))
        {
            var digits = phone.StartsWith('+') ? phone[1..] : phone;
            if (digits.Length is < 8 or > 15 || !digits.All(char.IsAsciiDigit))
                yield return new ValidationResult("Số điện thoại phải có 8–15 chữ số (có thể bắt đầu bằng +).", [nameof(PhoneNumber)]);
        }
    }
}
