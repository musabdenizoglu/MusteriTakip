using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Models;
using MusteriTakip.Models.ViewModels;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Giriş gerektirmeyen sipariş sayfaları:
/// <list type="bullet">
/// <item>/s/{anahtar} — siparişe özel link (yalnız o sipariş ve dosyaları; 📎 kartından açılıp kapatılır)</item>
/// <item>/s/m/{imza} — müşterinin e-postasına giden, 7 gün geçerli kişisel dosya indirme linki</item>
/// </list>
/// Her indirmede bakiye limiti yeniden denetlenir; sipariş çöp kutusundaysa link geçersizdir.</summary>
[AllowAnonymous]
public class ShareController : Controller
{
    private readonly AppDbContext _db;
    private readonly LedgerService _ledger;
    private readonly SettingsService _settings;
    private readonly ActivityService _act;
    private readonly OrderFileService _files;

    public ShareController(AppDbContext db, LedgerService ledger, SettingsService settings, ActivityService act, OrderFileService files)
    {
        _db = db; _ledger = ledger; _settings = settings; _act = act; _files = files;
    }

    /// <summary>Aynı ziyaretçinin (IP + link) açılışı 10 dakikada bir sayılır ve kaydedilir.</summary>
    private static readonly ConcurrentDictionary<string, DateTime> _lastView = new();
    private bool FirstViewIn10Min(string key)
    {
        var now = DateTime.UtcNow;
        if (_lastView.TryGetValue(key, out var t) && now - t < TimeSpan.FromMinutes(10)) return false;
        _lastView[key] = now;
        if (_lastView.Count > 5000) foreach (var k in _lastView.Where(x => now - x.Value > TimeSpan.FromMinutes(10)).Select(x => x.Key).ToList()) _lastView.TryRemove(k, out _);
        return true;
    }

    private string Ip => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "?";
    private static string RecTxt(OrderRecord r) => string.Join(" · ", new[] { r.Code, r.Model }.Where(s => !string.IsNullOrWhiteSpace(s)));
    private const string Who = "Sipariş linki";

