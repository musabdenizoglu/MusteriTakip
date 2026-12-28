using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Yedek al / yedeği yükle (HTML sürümünün yedek dosyalarıyla uyumlu).</summary>
public class BackupController : Controller
{
    private readonly BackupService _backup;
    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _env;
    public BackupController(BackupService backup, AppDbContext db, IWebHostEnvironment env) { _backup = backup; _db = db; _env = env; }

    /// <summary>Son alınan yedeğin kopyası (HTML: IndexedDB'deki "lastBackup") — "Yedeği yükle → Bu yedeği yükle" için.</summary>
    string LastDir => Path.Combine(_env.ContentRootPath, "App_Data", "SonYedek");
    string LastMeta => Path.Combine(LastDir, "son-yedek.meta.json");
    record LastBackup(long At, string FileName, int NC, int NE);

    public IActionResult Index() => View();

    /// <param name="auto">Otomatik yedek (Ayarlar → Yedekleme → Sıklık): dosya adında "OTOMATIK" yazar.</param>
    public async Task<IActionResult> Export(bool images = true, bool auto = false)
    {
        var bytes = await _backup.ExportAsync(images);
        // HTML: backupFilename — "musteri-takip-yedek 05-10-2026 saat 06.20.19.json"
        var name = SettingsController.StampName(auto ? "musteri-takip-OTOMATIK-yedek" : "musteri-takip-yedek", "json");
        try { await SaveLastAsync(bytes, name); } catch { /* kopya saklanamasa da yedek iner */ }
        return File(bytes, "application/json", name);
    }

    async Task SaveLastAsync(byte[] bytes, string name)
    {
        Directory.CreateDirectory(LastDir);
        foreach (var f in Directory.GetFiles(LastDir, "*.json")) System.IO.File.Delete(f);
        await System.IO.File.WriteAllBytesAsync(Path.Combine(LastDir, "son-yedek.data"), bytes);
        var meta = new LastBackup(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), name, await _db.Customers.CountAsync(), await _db.Expenses.CountAsync());
        await System.IO.File.WriteAllTextAsync(LastMeta, JsonSerializer.Serialize(meta));
    }

    /// <summary>Üst çubuktaki "Yedek" bilgisi: programda alınan son yedek (hangi tarayıcıdan olursa olsun) ya da son e-posta yedeği, ms; yoksa 0.</summary>
    public static long LastBackupMs(string contentRoot, DateTime? mailOkAtUtc)
    {
        long at = 0;
        try
        {
            var f = Path.Combine(contentRoot, "App_Data", "SonYedek", "son-yedek.meta.json");
            if (System.IO.File.Exists(f)) at = JsonSerializer.Deserialize<LastBackup>(System.IO.File.ReadAllText(f))?.At ?? 0;
        }
        catch { /* okunamazsa yalnız e-posta yedeğine bakılır */ }
        if (mailOkAtUtc is { } m) at = Math.Max(at, new DateTimeOffset(DateTime.SpecifyKind(m, DateTimeKind.Utc)).ToUnixTimeMilliseconds());
        return at;
    }

    LastBackup? ReadLast()
    {
        try
        {
            if (!System.IO.File.Exists(LastMeta) || !System.IO.File.Exists(Path.Combine(LastDir, "son-yedek.data"))) return null;
            return JsonSerializer.Deserialize<LastBackup>(System.IO.File.ReadAllText(LastMeta));
        }
        catch { return null; }
    }

    /// <summary>"Yedeği yükle" penceresi: en son alınan yedeğin bilgisi.</summary>
    [HttpGet]
    public IActionResult LastInfo()
    {
        var l = ReadLast();
        return Json(l == null ? new { has = false, at = 0L, name = "", nC = 0, nE = 0 } : new { has = true, at = l.At, name = l.FileName, nC = l.NC, nE = l.NE });
    }

    /// <summary>"Bu yedeği yükle": son alınan yedek, mevcut kayıtların yerine yüklenir.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RestoreLast(string? returnUrl)
    {
        if (ReadLast() == null) { TempData["Error"] = "Son yedek okunamadı. Lütfen dosyadan yükleyin."; return Back(returnUrl); }
        try
        {
            await using var s = System.IO.File.OpenRead(Path.Combine(LastDir, "son-yedek.data"));
            var r = await _backup.ImportHtmlBackupAsync(s, true);
            TempData["Ok"] = Done(r);
        }
        catch (Exception ex) { TempData["Error"] = "Yedek yüklenemedi: " + Inner(ex); }
        return Back(returnUrl);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(512L * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 512L * 1024 * 1024)]
    public async Task<IActionResult> Import(IFormFile? file, bool replaceAll = false, string? returnUrl = null)
    {
        if (file == null || file.Length == 0)
        {
            TempData["Error"] = "Lütfen bir yedek dosyası (.json) seçin.";
            return Back(returnUrl);
        }
        try
        {
            await using var s = file.OpenReadStream();
            var r = await _backup.ImportHtmlBackupAsync(s, replaceAll);
            TempData["Ok"] = Done(r);
        }
        catch (Exception ex)
        {
            // EF Core'un genel "See the inner exception" mesajı yerine asıl nedeni göster
            TempData["Error"] = "Yedek yüklenemedi: " + Inner(ex);
        }
        return Back(returnUrl);
    }

    static string Done(ImportResult r) =>
        $"Yedek yüklendi: {r.Customers} müşteri, {r.Records} sipariş/borç, {r.Payments} ödeme, {r.Expenses} gider, {r.Images} fotoğraf" +
        (r.Users > 0 ? $", {r.Users} kullanıcı" : "") + ".";

    static string Inner(Exception ex) { while (ex.InnerException != null) ex = ex.InnerException; return ex.Message; }

    /// <param name="returnUrl">Ayarlar → Yedekleme'den yüklenince oraya dönülür.</param>
    IActionResult Back(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction(nameof(Index));
}
