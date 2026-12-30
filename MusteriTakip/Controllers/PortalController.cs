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

    /// <summary>Bakiye limitine ulaşan müşteriye gösterilen mesaj.</summary>
    public const string NoMailMsg = "Dosya linklerini e-postayla gönderme izniniz yok. Bilgi için işletmeyle iletişime geçin.";

    public const string LockedMsg ="Bakiye limitinize ulaştığınız için dosya indirme şu anda kapalı. Ödeme sonrası indirme yeniden açılır; bilgi için işletmeyle iletişime geçin.";

    /// <summary>Müşterinin yazdığı e-posta adresini doğrular; geçersizse null.</summary>
    private static string? CleanEmail(string? s)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length > 120 || s.Contains(',') || s.Contains(';')) return null;
        try { var a = new System.Net.Mail.MailAddress(s); return a.Address == s && s.Contains('@') && s.Split('@')[1].Contains('.') ? s : null; }
        catch { return null; }
    }

    private readonly ActivityService _act;

    private readonly PeriodService _period;
    private readonly OrderFileService _files;
    private readonly MusteriTakip.Data.AppDbContext _db;

    public PortalController(LedgerService ledger, SettingsService settings, MailService mail, ILogger<PortalController> log, ActivityService act, PeriodService period, OrderFileService files, MusteriTakip.Data.AppDbContext db)
    {
        _ledger = ledger; _settings = settings; _mail = mail; _log = log; _act = act; _period = period; _files = files; _db = db;
    }

    /// <summary>Aynı sayfanın görüntülenmesi 10 dakikada bir kez kaydedilir (yenilemeler kayıtları doldurmasın).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _lastView = new();
    private async Task LogViewAsync(Customer c, string page, string text)
    {
        var key = c.Id + ":" + page; var now = DateTime.UtcNow;
        if (_lastView.TryGetValue(key, out var t) && now - t < TimeSpan.FromMinutes(10)) return;
        _lastView[key] = now;
        await _act.LogAsync(ActivityCat.View, text, c.Id);
    }

    /// <summary>Müşterinin kendi (silinmemiş, borç olmayan) siparişindeki harici link; yoksa null.</summary>
    private static (OrderRecord r, OrderLink l)? OwnLink(Customer c, int linkId)
    {
        if (!c.PortalOrders) return null;
        foreach (var r in c.Records.Where(x => !x.IsDebt))
            if (r.Links.FirstOrDefault(x => x.Id == linkId) is { } l) return (r, l);
        return null;
    }

    private static string LinkTitle(Customer c, OrderRecord r, OrderLink l) =>
        string.Join(" · ", new[] { r.Code, !c.PortalRecords && c.PortalRecordsBasic ? null : r.Model, LinkPreviewService.Label(l) }.Where(s => !string.IsNullOrWhiteSpace(s)));

    // GET /Portal/Link/5 (link kimliği) — harici linki açar; Drive / Dropbox dosyasıysa doğrudan indirir (yetki ve bakiye limiti denetlenir, kaydedilir)
    public async Task<IActionResult> Link(int id)
    {
        var c = await CurrentAsync();
        if (c == null) return await Kick();
        if (OwnLink(c, id) is not { } hit) return RedirectToAction(nameof(Index));
        var (r, l) = hit;
        var title = LinkTitle(c, r, l);
        if (!c.PortalDownload)
        {
            await _act.LogAsync(ActivityCat.File, $"Dosya indirmek istedi, indirme izni olmadığı için engellendi · {title}", c.Id, bad: true);
            TempData["Error"] = "Dosya indirme izniniz yok. Bilgi için işletmeyle iletişime geçin.";
            return RedirectToAction(nameof(Index));
        }
        if (LedgerService.DownloadLocked(c))
        {
            await _act.LogAsync(ActivityCat.File, $"Dosya indirmek istedi, bakiye limiti aşıldığı için engellendi · {title}", c.Id, bad: true);
            TempData["Error"] = LockedMsg;
            return RedirectToAction(nameof(Index));
        }
        var href = LinkPreviewService.Href(l);
        if (href == "#") return RedirectToAction(nameof(Index));
        await _act.LogAsync(ActivityCat.File, $"Dosyayı indirdi · {title}", c.Id);
        return Redirect(href);
    }

    /// <summary>Müşterinin kendi (silinmemiş, borç olmayan) siparişindeki dosya; yoksa null.</summary>
    private static (OrderRecord r, OrderFile f)? OwnFile(Customer c, int fileId)
    {
        if (!c.PortalOrders) return null;
        foreach (var r in c.Records.Where(x => !x.IsDebt))
        {
            var f = r.Files.FirstOrDefault(x => x.Id == fileId);
            if (f != null) return (r, f);
        }
        return null;
    }

    private static string FileTitle(Customer c, OrderRecord r, OrderFile f) =>
        (string.IsNullOrEmpty(r.Code) ? "" : r.Code + " · ") + (!c.PortalRecords && c.PortalRecordsBasic ? "" : r.Model + " · ") + f.FileName;

    // GET /Portal/File/7 — sipariş dosyasını indirir (yetki ve bakiye limiti denetlenir, kaydedilir)
    public async Task<IActionResult> File(int id)
    {
        var c = await CurrentAsync();
        if (c == null) return await Kick();
        if (OwnFile(c, id) is not { } hit) return NotFound();
        var (r, f) = hit;
        if (!c.PortalDownload)
        {
            await _act.LogAsync(ActivityCat.File, $"Dosya indirmek istedi, indirme izni olmadığı için engellendi · {FileTitle(c, r, f)}", c.Id, bad: true);
            TempData["Error"] = "Dosya indirme izniniz yok. Bilgi için işletmeyle iletişime geçin.";
            return RedirectToAction(nameof(Index));
        }
        if (LedgerService.DownloadLocked(c))
        {
            await _act.LogAsync(ActivityCat.File, $"Dosya indirmek istedi, bakiye limiti aşıldığı için engellendi · {FileTitle(c, r, f)}", c.Id, bad: true);
            TempData["Error"] = LockedMsg;
            return RedirectToAction(nameof(Index));
        }
        var res = _files.Open(f, attachment: true);
        if (res == null) { TempData["Error"] = "Dosya bulunamadı. Lütfen işletmeyle iletişime geçin."; return RedirectToAction(nameof(Index)); }
        f.CustomerSeenAt ??= DateTime.UtcNow;
        await _act.LogAsync(ActivityCat.File, $"Dosyayı indirdi · {FileTitle(c, r, f)}", c.Id);
        return res;
    }

    // GET /Portal/FilePreview/7 — 3B önizleme verisi (STL/OBJ). Önizleme izni gerekir; bakiye limiti önizlemeyi kapatmaz.
    public async Task<IActionResult> FilePreview(int id)
    {
        var c = await CurrentAsync();
        if (c == null) return Unauthorized();
        if (OwnFile(c, id) is not { } hit || !c.PortalFiles || !OrderFileService.CanPreview(hit.f.FileName)) return NotFound();
        var (r, f) = hit;
        var res = _files.Open(f, attachment: false);
        if (res == null) return NotFound();
        f.CustomerSeenAt ??= DateTime.UtcNow;
        await LogViewAsync(c, "pv:" + f.Id, $"3B önizledi · {FileTitle(c, r, f)}");
        await _db.SaveChangesAsync();   // CustomerSeenAt (kayıt 10 dakikada bir yazılsa da)
        return res;
    }

    // GET /Portal/LinkPreview/5 (link kimliği) — harici linkteki 3B dosyanın adresi (Drive / Dropbox). Adres müşterinin tarayıcısına
    // gittiği için önizleme izninin yanında indirme izni de gerekir ve bakiye limiti denetlenir.
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> LinkPreview(int id, [FromServices] LinkPreviewService links)
    {
        var c = await CurrentAsync();
        if (c == null) return Unauthorized();
        if (OwnLink(c, id) is not { } hit || links.Get(hit.l) is not { } p) return NotFound();
        if (!c.PortalFiles || !c.PortalDownload || LedgerService.DownloadLocked(c)) return StatusCode(403);
        await LogViewAsync(c, "pl:" + hit.l.Id, "3B önizledi · " + LinkTitle(c, hit.r, hit.l));
        return Json(p);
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

    // GET /Portal?tab=records|cari
    // Görünüm yöneticinin müşteri sayfasıyla (Customers/Details) aynıdır; yalnız okunur.
    public async Task<IActionResult> Index(string? tab, string? year)
    {
        var full = await CurrentAsync();
        if (full == null) return await Kick();
        // Yıl sonu devri yapıldıysa müşteri de seçilen dönemi (varsayılan: açık dönem) ve devir satırlarını görür
        var per = await _period.ResolveAsync(year);
        var st = await _settings.GetAsync();
        var vm = BuildVm(full, per, st.ShopName, tab);
        await LogViewAsync(vm.Customer, vm.Tab, vm.Tab switch { "records" => "Sipariş geçmişini görüntüledi", "cari" => "Ödemelerini görüntüledi", _ => "Hesabını görüntüledi" });
        return View(vm);
    }

    /// <summary>Müşterinin sayfasının içeriği. Yöneticinin önizlemesi (Access/Preview) de aynı içeriği kullanır:
    /// önizlemede müşterinin gördüğünden farklı bir şey görünmesin.</summary>
    public static PortalVm BuildVm(Customer full, PeriodSel per, string? shopName, string? tab)
    {
        var c = LedgerService.PeriodView(full, per);
        var t = tab == "cari" && c.PortalMovements ? "cari" : (c.PortalOrders ? "records" : (c.PortalMovements ? "cari" : "none"));
        return new PortalVm
        {
            Customer = c,
            ShopName = string.IsNullOrWhiteSpace(shopName) ? "Müşteri Takip" : shopName!,
            Totals = LedgerService.CustomerTotals(c),
            Tab = t,
            DownloadLocked = LedgerService.DownloadLocked(full),
            Period = per,
            Records = c.PortalOrders
                ? c.Records.Where(r => !r.IsDebt).OrderByDescending(r => r.Date).ThenByDescending(r => r.CreatedAt).ToList()
                : new(),
            History = c.PortalMovements
                ? LedgerService.Movements(new[] { c }, null).ToList()
                : new()
        };
    }

    /// <summary>Hesap ekstresinin içeriği (müşteri ve yönetici önizlemesi için ortak).</summary>
    public static StatementVm BuildStatementVm(Customer c, string? shopName, int? closedYear, string? from, string? to, bool print)
    {
        var f = Dates.TryParse(from);
        var t = Dates.TryParse(to);
        // Yıl sonu devri yapıldıysa tarih seçilmeyen ekstre açık dönemden başlar (önceki yıllar "Devreden bakiye" satırında)
        if (f == null && t == null && from == null && closedYear is { } cy) f = new DateOnly(cy + 1, 1, 1);
        return new StatementVm
        {
            Customer = c,
            ShopName = string.IsNullOrWhiteSpace(shopName) ? "Müşteri Takip" : shopName!,
            From = f,
            To = t,
            Rows = LedgerService.Statement(c, f, t, null),
            Totals = LedgerService.CustomerTotals(c),
            AutoPrint = print
        };
    }

    // POST /Portal/SendLinks (ids=1&ids=2…, to=adres) — seçilen siparişlerin indirme linklerini tek e-postada,
    // müşterinin yazdığı adrese gönderir. Müşteri yalnız kendi siparişlerinin linklerini gönderebilir;
    // e-postanın içeriği sabittir (sipariş adları + linkler).
    // Sayfa arka planda gönderirse (X-Requested-With: fetch) sonuç JSON döner: sayfa yenilenmez, mesaj yerinde gösterilir.
    // Betik çalışmazsa normal form gönderimi olur ve sonuç sayfanın üstünde mesaj olarak görünür.
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SendLinks(int[]? ids, string? to)
    {
        var ajax = Request.Headers["X-Requested-With"] == "fetch";
        var c = await CurrentAsync();
        if (c == null)
        {
            if (!ajax) return await Kick();
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Json(new { ok = false, msg = "Oturumunuz sona erdi. Lütfen yeniden giriş yapın.", login = Url.Action("Login", "Account") });
        }
        var (ok, msg) = await SendLinksCoreAsync(c, ids ?? Array.Empty<int>(), to);
        if (ok) await _act.LogAsync(ActivityCat.File, "Dosya linklerini e-postayla gönderdi: " + msg, c.Id);
        else if (msg == LockedMsg || msg == NoMailMsg) await _act.LogAsync(ActivityCat.File, "Dosya linklerini e-postayla göndermek istedi, " + (msg == LockedMsg ? "bakiye limiti aşıldığı" : "izni olmadığı") + " için engellendi", c.Id, bad: true);
        if (ajax) return Json(new { ok, msg });
        TempData[ok ? "Ok" : "Error"] = msg;
        return RedirectToAction(nameof(Index));
    }

    private async Task<(bool ok, string msg)> SendLinksCoreAsync(Customer c, int[] ids, string? to)
    {
        var want = ids.Distinct().ToHashSet();
        // Yalnız müşterinin kendi, linki olan siparişleri; sayfadaki sırayla (yeniden eskiye)
        var recs = c.PortalOrders
            ? c.Records.Where(x => want.Contains(x.Id) && !x.IsDebt && (x.Files.Count > 0 || x.Links.Count > 0))
                .OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAt).ToList()
            : new List<OrderRecord>();
        if (!c.PortalMail || !c.PortalDownload) return (false, NoMailMsg);
        if (want.Count == 0) return (false, "Lütfen dosyası gönderilecek siparişleri seçin.");
        if (recs.Count == 0) return (false, "Seçilen siparişlerde gönderilecek dosya yok.");
        // Bakiye limitine ulaşıldıysa linkler gönderilmez (sayfadaki düğmeler de kapalıdır)
        if (LedgerService.DownloadLocked(c)) return (false, LockedMsg);
        var email = CleanEmail(to);
        if (email == null) return (false, "Lütfen geçerli bir e-posta adresi yazın.");
        if (!_mail.IsConfigured) return (false, "E-posta gönderimi şu anda kullanılamıyor. Lütfen işletmeyle iletişime geçin.");

        var now = DateTime.UtcNow;
        var key = c.Id + ":" + string.Join(",", recs.Select(r => r.Id).OrderBy(i => i)) + ":" + email.ToLowerInvariant();
        if (_lastSend.TryGetValue(key, out var last) && now - last < SendGap)
            return (false, "Bu siparişlerin linkleri az önce bu adrese gönderildi. Lütfen e-postanızı kontrol edin.");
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
        // Sınırlı görünümde (yalnız sınırlı yetki varsa) model ismi gösterilmez: e-postada da yalnız model kodu (yoksa "Sipariş")
        var basic = !c.PortalRecords && c.PortalRecordsBasic;
        string Title(OrderRecord r) => basic
            ? (string.IsNullOrEmpty(r.Code) ? "Sipariş" : r.Code)
            : (string.IsNullOrEmpty(r.Code) ? "" : r.Code + " · ") + r.Model;
        var one = recs.Count == 1;
        // Her dosya için 7 gün geçerli kişisel indirme linki (/s/m/…); tıklandığında bakiye limiti yeniden denetlenir
        string Links(OrderRecord r) => string.Concat(r.Files.OrderBy(f => f.CreatedAt).ThenBy(f => f.Id).Select(f =>
                $"<a href=\"{H(_files.MailLink(Request, f))}\">{H(f.FileName)}</a> <span style=\"color:#777\">({H(OrderFileService.FmtSize(f.Size))})</span><br>"))
            + string.Concat(r.Links.OrderBy(l => l.Id).Select(l => $"<a href=\"{H(l.Url)}\">{H(LinkPreviewService.Label(l))}</a><br>"));
        var items = string.Concat(recs.Select(r =>
            $"<li style=\"margin:0 0 12px\"><b>{H(Title(r))}</b> ({H(Fmt.Date(r.Date))})<br>{Links(r)}</li>"));
        var html =
            $"<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:15px;color:#222\">" +
            $"<p>Merhaba {H(c.Name)},</p>" +
            $"<p>{(one ? "Siparişinizin dosyasını" : "Siparişlerinizin dosyalarını")} aşağıdaki linklerden indirebilirsiniz. Dosya linkleri {OrderFileService.MailLinkLife.Days} gün geçerlidir:</p>" +
            $"<ul style=\"padding-left:20px\">{items}</ul>" +
            $"<p>İyi günler dileriz.<br>{H(shop)}</p></div>";
        var subject = one ? $"{shop} · {Title(recs[0])} indirme linki" : $"{shop} · {recs.Count} siparişin indirme linkleri";
        try
        {
            await _mail.SendAsync(email, subject, html, shop);
            _lastSend[key] = DateTime.UtcNow;
            return (true, one ? $"İndirme linki {email} adresine gönderildi." : $"{recs.Count} siparişin indirme linkleri {email} adresine gönderildi.");
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "İndirme linki e-postası gönderilemedi (müşteri {CustomerId}, siparişler {RecordIds})", c.Id, string.Join(",", recs.Select(r => r.Id)));
            return (false, "E-posta gönderilemedi. Lütfen daha sonra tekrar deneyin.");
        }
    }

    // GET /Portal/Statement?from=..&to=..&print=true
    // embed=1: portal sayfasındaki görünmez çerçeve için (üst çubuk yok); yazdır / PDF kaydet penceresi portal sayfasında açılır
    public async Task<IActionResult> Statement(string? from, string? to, bool print = false, bool embed = false)
    {
        var c = await CurrentAsync();
        if (c == null) return await Kick();
        if (!c.PortalStatement) return RedirectToAction(nameof(Index));
        await LogViewAsync(c, "stmt", print || embed ? "Hesap ekstresini yazdırdı / PDF aldı" : "Hesap ekstresini açtı");
        var st = await _settings.GetAsync();
        ViewData["Portal"] = true;
        ViewData["Embed"] = embed;
        return View("~/Views/Customers/Statement.cshtml", BuildStatementVm(c, st.ShopName, st.ClosedYear, from, to, print));
    }
}