    /// <summary>Anahtarı geçerli (açık, süresi dolmamış, silinmemiş) siparişi müşterisi ve dosyalarıyla yükler.</summary>
    private async Task<(OrderRecord r, Customer c)?> FindAsync(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 32) return null;
        var r = await _db.OrderRecords.Include(x => x.Files).Include(x => x.Links).AsSplitQuery().FirstOrDefaultAsync(x => x.ShareToken == token && !x.IsDebt);
        if (r == null || r.ShareExpired) return null;
        // Bakiye limiti hesabı için müşterinin tüm kayıtları gerekir (silinmiş müşteride null döner)
        var c = await _ledger.LoadCustomerAsync(r.CustomerId);
        return c == null ? null : (r, c);
    }

    private async Task<IActionResult> InvalidAsync(string text)
    {
        await _act.LogAsync(ActivityCat.View, text, bad: true, who: ActivityWho.System);
        Response.StatusCode = 404;
        return await PageAsync(null);
    }

    private async Task<IActionResult> PageAsync(ShareVm? vm)
    {
        var st = await _settings.GetAsync();
        ViewData["Shop"] = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName;
        ViewData["Anon"] = true;
        return View("Index", vm);
    }

    // GET /s/{token}
    [HttpGet("s/{token}")]
    public async Task<IActionResult> Index(string token)
    {
        if (await FindAsync(token) is not { } hit) return await InvalidAsync("Geçersiz / süresi dolmuş sipariş linki açılmaya çalışıldı");
        var (r, c) = hit;
        if (FirstViewIn10Min("v:" + Ip + ":" + token))
        {
            r.ShareViews++;
            r.ShareLastView = DateTime.UtcNow;
            await _act.LogAsync(ActivityCat.View, "Siparişe özel link açıldı → " + RecTxt(r), c.Id, who: ActivityWho.Customer, user: Who);
        }
        return await PageAsync(new ShareVm
        {
            R = r,
            C = c,
            Token = token,
            Locked = LedgerService.DownloadLocked(c),
            Missing = r.Files.Where(f => !_files.Exists(f)).Select(f => f.Id).ToHashSet()
        });
    }

    // GET /s/{token}/f/{fileId} — indir
    [HttpGet("s/{token}/f/{fileId:int}")]
    public async Task<IActionResult> File(string token, int fileId)
    {
        if (await FindAsync(token) is not { } hit) return await InvalidAsync("Geçersiz / süresi dolmuş sipariş linkinden dosya indirilmek istendi");
        var (r, c) = hit;
        var f = r.Files.FirstOrDefault(x => x.Id == fileId);
        if (f == null) return NotFound();
        if (!r.ShareDownload) return RedirectToAction(nameof(Index), new { token });
        if (LedgerService.DownloadLocked(c))
        {
            await _act.LogAsync(ActivityCat.File, $"Sipariş linkinden dosya indirilmek istendi, bakiye limiti aşıldığı için engellendi · {f.FileName} → {RecTxt(r)}", c.Id, bad: true, who: ActivityWho.Customer, user: Who);
            return RedirectToAction(nameof(Index), new { token });
        }
        var res = _files.Open(f, attachment: true);
        if (res == null) return NotFound("Dosya bulunamadı.");
        await _act.LogAsync(ActivityCat.File, $"Dosya indirildi: {f.FileName} → {RecTxt(r)} (sipariş linki)", c.Id, who: ActivityWho.Customer, user: Who);
        return res;
    }

    // GET /s/{token}/p/{fileId} — 3B önizleme verisi (her zaman açık; dosya ekranda gösterilir)
    [HttpGet("s/{token}/p/{fileId:int}")]
    public async Task<IActionResult> Preview(string token, int fileId)
    {
        if (await FindAsync(token) is not { } hit) return NotFound();
        var (r, c) = hit;
        var f = r.Files.FirstOrDefault(x => x.Id == fileId);
        if (f == null || !OrderFileService.CanPreview(f.FileName)) return NotFound();
        var res = _files.Open(f, attachment: false);
        if (res == null) return NotFound();
        if (FirstViewIn10Min("p:" + Ip + ":" + f.Id))
            await _act.LogAsync(ActivityCat.File, $"3B önizleme açıldı: {f.FileName} → {RecTxt(r)} (sipariş linki)", c.Id, who: ActivityWho.Customer, user: Who);
        return res;
    }

    // GET /s/{token}/l/{linkId} — harici linkteki 3B dosyanın adresi (Drive / Dropbox); linkin kendisi gibi indirme izni ister
    [HttpGet("s/{token}/l/{linkId:int}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> LinkPreview(string token, int linkId, [FromServices] LinkPreviewService links)
    {
        if (await FindAsync(token) is not { } hit) return NotFound();
        var (r, c) = hit;
        var l = r.Links.FirstOrDefault(x => x.Id == linkId);
        if (l == null || links.Get(l) is not { } p) return NotFound();
        if (!r.ShareDownload || LedgerService.DownloadLocked(c)) return StatusCode(403);
        if (FirstViewIn10Min("pl:" + Ip + ":" + l.Id))
            await _act.LogAsync(ActivityCat.File, $"3B önizleme açıldı: {LinkPreviewService.Label(l)} → {RecTxt(r)} (sipariş linki)", c.Id, who: ActivityWho.Customer, user: Who);
        return Json(p);
    }

    // GET /s/m/{imza} — e-postadaki 7 gün geçerli dosya linki
    [HttpGet("s/m/{sig}")]
    public async Task<IActionResult> Mail(string sig)
    {
        var id = _files.VerifyMail(sig);
        if (id == null) return await MailErrAsync("Bu linkin süresi dolmuş ya da link geçersiz. Dosyayı müşteri sayfanızdan indirebilir ya da yeni link isteyebilirsiniz.", "Süresi dolmuş / geçersiz e-posta dosya linki açılmaya çalışıldı", null);
        // Sipariş çöp kutusundaysa query filter nedeniyle OrderRecord gelmez
        var f = await _db.OrderFiles.Include(x => x.OrderRecord).FirstOrDefaultAsync(x => x.Id == id);
        if (f?.OrderRecord == null || f.OrderRecord.IsDebt) return await MailErrAsync("Bu dosya artık bulunmuyor. Bilgi için işletmeyle iletişime geçin.", null, null);
        var r = f.OrderRecord;
        var c = await _ledger.LoadCustomerAsync(r.CustomerId);
        if (c == null) return await MailErrAsync("Bu dosya artık bulunmuyor. Bilgi için işletmeyle iletişime geçin.", null, null);
        if (!c.PortalDownload)
            return await MailErrAsync("Dosya indirme izniniz yok. Bilgi için işletmeyle iletişime geçin.", $"E-postadaki linkten dosya indirmek istedi, indirme izni olmadığı için engellendi · {f.FileName}", c.Id);
        if (LedgerService.DownloadLocked(c))
            return await MailErrAsync(PortalController.LockedMsg, $"E-postadaki linkten dosya indirmek istedi, bakiye limiti aşıldığı için engellendi · {f.FileName}", c.Id);
        var res = _files.Open(f, attachment: true);
        if (res == null) return await MailErrAsync("Dosya bulunamadı. Lütfen işletmeyle iletişime geçin.", null, null);
        f.CustomerSeenAt ??= DateTime.UtcNow;
        await _act.LogAsync(ActivityCat.File, $"Dosyayı indirdi · {RecTxt(r)} · {f.FileName} (e-postadaki linkten)", c.Id, who: ActivityWho.Customer, user: c.Name);
        return res;
    }

    private async Task<IActionResult> MailErrAsync(string msg, string? log, int? customerId)
    {
        if (log != null) await _act.LogAsync(ActivityCat.File, log, customerId, bad: true, who: customerId != null ? ActivityWho.Customer : ActivityWho.System);
        Response.StatusCode = 403;
        ViewData["Msg"] = msg;
        return await PageAsync(null);
    }
}
