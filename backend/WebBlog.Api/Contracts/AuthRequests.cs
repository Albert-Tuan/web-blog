using System.ComponentModel.DataAnnotations;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Contracts;

public class LoginRequest
{
    private string email = "";

    [Required(ErrorMessage = "Vui lòng nhập email."), EmailAddress(ErrorMessage = "Email không hợp lệ."), StringLength(254)]
    public string Email { get => email; set => email = value?.Trim() ?? ""; }

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu."), StringLength(128)]
    public string Password { get; set; } = "";
}

public class RegisterRequest : IValidatableObject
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
        // Never trim passwords. Spaces are meaningful password characters.
        if (Password is not null && Password.Length < 12)
            yield return new ValidationResult("Mật khẩu phải có ít nhất 12 ký tự.", [nameof(Password)]);
    }
}

public sealed class VerifyEmailRequest
{
    [Required(ErrorMessage = "Mã xác minh là bắt buộc."), StringLength(128)]
    public string Token { get; set; } = "";
}

public sealed class ResendVerificationRequest
{
    [Required(ErrorMessage = "Vui lòng nhập email."), EmailAddress(ErrorMessage = "Email không hợp lệ."), StringLength(254)]
    public string Email { get; set; } = "";
}

public sealed class UpdateProfileRequest : IValidatableObject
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

public sealed class ChangePasswordRequest : IValidatableObject
{
    [Required(ErrorMessage = "Vui lòng nhập mật khẩu hiện tại.")]
    public string CurrentPassword { get; set; } = "";

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu mới."), StringLength(128)]
    public string NewPassword { get; set; } = "";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (NewPassword is not null && NewPassword.Length < 12)
            yield return new ValidationResult("Mật khẩu mới phải có ít nhất 12 ký tự.", [nameof(NewPassword)]);
    }
}

/// <summary>Đặt mật khẩu lần đầu cho tài khoản Google-only sau proof xác minh Google (Spec I4.5).</summary>
public sealed class SetupPasswordRequest : IValidatableObject
{
    [Required(ErrorMessage = "Mã xác minh Google là bắt buộc."), StringLength(128)]
    public string Proof { get; set; } = "";

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu mới."), StringLength(128)]
    public string NewPassword { get; set; } = "";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (NewPassword is not null && NewPassword.Length < 12)
            yield return new ValidationResult("Mật khẩu mới phải có ít nhất 12 ký tự.", [nameof(NewPassword)]);
    }
}
