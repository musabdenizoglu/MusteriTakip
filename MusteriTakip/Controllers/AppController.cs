using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using MusteriTakip.Helpers;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Telefonun ana ekranına eklenen ikon: web manifest ve ikondan açılış. İkisi de girişsiz okunabilir.</summary>
[AllowAnonymous]
public class AppController : Controller
{
    /// <summary>İşyeri adından başka bilgi içermez. Bütün adresler görelidir (sunucuya taşınınca değişmez).</summary>
    [HttpGet("/manifest.webmanifest")]
    [ResponseCache(NoStore = true)]
    public async Task<IActionResult> Manifest([FromServices] SettingsService settings, [FromServices] IFileVersionProvider files)
    {
        var name = (await settings.GetAsync()).ShopName?.Trim();
        if (string.IsNullOrEmpty(name)) name = "Müşteri Takip";
        var root = Url.Content("~/");
        // Dosya değişince adresin sonundaki sürüm de değişir: telefon yeni logoyu alır
        object Icon(string file, int size, string purpose) => new
        {
            src = files.AddFileVersionToPath(Request.PathBase, Url.Content("~/icons/" + file)),
            sizes = $"{size}x{size}", type = "image/png", purpose
        };
        return new JsonResult(new
        {
            id = root, name, short_name = name, lang = "tr", dir = "ltr",
            start_url = Url.Action(nameof(Start)), scope = root, display = "standalone",
            background_color = "#D7E0EC", theme_color = "#E9EFF7",
            icons = new[] { Icon("icon-192.png", 192, "any"), Icon("icon-512.png", 512, "any"), Icon("icon-maskable-512.png", 512, "maskable") }
        }) { ContentType = "application/manifest+json; charset=utf-8" };
    }

    /// <summary>İkondan açılış: yönetici → Ana Sayfa, müşteri → kendi sayfası, girişsiz → giriş ekranı.</summary>
    [HttpGet]
    [ResponseCache(NoStore = true)]
    public IActionResult Start() =>
        User.Identity?.IsAuthenticated != true ? RedirectToAction("Login", "Account")
        : User.IsInRole(AuthPolicies.CustomerRole) ? RedirectToAction("Index", "Portal")
        : RedirectToAction("Index", "Home");
}
