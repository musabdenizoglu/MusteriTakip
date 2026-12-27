using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Models.ViewModels;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Yıl Sonu Raporu ve sene sonu devri: önce rapor görülür, yıl raporun altından kapatılır.
/// (Devri geri alma Admin Paneli → Arşiv ve Yedekleme'dedir: SettingsController.YearEndUndo.)</summary>
public class YearEndController : Controller
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;
    private readonly ReportService _rep;
    private readonly BackupService _backup;
    private readonly BackupMailService _bkMail;
    private readonly CodeService _codes;
    private readonly ActivityService _act;
    private readonly IWebHostEnvironment _env;

    public YearEndController(AppDbContext db, SettingsService settings, ReportService rep, BackupService backup,
        BackupMailService bkMail, CodeService codes, ActivityService act, IWebHostEnvironment env)
    {
        _db = db; _settings = settings; _rep = rep; _backup = backup; _bkMail = bkMail; _codes = codes; _act = act; _env = env;
    }

    /// <param name="year">Boşsa kapatılacak yıl.</param>
    /// <param name="live">Kapanmış yılda saklanan rapor yerine bugünkü kayıtlardan hesaplanan rapor.</param>
    public async Task<IActionResult> Index(int? year, bool live = false) => View(await PageAsync(year, live));

    /// <summary>Yalnız raporun gövdesi (yearend.js; yıl değişince ve yıl kapatılınca sayfa yenilenmeden tazelenir).</summary>
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Body(int? year, bool live = false) => PartialView("_Body", await PageAsync(year, live));

    async Task<YearEndPageVm> PageAsync(int? year, bool live)
    {
        var s = await _settings.GetAsync();
        var d = await _rep.DataAsync();
        var devir = PeriodService.DevirYear();
        var years = d.Years.Append(devir).Where(y => y <= devir).Distinct().OrderByDescending(y => y).ToList();
        var y = year is { } q && years.Contains(q) ? q : devir;
        var today = Dates.Today;
        var now = YearEndReport.Build(d, y, today);
        var vm = new YearEndPageVm
        {
            R = now, Years = years, DevirYear = devir, ClosedYear = s.ClosedYear,
            DaysLeft = Math.Max(0, new DateOnly(y, 12, 31).DayNumber - today.DayNumber),
            Customers = d.Customers.ToDictionary(c => c.Id, c => c.Name)
        };
        if (!vm.IsClosed) return vm;
        var row = await _db.YearReports.AsNoTracking().FirstOrDefaultAsync(r => r.Year == y);
        if (row != null && YearEndReport.FromJson(row.Json) is { } saved)
        {
            vm.Changed = YearEndReport.Differs(saved, now);
            if (!live) { vm.R = saved; vm.Saved = true; }
        }
        return vm;
    }

    /// <summary>
    /// Sene sonu devri: yıl kapatılır. Müşteri sayfalarında sipariş ve hareket tabloları, kasa hareketleri ve giderler yeni yıla
    /// sıfırlanır; kalan bakiyeler "2026 yılı Dolar ($) / Altın (gr) borcu devri" satırı olarak görünür (hesaplanır, kayıt silinmez).
    /// Raporun o anki hali saklanır. Otomatik yedek alınır (müşteri şifresi, giriş bilgileri ve izinleri olmadan):
    /// arşiv klasörüne kaydedilir ve e-postayla gönderilir. Yedek alınamazsa devir yapılmaz.
    /// </summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Close(int year)
    {
        var s = await _settings.GetAsync();
        if (year != PeriodService.DevirYear()) return BadRequest($"{year} yılı şu anda kapatılamaz. Sayfayı yenileyip tekrar deneyin.");
        if (s.ClosedYear >= year) return BadRequest($"{s.ClosedYear} yılının devri zaten yapılmış.");
        var prev = s.ClosedYear; var prevPrev = s.PrevClosedYear;
        string name;
        byte[] json;
        YearReport? row = null;
        try
        {
            // Her müşterinin son model numaraları saklanır. Devir kodları etkilemez: numaranın yılı siparişin tarihinden gelir
            await _codes.BackfillCountersAsync();
            var report = YearEndReport.Build(await _rep.DataAsync(), year, Dates.Today);
            row = await _db.YearReports.FirstOrDefaultAsync(r => r.Year == year);
            if (row == null) _db.YearReports.Add(row = new YearReport { Year = year });
            row.Json = YearEndReport.ToJson(report);
            row.CreatedAt = report.CreatedAt;
            s.PrevClosedYear = prev;
            s.ClosedYear = year;
            await _db.SaveChangesAsync();
            // Otomatik yedek (resimsiz; giriş bilgileri ve izinler hariç). Yedekte kapatılan yıl ve rapor da yazılıdır.
            json = await _backup.ExportAsync(includeImages: false, includePortal: false);
            name = $"musteri-takip-sene-sonu-devri-{year}_{DateTime.Now:yyyyMMdd-HHmmss}.json";
            await BackupService.SaveToDirAsync(Path.Combine(_env.ContentRootPath, "App_Data", "Arsiv"), name, json);
        }
        catch (Exception ex)
        {
            // Yedek alınamadıysa devir yapılmaz
            _db.ChangeTracker.Clear();
            await _db.YearReports.Where(r => r.Year == year).ExecuteDeleteAsync();
            var s2 = await _settings.GetAsync();
            s2.ClosedYear = prev; s2.PrevClosedYear = prevPrev;
            await _db.SaveChangesAsync();
            var inner = ex; while (inner.InnerException != null) inner = inner.InnerException;
            return StatusCode(500, "Yıl kapatılamadı (yedek alınamadı); hiçbir şey değişmedi. " + inner.Message);
        }
        var (_, mailMsg) = await _bkMail.SendFileAsync($"{year} sene sonu devri yedeği", name, json,
            $"{year} yılı kapatıldı. Bu dosya devir anındaki tam yedektir (resimsiz). Geri yüklemek için zip'i açıp içindeki .json dosyasını Admin Paneli → Arşiv ve Yedekleme → Yedeği yükle ile seçin.");
        await _act.LogAsync(ActivityCat.Other, $"Sene sonu devri yapıldı: {year} yılı kapatıldı, yedek: {name}");
        return Json(new { msg = $"{year} yılı kapatıldı, {year + 1} başladı. Kalan bakiyeler devir satırı olarak yeni yıla geçti. Yedek arşiv klasörüne kaydedildi ({name}). {mailMsg}" });
    }
}
