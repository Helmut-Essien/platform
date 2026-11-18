using System.ComponentModel.DataAnnotations;

namespace Platform.Shared.Dtos.Auth;

public class ResetPasswordRequest
{
    [Required(ErrorMessage = "Email is required")]
    [EmailAddress(ErrorMessage = "Invalid email address")]
    [MaxLength(AuthLimits.EmailMaxLength, ErrorMessage = "Email is too long")]
    public required string Email { get; set; }

    [Required(ErrorMessage = "Reset token is required")]
    [MaxLength(AuthLimits.ResetTokenMaxLength, ErrorMessage = "Reset token is too long")]
    public required string Token { get; set; }

    [Required(ErrorMessage = "New password is required")]
    [MinLength(AuthLimits.PasswordMinLength, ErrorMessage = "Password must be at least 8 characters")]
    [MaxLength(AuthLimits.PasswordMaxLength, ErrorMessage = "Password must be at most 128 characters")]
    public required string NewPassword { get; set; }
}
