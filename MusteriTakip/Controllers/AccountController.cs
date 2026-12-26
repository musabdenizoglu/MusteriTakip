using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Models.ViewModels;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

[AllowAnonymous]
public class AccountController : Controller
{
    private readonly AppDbContext _db;
    private readonly IPasswordHasher<AppUser> _hasher = new PasswordHasher<AppUser>();
    private readonly IPasswordHasher<Customer> _custHasher = new PasswordHasher<Customer>();

    private readonly IDataProtectionProvider _dp;
    private readonly ActivityService _act;

    public AccountController(AppDbContext db, IDataProtectionProvider dp, ActivityService act) { _db = db; _dp = dp; _act = act; }

    private bool IsCustomer => User.IsInRole(AuthPolicies.CustomerRole);
    private bool IsStaff => User.Identity?.IsAuthenticated == true && !IsCustomer;

    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return IsCustomer ? RedirectToAction("Index", "Portal") : RedirectToAction("Index", "Home");
        return View(new LoginVm { ReturnUrl = returnUrl });
    }

    /// <summary>Tek giriş formu: önce yönetici kullanıcı adı, eşleşmezse müşteri adı denenir.
    /// Kim girdiyse ona göre sayfa açılır (yönetici → ana sayfa, müşteri → kendi hesabı).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginVm vm)
    {
        if (!ModelState.IsValid) return View(vm);
        await LoginGuard.Gate.WaitAsync();
        try { return await LoginCoreAsync(vm); }
        finally { LoginGuard.Gate.Release(); }
    }

    private async Task<IActionResult> LoginCoreAsync(LoginVm vm)
    {
        // 1) Yönetici (deneme kilidi varken doğru şifre de kabul edilmez)
        var name = vm.UserName.Trim();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.UserName == name);
        if (user != null && !LoginGuard.IsLocked(user) && _hasher.VerifyHashedPassword(user, user.PasswordHash, vm.Password) != PasswordVerificationResult.Failed)
        {
            LoginGuard.Clear(user);
            await _act.LogAsync(ActivityCat.Login, "Programa giriş yaptı", who: ActivityWho.Admin, user: user.DisplayName ?? user.UserName);
            await SignInAsync(user);
            if (!string.IsNullOrEmpty(vm.ReturnUrl) && Url.IsLocalUrl(vm.ReturnUrl) && !vm.ReturnUrl.StartsWith("/Portal", StringComparison.OrdinalIgnoreCase))
                return Redirect(vm.ReturnUrl);
            return RedirectToAction("Index", "Home");
        }

        // 2) Müşteri: müşteri adı, kullanıcı adı (Müşteri Yönetimi'nde verildiyse), cep telefonu
        //    (başında 0 olmadan da olur) ya da e-posta adresi. Yalnız yöneticinin müşteri girişine izin verdiği müşteriler aranır.
        var key = vm.UserName.Trim();
        var cname = Fmt.Upper(key);
        var uname = UserKey(key);
        var phone = PhoneKey(key);
        var mail = key.Contains('@') ? key.ToLowerInvariant() : null;
        var enabled = await _db.Customers.Where(x => x.PortalEnabled).ToListAsync();
        var matches = enabled.Where(x =>
                x.Name == cname
                || (uname != "" && UserKey(x.PortalUserName) == uname)
                || (phone != null && PhoneKey(x.Phone) == phone)
                || (mail != null && (x.Email ?? "").Trim().ToLowerInvariant() == mail))
            .ToList();

        // Şifresini belirlemiş müşteri: kendi şifresiyle girer
        var withPw = matches.Where(x => !LoginGuard.IsLocked(x) && !string.IsNullOrEmpty(x.PasswordHash)
            && _custHasher.VerifyHashedPassword(x, x.PasswordHash!, vm.Password) != PasswordVerificationResult.Failed).ToList();
        if (withPw.Count == 1)
        {
            var c = withPw[0];
            LoginGuard.Clear(c);
            c.PortalLastLogin = DateTime.UtcNow;
            _act.Add(ActivityCat.Login, "Programa giriş yaptı", c.Id, who: ActivityWho.Customer, user: c.Name);
            await _db.SaveChangesAsync();
            await SignInCustomerAsync(c);
            return RedirectToAction("Index", "Portal");
        }

        // İlk giriş: henüz şifresi olmayan müşteri "1234" ile girer, yeni şifre oluşturma penceresi açılır
        if (withPw.Count == 0 && user == null && vm.Password == FirstPassword)
        {
            var fresh = matches.Where(x => !LoginGuard.IsLocked(x) && string.IsNullOrEmpty(x.PasswordHash)).ToList();
            if (fresh.Count == 1)
            {
                ViewData["SetupToken"] = Setup.Protect(fresh[0].Id.ToString(), TimeSpan.FromMinutes(15));
                ViewData["SetupName"] = fresh[0].Name;
                return View(vm);
            }
            if (fresh.Count > 1)
            {
                ModelState.AddModelError("", "Bu telefon / e-posta birden fazla müşteride kayıtlı. Lütfen müşteri adınızla giriş yapın.");
                return View(vm);
            }
        }

        // Deneme sınırı: yazılan ada uyan her hesapta sayılır (ad, telefon, e-posta aynı sayacı kullanır).
        // Şifre doğru ama birden fazla müşteriye uyuyorsa hatalı deneme sayılmaz.
        var targets = new List<ILoginLock>(matches);
        if (user != null) targets.Add(user);
        var wasOpen = targets.Any(x => !LoginGuard.IsLocked(x));
        if (withPw.Count == 0) targets.ForEach(LoginGuard.Fail);
        var open = targets.Where(x => !LoginGuard.IsLocked(x)).ToList();
        var locked = targets.Count > 0 && open.Count == 0;
        var lockNote = !locked ? "" : wasOpen ? $" · hesap {LoginGuard.LockMinutes} dakika kilitlendi" : " · hesap kilitli";

        // Hatalı giriş: hareket kayıtlarına kırmızı satır olarak yazılır (son bir saatteki deneme sayısıyla)
        var typed = key.Length > 120 ? key[..120] : key;
        var prev = await _act.RecentFailsAsync(typed);
        var who = user != null ? "yönetici" : (matches.Count == 1 ? "müşteri" : null);
        await _act.LogAsync(ActivityCat.Login,
            $"Hatalı şifre denemesi (kullanıcı adı: {typed}{(who != null ? ", " + who : "")})" + (prev > 0 ? $" · son bir saatte {prev + 1}. deneme" : "") + lockNote,
            matches.Count == 1 ? matches[0].Id : null, bad: true, who: ActivityWho.System, user: typed);

        ModelState.AddModelError("", withPw.Count > 1
            ? "Bu telefon / e-posta birden fazla müşteride kayıtlı. Lütfen müşteri adınızla giriş yapın."
            : locked ? LoginGuard.LockedMessage(targets.OrderBy(x => x.LoginLockedUntil).First())
            : open.Count > 0 ? $"Kullanıcı adı veya şifre yanlış. {open.Min(LoginGuard.Left)} hakkınız kaldı."
            : "Kullanıcı adı veya şifre yanlış. Tekrar deneyin.");
        return View(vm);
    }

    /// <summary>Kullanıcı adını karşılaştırma için sadeleştirir: boşluklar atılır, Türkçe küçük harf.</summary>
    internal static string UserKey(string? s) => (s ?? "").Trim().ToLower(Fmt.Tr);

    /// <summary>Henüz şifresi olmayan müşterinin ilk giriş şifresi.</summary>
    private const string FirstPassword = "1234";

    private ITimeLimitedDataProtector Setup => _dp.CreateProtector("MusteriTakip.CustomerFirstSetup").ToTimeLimitedDataProtector();

    /// <summary>Telefonu karşılaştırma için sadeleştirir: yalnız rakamlar, baştaki 90 / 0 atılır. 7 haneden kısaysa null.</summary>
    internal static string? PhoneKey(string? s)
    {
        var d = new string((s ?? "").Where(char.IsDigit).ToArray());
        if (d.Length == 12 && d.StartsWith("90")) d = d[2..];
        d = d.TrimStart('0');
        return d.Length >= 7 ? d : null;
    }

    // ---- Müşteri: ilk girişte ("1234" ile) yeni şifre oluşturma penceresi ----
    [HttpGet]
    public IActionResult CustomerSetup() => RedirectToAction(nameof(Login));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CustomerSetup(CustomerSetupVm vm)
    {
        int id = 0;
        try { id = int.Parse(Setup.Unprotect(vm.Token ?? "")); }
        catch
        {
            TempData["Error"] = "Şifre oluşturma süresi doldu. Lütfen 1234 ile yeniden giriş yapın.";
            return RedirectToAction(nameof(Login));
        }
        var c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == id);
        if (c == null || !c.PortalEnabled || !string.IsNullOrEmpty(c.PasswordHash))
        {
            TempData["Error"] = "Bu müşteri için şifre zaten oluşturulmuş ya da giriş kapalı. Lütfen giriş yapın.";
            return RedirectToAction(nameof(Login));
        }
        if (vm.Password == FirstPassword)
            ModelState.AddModelError(nameof(vm.Password), "Yeni şifre 1234 olamaz. Başka bir şifre belirleyin.");
        if (!ModelState.IsValid)
        {
            // Hatalar giriş formuna değil, açık kalan şifre oluşturma penceresine yazılır
            ViewData["SetupError"] = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).FirstOrDefault();
            ModelState.Clear();
            ViewData["SetupToken"] = vm.Token;
            ViewData["SetupName"] = c.Name;
            return View(nameof(Login), new LoginVm { UserName = vm.UserName ?? c.Name });
        }
        c.PasswordHash = _custHasher.HashPassword(c, vm.Password);
        LoginGuard.Clear(c);
        c.PortalLastLogin = DateTime.UtcNow;
        c.PortalPasswordAt = DateTime.UtcNow;
        _act.Add(ActivityCat.Account, "İlk girişte kendi şifresini oluşturdu", c.Id, who: ActivityWho.Customer, user: c.Name);
        _act.Add(ActivityCat.Login, "Programa giriş yaptı", c.Id, who: ActivityWho.Customer, user: c.Name);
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
        if (User.Identity?.IsAuthenticated == true)
        {
            int? cid = int.TryParse(User.FindFirst(AuthPolicies.CustomerIdClaim)?.Value, out var ci) ? ci : null;
            await _act.LogAsync(ActivityCat.Login, "Programdan çıkış yaptı", IsCustomer ? cid : null);
        }
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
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
