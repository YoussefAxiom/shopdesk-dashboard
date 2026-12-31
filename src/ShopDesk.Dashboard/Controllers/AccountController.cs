using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShopDesk.Dashboard.Data;
using ShopDesk.Dashboard.Domain;
using ShopDesk.Dashboard.Models;
using ShopDesk.Dashboard.Services;

namespace ShopDesk.Dashboard.Controllers;

public class AccountController : Controller
{
    private readonly DashboardDbContext _db;
    private readonly IPasswordHasher<AppUser> _hasher;
    private readonly ILoginThrottle _throttle;

    public AccountController(DashboardDbContext db, IPasswordHasher<AppUser> hasher, ILoginThrottle throttle)
    {
        _db = db;
        _hasher = hasher;
        _throttle = throttle;
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Home");
        }

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var email = model.Email.Trim().ToLowerInvariant();

        if (_throttle.IsLocked(email, out var remaining))
        {
            model.Error = $"Too many failed attempts. Try again in {Math.Ceiling(remaining.TotalMinutes)} minutes.";
            Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return View(model);
        }

        var user = await _db.Users.SingleOrDefaultAsync(u => u.Email == email, ct);

        if (user is null ||
            _hasher.VerifyHashedPassword(user, user.PasswordHash, model.Password) == PasswordVerificationResult.Failed)
        {
            // Count the failure before answering: the lockout is per email, so it also
            // covers an attacker guessing at an address that does not exist.
            _throttle.RecordFailure(email);

            // One message for both cases: never reveal whether an email exists.
            model.Error = "Email or password is incorrect.";
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return View(model);
        }

        _throttle.Reset(email);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role)
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = false });

        if (!string.IsNullOrWhiteSpace(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl))
        {
            return Redirect(model.ReturnUrl);
        }

        return RedirectToAction("Index", "Home");
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Denied() => View();
}
