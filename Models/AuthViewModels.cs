using System.ComponentModel.DataAnnotations;

namespace AeroFlow.Models
{
    /// <summary>6-digit one-time code sent by email after registration (or when an unverified user signs in).</summary>
    public class VerifyEmailViewModel
    {
        [Required, EmailAddress] public string Email { get; set; } = "";
        [Required(ErrorMessage = "Enter the 6-digit code from your email")]
        [RegularExpression(@"^\d{6}$", ErrorMessage = "The code is 6 digits")]
        public string? Code { get; set; }
    }

    public class ForgotPasswordViewModel
    {
        [Required(ErrorMessage = "Email is required"), EmailAddress] public string? Email { get; set; }
    }

    public class ResetPasswordViewModel
    {
        [Required, EmailAddress] public string Email { get; set; } = "";
        [Required(ErrorMessage = "Enter the 6-digit code from your email")]
        [RegularExpression(@"^\d{6}$", ErrorMessage = "The code is 6 digits")]
        public string? Code { get; set; }
        [Required(ErrorMessage = "New password is required"), MinLength(8, ErrorMessage = "At least 8 characters"), DataType(DataType.Password)]
        public string? Password { get; set; }
        [Required, DataType(DataType.Password), Compare("Password", ErrorMessage = "Passwords do not match")]
        public string? ConfirmPassword { get; set; }
    }
}
