using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MusteriTakip.Helpers;

namespace MusteriTakip.Controllers;

/// <summary>"Mobil sürüme geç / Masaüstü sürümüne geç" bağlantısı: tercih çerezde saklanır, aynı sayfaya dönülür.
/// Yönetici, müşteri ve giriş yapmamış herkes kullanabilir (yalnız görünüm tercihidir).</summary>
[AllowAnonymous]
public class ViewModeController : Controller
{
    // GET /ViewMode/Set?v=m|d&returnUrl=/Kasa
    [HttpGet]
    public IActionResult Set(string? v, string? returnUrl)
    {
        var val = v == MobileView.Mobile ? MobileView.Mobile : MobileView.Desktop;
        Response.Cookies.Append(MobileView.Cookie, val, new CookieOptions
        {
            Expires = DateTimeOffset.UtcNow.AddYears(1),
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = Request.IsHttps,
            Path = "/"
        });
        return LocalRedirect(!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/");
    }
}
