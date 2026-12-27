using System.Security.Claims;
using VaryoCms.Application.Common;
using VaryoCms.Application.Interfaces;
using VaryoCms.Domain.Enums;
using VaryoCms.Web.Support;
using VaryoCms.Web.ViewModels;
using VaryoCms.Web.ViewModels.System;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using VaryoCms.Application.Localization;
using VaryoCms.Application.DTOs.Auth;

namespace VaryoCms.Web.Controllers.System;

// Cross-tenant platform-owner auth. Separate from AccountController (which is tenant-scoped).
[Authorize(Roles = nameof(UserRole.SystemAdmin))]
[Route("system")]
public class SystemAccountController : Controller
{
    private readonly ISystemAuthService _auth;
    private readonly ILoginCodeService _loginCode;
    private readonly IStringLocalizer<SharedResource> _t;
    private readonly IPendingLoginStore _pending;
    private readonly ISessionStampService _stamps;
    private readonly ILogger<SystemAccountController> _logger;

    public SystemAccountController(ISystemAuthService auth, ILoginCodeService loginCode,
        IStringLocalizer<SharedResource> t, IPendingLoginStore pending, ISessionStampService stamps,
        ILogger<SystemAccountController> logger)
    {
        _pending = pending; _stamps = stamps; _logger = logger;
        _auth = auth; _loginCode = loginCode; _t = t;
    }

    [AllowAnonymous]
    [HttpGet("login")]
    public IActionResult Login(string? returnUrl) => View(new SystemLoginViewModel { ReturnUrl = returnUrl }); // nosemgrep: csharp.dotnet.security.audit.mass-assignment.mass-assignment

    [AllowAnonymous]
    [HttpPost("login")]
    [ValidateAntiForgeryToken]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("login")]
    public async Task<IActionResult> Login(SystemLoginViewModel vm, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(vm);

        var result = await _auth.ValidateCredentialsAsync(vm.Email, vm.Password, ct);
        if (!result.IsSuccess)
        {
            // audit_logs is tenant-scoped, so platform logins are recorded in the application log.
            _logger.LogWarning("System admin login failed from {ClientIp}", HttpContext.Connection.RemoteIpAddress);
            ModelState.AddModelError(string.Empty, result.Error!);
            return View(vm);
        }

        if (_loginCode.IsSystemEnabled)
        {
            try { await _loginCode.SendCodeAsync(result.Value!.Email, "system", null, ct); }
            catch { ModelState.AddModelError(string.Empty, _t["Login.EmailSendError"]); return View(vm); }

            _pending.Save(HttpContext, new PendingLogin(PendingLoginStore.SystemScope, null,
                result.Value!.Email, false, vm.ReturnUrl));
            return RedirectToAction(nameof(VerifyCode));
        }

        await SignInAsync(result.Value!, ct);
        return Url.IsLocalUrl(vm.ReturnUrl) ? LocalRedirect(vm.ReturnUrl!) : Redirect("/system");
    }

    [AllowAnonymous] [HttpGet("verify-code")]
    public async Task<IActionResult> VerifyCode(CancellationToken ct)
    {
        if (_pending.Read(HttpContext, PendingLoginStore.SystemScope, null) is not { } login)
            return RedirectToAction(nameof(Login));
        return View(new VerifyCodeViewModel
        {
            Email = login.Email,
            ExpiryMinutes = await _loginCode.GetExpiryMinutesAsync("system", null, ct)
        });
    }

    [AllowAnonymous]
    [HttpPost("verify-code")]
    [ValidateAntiForgeryToken]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("login-code")]
    public async Task<IActionResult> VerifyCode(VerifyCodeViewModel vm, CancellationToken ct)
    {
        // The account comes from the encrypted cookie set by the password step, never from the form.
        if (_pending.Read(HttpContext, PendingLoginStore.SystemScope, null) is not { } login)
            return RedirectToAction(nameof(Login));
        vm.Email = login.Email;
        if (!ModelState.IsValid) return View(vm);

        var verify = await _loginCode.VerifyAsync(login.Email, "system", null, vm.Code, ct);
        if (!verify.IsSuccess)
        {
            if (verify.Error is "ExpiredCode" or "MaxAttemptsExceeded" or "NotFound")
            {
                string msgKey = verify.Error == "ExpiredCode" ? "Login.ExpiredCode"
                    : verify.Error == "MaxAttemptsExceeded" ? "Login.MaxAttemptsExceeded"
                    : "Login.CodeNotFound";
                _pending.Clear(HttpContext);
                TempData["LoginError"] = _t[msgKey].Value;
                return RedirectToAction(nameof(Login));
            }
            int remaining = int.TryParse(verify.Error?.Split(':').ElementAtOrDefault(1), out int r) ? r : 0;
            ModelState.AddModelError(string.Empty, string.Format(_t["Login.InvalidCode"].Value, remaining));
            return View(vm);
        }

        var admin = await _auth.FindByEmailAsync(login.Email, ct);
        if (admin is null) return RedirectToAction(nameof(Login));

        await SignInAsync(admin, ct);
        _pending.Clear(HttpContext);
        return Url.IsLocalUrl(login.ReturnUrl) ? LocalRedirect(login.ReturnUrl!) : Redirect("/system");
    }

    [HttpPost("logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet("change-password")]
    public IActionResult ChangePassword() => View(new ChangePasswordViewModel());

    [HttpPost("change-password")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel vm, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(vm);
        var result = await _auth.ChangePasswordAsync(vm.CurrentPassword, vm.NewPassword, ct);
        if (!result.IsSuccess) { ModelState.AddModelError(string.Empty, result.Error!); return View(vm); }
        await SessionStampValidator.RenewAsync(HttpContext, _stamps, ct);
        TempData["PasswordChanged"] = true;
        return RedirectToAction(nameof(ChangePassword));
    }

    private async Task SignInAsync(AuthenticatedSystemAdminDto admin, CancellationToken ct)
    {
        _stamps.Invalidate(null, admin.Id);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, admin.Id.ToString()),
            new(ClaimTypes.Name, admin.Email),
            new(ClaimTypes.Email, admin.Email),
            new(ClaimTypes.Role, nameof(UserRole.SystemAdmin)),
            new("FullName", admin.FullName ?? admin.Email),
            new(SessionStampValidator.ClaimType,
                await _stamps.GetSystemAdminStampAsync(admin.Id, ct) ?? string.Empty)
        };
        // Platform owner sessions are never persistent ("remember me" is not offered).
        var props = new AuthenticationProperties { IsPersistent = false };
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)), props);
        _logger.LogWarning("System admin {AdminId} signed in from {ClientIp}", admin.Id, HttpContext.Connection.RemoteIpAddress);
    }
}
