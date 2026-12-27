using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace VaryoCms.Web.ViewModels;

public class VerifyCodeViewModel
{
    // Display only: comes from the pending-login cookie (see PendingLoginStore), never from the form.
    [BindNever]
    [ValidateNever]
    public string Email { get; set; } = "";
    [BindNever]
    public int ExpiryMinutes { get; set; }

    [Required]
    [StringLength(6, MinimumLength = 6)]
    [RegularExpression(@"^\d{6}$", ErrorMessage = "6 haneli bir sayı girin.")]
    public string Code { get; set; } = "";
}
