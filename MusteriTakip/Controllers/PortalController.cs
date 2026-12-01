using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Models.ViewModels;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Müşteri girişi: müşteri yalnız kendi sayfasını, yetki verilen bölümleri salt okunur görür.
/// Burada hiçbir kayıt değiştiren (POST) işlem yoktur.</summary>
[Authorize(Policy = AuthPolicies.Customer)]
public class PortalController : Controller
{
    private readonly LedgerService _ledger;
    private readonly SettingsService _settings;
    private readonly MailService _mail;
    private readonly ILogger<PortalController> _log;

    /// <summary>Art arda gönderim sınırı: aynı sipariş + aynı adrese 1 dakikada bir; müşteri başına saatte en çok 10 e-posta.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _lastSend = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, List<DateTime>> _hourly = new();
    private static readonly TimeSpan SendGap = TimeSpan.FromMinutes(1);
    private const int HourlyLimit = 10;

    /// <summary>Müşterinin yazdığı e-posta adresini doğrular; geçersizse null.</summary>
    private static string? CleanEmail(string? s)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length > 120 || s.Contains(',') || s.Contains(';')) return null;
        try { var a = new System.Net.Mail.MailAddress(s); return a.Address == s && s.Contains('@') && s.Split('@')[1].Contains('.') ? s : null; }
        catch { return null; }
    }

    public PortalController(LedgerService ledger, SettingsService settings, MailService mail, ILogger<PortalController> log)
    {
        _ledger = ledger; _settings = settings; _mail = mail; _log = log;
    }

    /// <summary>Oturumdaki müşteriyi yükler; giriş kapatıldıysa ya da şifre değiştiyse null döner.</summary>
    private async Task<Customer?> CurrentAsync()
    {
        if (!int.TryParse(User.FindFirst(AuthPolicies.CustomerIdClaim)?.Value, out var id)) return null;
        var c = await _ledger.LoadCustomerAsync(id);
        if (c == null || !c.PortalEnabled || string.IsNullOrEmpty(c.PasswordHash)) return null;
        if (User.FindFirst(AuthPolicies.StampClaim)?.Value != AuthPolicies.Stamp(c.PasswordHash)) return null;
        return c;
    }

    private async Task<IActionResult> Kick()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        TempData["Error"] = "Oturumunuz sona erdi. Lütfen yeniden giriş yapın.";
        return RedirectToAction("Login", "Account");
    }

    // GET /Portal?tab=records|cari&kind=Altın
    // Görünüm yöneticinin müşteri sayfasıyla (Customers/Details) aynıdır; yalnız okunur.
    public async Task<IActionResult> Index(string? tab, string? kind)
    {
        var c = await CurrentAsync();
        if (c == null) return await Kick();
        var st = await _settings.GetAsync();
        var t = tab == "cari" && c.PortalMovements ? "cari" : (c.PortalOrders ? "records" : (c.PortalMovements ? "cari" : "none"));
        IslemTuru? k = kind switch { "Altın" => IslemTuru.Altin, "Kalıp" => IslemTuru.Kalip, _ => null };
        return View(new PortalVm
        {
            Customer = c,
            ShopName = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName!,
            Totals = LedgerService.CustomerTotals(c, k),
            KindFilter = k == null ? null : kind,
            Tab = t,
            Records = c.PortalOrders
                ? c.Records.Where(r => !r.IsDebt).OrderByDescending(r => r.Date).ThenByDescending(r => r.CreatedAt).ToList()
                : new(),
            History = c.PortalMovements
                ? LedgerService.Movements(new[] { c }, null).Where(m => k == null || m.Kind == k || m.Kind == null).ToList()
                : new()
        });
    }

    // POST /Portal/SendLink/5 (to=adres) — siparişin indirme linkini müşterinin yazdığı e-posta adresine gönderir.
    // Müşteri yalnız kendi siparişinin linkini gönderebilir; e-postanın içeriği sabittir (sipariş adı + link).
    // Sayfa arka planda gönderirse (X-Requested-With: fetch) sonuç JSON döner: sayfa yenilenmez, mesaj yerinde gösterilir.
    // Betik çalışmazsa normal form gönderimi olur ve sonuç sayfanın üstünde mesaj olarak görünür.
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SendLink(int id, string? to)
    {
        var ajax = Request.Headers["X-Requested-With"] == "fetch";
        var c = await CurrentAsync();
        if (c == null)
        {
            if (!ajax) return await Kick();
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Json(new { ok = false, msg = "Oturumunuz sona erdi. Lütfen yeniden giriş yapın.", login = Url.Action("Login", "Account") });
        }
        var (ok, msg) = await SendLinkCoreAsync(c, id, to);
        if (ajax) return Json(new { ok, msg });
        TempData[ok ? "Ok" : "Error"] = msg;
        return RedirectToAction(nameof(Index));
    }

    private async Task<(bool ok, string msg)> SendLinkCoreAsync(Customer c, int id, string? to)
    {
        var r = c.PortalOrders ? c.Records.FirstOrDefault(x => x.Id == id && !x.IsDebt) : null;
        if (r == null || string.IsNullOrEmpty(r.DownloadUrl)) return (false, "Bu sipariş için indirme linki yok.");
        var email = CleanEmail(to);
        if (email == null) return (false, "Lütfen geçerli bir e-posta adresi yazın.");
        if (!_mail.IsConfigured) return (false, "E-posta gönderimi şu anda kullanılamıyor. Lütfen işletmeyle iletişime geçin.");

        var now = DateTime.UtcNow;
        var key = c.Id + ":" + r.Id + ":" + email.ToLowerInvariant();
        if (_lastSend.TryGetValue(key, out var last) && now - last < SendGap)
            return (false, "Bu siparişin linki az önce bu adrese gönderildi. Lütfen e-postanızı kontrol edin.");
        var hist = _hourly.GetOrAdd(c.Id, _ => new List<DateTime>());
        lock (hist)
        {
            hist.RemoveAll(t => now - t > TimeSpan.FromHours(1));
            if (hist.Count >= HourlyLimit) return (false, "Kısa sürede çok fazla e-posta gönderildi. Lütfen biraz sonra tekrar deneyin.");
            hist.Add(now);
        }

        var st = await _settings.GetAsync();
        var shop = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName!;
        string H(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
        // Sınırlı görünümde model ismi gösterilmez: e-postada da yalnız model kodu (yoksa "Sipariş")
        var title = c.PortalRecordsBasic
            ? (string.IsNullOrEmpty(r.Code) ? "Sipariş" : r.Code)
            : (string.IsNullOrEmpty(r.Code) ? "" : r.Code + " · ") + r.Model;
        var html =
            $"<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:15px;color:#222\">" +
            $"<p>Merhaba {H(c.Name)},</p>" +
            $"<p><b>{H(title)}</b> ({H(Fmt.Date(r.Date))}) siparişinizin dosyasını aşağıdaki linkten indirebilirsiniz:</p>" +
            $"<p><a href=\"{H(r.DownloadUrl)}\">{H(r.DownloadUrl)}</a></p>" +
            $"<p>İyi günler dileriz.<br>{H(shop)}</p></div>";
        try
        {
            await _mail.SendAsync(email, $"{shop} · {title} indirme linki", html, shop);
            _lastSend[key] = DateTime.UtcNow;
            return (true, $"İndirme linki {email} adresine gönderildi.");
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "İndirme linki e-postası gönderilemedi (müşteri {CustomerId}, sipariş {RecordId})", c.Id, r.Id);
            return (false, "E-posta gönderilemedi. Lütfen daha sonra tekrar deneyin.");
        }
    }

    // GET /Portal/Statement?from=..&to=..&print=true
    public async Task<IActionResult> Statement(string? from, string? to, bool print = false)
    {
        var c = await CurrentAsync();
        if (c == null) return await Kick();
        if (!c.PortalStatement) return RedirectToAction(nameof(Index));
        var st = await _settings.GetAsync();
        var f = Dates.TryParse(from);
        var t = Dates.TryParse(to);
        ViewData["Portal"] = true;
        return View("~/Views/Customers/Statement.cshtml", new StatementVm
        {
            Customer = c,
            ShopName = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName!,
            From = f,
            To = t,
            Rows = LedgerService.Statement(c, f, t, null),
            Totals = LedgerService.CustomerTotals(c),
            AutoPrint = print
        });
    }
}
