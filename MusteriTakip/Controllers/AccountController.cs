using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Models.ViewModels;

namespace MusteriTakip.Controllers;

[AllowAnonymous]
public class AccountController : Controller
{
    private readonly AppDbContext _db;
    private readonly IPasswordHasher<AppUser> _hasher = new PasswordHasher<AppUser>();
    private readonly IPasswordHasher<Customer> _custHasher = new PasswordHasher<Customer>();

    public AccountController(AppDbContext db) { _db = db; }

    private bool IsCustomer => User.IsInRole(AuthPolicies.CustomerRole);
    private bool IsStaff => User.Identity?.IsAuthenticated == true && !IsCustomer;

    [HttpGet]
    public IActionResult Login(string? returnUrl = null, string? mode = null)
    {
        if (User.Identity?.IsAuthenticated == true) return IsCustomer ? RedirectToAction("Index", "Portal") : RedirectToAction("Index", "Home");
        var m = mode == "customer" || (returnUrl?.StartsWith("/Portal", StringComparison.OrdinalIgnoreCase) ?? false) ? "customer" : "admin";
        return View(new LoginVm { ReturnUrl = returnUrl, Mode = m });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginVm vm)
    {
        if (!ModelState.IsValid) return View(vm);
        if (vm.Mode == "customer") return await CustomerLogin(vm);

        var name = vm.UserName.Trim();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.UserName == name);
        if (user == null || _hasher.VerifyHashedPassword(user, user.PasswordHash, vm.Password) == PasswordVerificationResult.Failed)
        {
            ModelState.AddModelError("", "Kullanıcı adı veya şifre yanlış. Tekrar deneyin.");
            return View(vm);
        }
        await SignInAsync(user);
        if (!string.IsNullOrEmpty(vm.ReturnUrl) && Url.IsLocalUrl(vm.ReturnUrl) && !vm.ReturnUrl.StartsWith("/Portal", StringComparison.OrdinalIgnoreCase))
            return Redirect(vm.ReturnUrl);
        return RedirectToAction("Index", "Home");
    }

    /// <summary>Müşteri girişi: müşteri adı + şifre.</summary>
    private async Task<IActionResult> CustomerLogin(LoginVm vm)
    {
        var name = Fmt.Upper(vm.UserName);
        var c = await _db.Customers.FirstOrDefaultAsync(x => x.Name == name);
        if (c == null || !c.PortalEnabled)
        {
            ModelState.AddModelError("", "Müşteri adı veya şifre yanlış ya da bu müşteri için giriş açılmamış.");
            return View(vm);
        }
        if (string.IsNullOrEmpty(c.PasswordHash))
        {
            // Henüz şifre yok: şifre oluşturma sayfasına yönlendir
            TempData["SetupName"] = c.Name;
            return RedirectToAction(nameof(CustomerSetup));
        }
        if (_custHasher.VerifyHashedPassword(c, c.PasswordHash, vm.Password) == PasswordVerificationResult.Failed)
        {
            ModelState.AddModelError("", "Müşteri adı veya şifre yanlış ya da bu müşteri için giriş açılmamış.");
            return View(vm);
        }
        c.PortalLastLogin = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await SignInCustomerAsync(c);
        return RedirectToAction("Index", "Portal");
    }

    // ---- Müşteri: ilk girişte şifre oluşturma ----
    [HttpGet]
    public IActionResult CustomerSetup() => View(new CustomerSetupVm { Name = TempData["SetupName"] as string ?? "" });

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CustomerSetup(CustomerSetupVm vm)
    {
        if (!ModelState.IsValid) return View(vm);
        var name = Fmt.Upper(vm.Name);
        var c = await _db.Customers.FirstOrDefaultAsync(x => x.Name == name);
        const string generic = "Bilgiler doğrulanamadı. Müşteri adınızı ve kayıtlı telefonunuzun son 4 hanesini kontrol edin.";
        if (c == null || !c.PortalEnabled)
        {
            ModelState.AddModelError("", generic);
            return View(vm);
        }
        if (!string.IsNullOrEmpty(c.PasswordHash))
        {
            ModelState.AddModelError("", "Bu müşteri için şifre zaten oluşturulmuş. Giriş yapın ya da şifrenizi sıfırlaması için yöneticiye başvurun.");
            return View(vm);
        }
        var digits = new string((c.Phone ?? "").Where(char.IsDigit).ToArray());
        if (digits.Length < 4)
        {
            ModelState.AddModelError("", "Kayıtlı telefon numaranız olmadığı için şifreyi kendiniz oluşturamazsınız. Şifre için yöneticiye başvurun.");
            return View(vm);
        }
        if (digits[^4..] != vm.PhoneLast4)
        {
            ModelState.AddModelError("", generic);
            return View(vm);
        }
        c.PasswordHash = _custHasher.HashPassword(c, vm.Password);
        c.PortalLastLogin = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await SignInCustomerAsync(c);
        return RedirectToAction("Index", "Portal");
    }

    // ---- Yönetici hesabı oluşturma: yalnız ilk kurulumda ya da yönetici girişliyken ----
    private async Task<bool> CanRegisterAsync() => IsStaff || !await _db.Users.AnyAsync();

    [HttpGet]
    public async Task<IActionResult> Register()
    {
        if (!await CanRegisterAsync()) return RedirectToAction(nameof(Login));
        return View(new RegisterVm());
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterVm vm)
    {
        if (!await CanRegisterAsync()) return RedirectToAction(nameof(Login));
        if (!ModelState.IsValid) return View(vm);
        var name = vm.UserName.Trim();
        if (await _db.Users.AnyAsync(u => u.UserName == name))
        {
            ModelState.AddModelError(nameof(vm.UserName), "Bu kullanıcı adı kullanılıyor. Başka bir ad deneyin.");
            return View(vm);
        }
        var user = new AppUser { UserName = name, DisplayName = name, CreatedAt = DateTime.UtcNow };
        user.PasswordHash = _hasher.HashPassword(user, vm.Password);
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        await SignInAsync(user);
        return RedirectToAction("Index", "Home");
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        var wasCustomer = IsCustomer;
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login), wasCustomer ? new { mode = "customer" } : null);
    }

    /// <summary>Yetkisiz sayfa: müşteri kendi sayfasına, yönetici ana sayfaya döner.</summary>
    [HttpGet]
    public IActionResult Denied() =>
        IsCustomer ? RedirectToAction("Index", "Portal")
        : User.Identity?.IsAuthenticated == true ? RedirectToAction("Index", "Home")
        : RedirectToAction(nameof(Login));

    private async Task SignInAsync(AppUser user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.UserName),
            new("DisplayName", user.DisplayName ?? user.UserName)
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
            new AuthenticationProperties { IsPersistent = true });
    }

    private async Task SignInCustomerAsync(Customer c)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, c.Name),
            new(ClaimTypes.Role, AuthPolicies.CustomerRole),
            new(AuthPolicies.CustomerIdClaim, c.Id.ToString()),
            new(AuthPolicies.StampClaim, AuthPolicies.Stamp(c.PasswordHash)),
            new("DisplayName", c.Name)
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
            new AuthenticationProperties { IsPersistent = true });
    }
}
