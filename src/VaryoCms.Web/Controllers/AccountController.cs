using System.Security.Claims;
using VaryoCms.Application.Common;
using VaryoCms.Application.DTOs.Auth;
using VaryoCms.Application.Interfaces;
using VaryoCms.Application.Localization;
using VaryoCms.Web.Support;
using VaryoCms.Web.ViewModels;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace VaryoCms.Web.Controllers;

[Authorize]
[Route("account")]
public class AccountController : Controller
{
    private readonly IAuthService _auth;
    private readonly ILoginCodeService _loginCode;
    private readonly ITenantContext _tenant;
    private readonly IAuditLogger _audit;
    private readonly IStringLocalizer<SharedResource> _t;
    private readonly IPendingLoginStore _pending;
    private readonly ISessionStampService _stamps;

    public AccountController(IAuthService auth, ILoginCodeService loginCode,
        ITenantContext tenant, IAuditLogger audit, IStringLocalizer<SharedResource> t,
        IPendingLoginStore pending, ISessionStampService stamps)
    {
        _pending = pending; _stamps = stamps;
        _auth = auth; _loginCode = loginCode;
        _tenant = tenant; _audit = audit; _t = t;
    }

    [AllowAnonymous]
    [HttpGet("login")]
    public IActionResult Login(string? returnUrl)
        => View(new LoginViewModel { ReturnUrl = returnUrl, TenantSlug = _tenant.TenantSlug }); // nosemgrep

    [AllowAnonymous]
    [HttpPost("login")]
    [ValidateAntiForgeryToken]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("login")]
    public async Task<IActionResult> Login(LoginViewModel vm, CancellationToken ct)
    {
        vm.TenantSlug = _tenant.TenantSlug;
        if (!ModelState.IsValid) return View(vm);

        var result = await _auth.ValidateCredentialsAsync(vm.Email, vm.Password, ct);
        if (!result.IsSuccess) { ModelState.AddModelError(string.Empty, result.Error!); return View(vm); }

        if (await _loginCode.IsTenantEnabledAsync(_tenant.TenantId, ct))
        {
            try { await _loginCode.SendCodeAsync(result.Value!.Email, "tenant", _tenant.TenantId, ct); }
            catch { ModelState.AddModelError(string.Empty, _t["Login.EmailSendError"]); return View(vm); }

            await _audit.LogAsync(AuditActions.LoginCodeSent, "User", result.Value!.Id,
                entityName: vm.Email, userEmailOverride: vm.Email, userIdOverride: result.Value.Id, ct: ct);

            _pending.Save(HttpContext, new PendingLogin(PendingLoginStore.TenantScope, _tenant.TenantId,
                result.Value!.Email, vm.RememberMe, vm.ReturnUrl));
            return RedirectToAction(nameof(VerifyCode));
        }

        await SignInAsync(result.Value!, vm.RememberMe, ct);
        return Url.IsLocalUrl(vm.ReturnUrl) ? LocalRedirect(vm.ReturnUrl!) : RedirectToAction("Index", "Home");
    }

    [AllowAnonymous] [HttpGet("verify-code")]
    public async Task<IActionResult> VerifyCode(CancellationToken ct)
    {
        if (_pending.Read(HttpContext, PendingLoginStore.TenantScope, _tenant.TenantId) is not { } login)
            return RedirectToAction(nameof(Login));
        return View(new VerifyCodeViewModel
        {
            Email = login.Email,
            ExpiryMinutes = await _loginCode.GetExpiryMinutesAsync("tenant", _tenant.TenantId, ct)
        });
    }

    [AllowAnonymous]
    [HttpPost("verify-code")]
    [ValidateAntiForgeryToken]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("login-code")]
    public async Task<IActionResult> VerifyCode(VerifyCodeViewModel vm, CancellationToken ct)
    {
        // The account comes from the encrypted cookie set by the password step, never from the form.
        if (_pending.Read(HttpContext, PendingLoginStore.TenantScope, _tenant.TenantId) is not { } login)
            return RedirectToAction(nameof(Login));
        vm.Email = login.Email;
        if (!ModelState.IsValid) return View(vm);

        var verify = await _loginCode.VerifyAsync(login.Email, "tenant", _tenant.TenantId, vm.Code, ct);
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
            // "InvalidCode:{remaining}"
            int remaining = int.TryParse(verify.Error?.Split(':').ElementAtOrDefault(1), out int r) ? r : 0;
            ModelState.AddModelError(string.Empty, string.Format(_t["Login.InvalidCode"].Value, remaining));
            await _audit.LogAsync(AuditActions.LoginCodeFailed, entityName: vm.Email,
                userEmailOverride: vm.Email, ct: ct);
            return View(vm);
        }

        var user = await _auth.FindByEmailAsync(login.Email, ct);
        if (user is null) return RedirectToAction(nameof(Login));

        await _audit.LogAsync(AuditActions.LoginCodeVerified, "User", user.Id,
            entityName: login.Email, userEmailOverride: login.Email, userIdOverride: user.Id, ct: ct);
        await SignInAsync(user, login.RememberMe, ct);
        _pending.Clear(HttpContext);
        return Url.IsLocalUrl(login.ReturnUrl) ? LocalRedirect(login.ReturnUrl!) : RedirectToAction("Index", "Home");
    }

    [HttpPost("logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await _audit.LogAsync(AuditActions.Logout, ct: ct);
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    [AllowAnonymous] [HttpGet("access-denied")]
    public IActionResult AccessDenied() => View();

    [HttpGet("change-password")]
    public IActionResult ChangePassword() => View(new ChangePasswordViewModel());

    [HttpPost("change-password")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel vm, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(vm);
        var result = await _auth.ChangePasswordAsync(vm.CurrentPassword, vm.NewPassword, ct);
        if (!result.IsSuccess) { ModelState.AddModelError(string.Empty, result.Error!); return View(vm); }
        // Ends every other session of this account; this one is re-issued with the new stamp.
        await SessionStampValidator.RenewAsync(HttpContext, _stamps, ct);
        TempData["PasswordChanged"] = true;
        return RedirectToAction(nameof(ChangePassword));
    }

    // Reads the stamp fresh: a cached one from before a password change would end the new session at once.
    private async Task SignInAsync(AuthenticatedUserDto user, bool rememberMe, CancellationToken ct)
    {
        _stamps.Invalidate(user.TenantId, user.Id);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.Email),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role.ToString()),
            new("TenantId", user.TenantId.ToString()),
            new("FullName", user.FullName ?? user.Email),
            new(SessionStampValidator.ClaimType,
                await _stamps.GetUserStampAsync(user.TenantId, user.Id, ct) ?? string.Empty)
        };
        var props = new AuthenticationProperties
        {
            IsPersistent = rememberMe,
            ExpiresUtc = rememberMe ? DateTimeOffset.UtcNow.AddDays(30) : null
        };
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)), props);
        await _audit.LogAsync(AuditActions.LoginSuccess, "User", user.Id,
            entityName: user.Email, userEmailOverride: user.Email, userIdOverride: user.Id, ct: ct);
    }
}
