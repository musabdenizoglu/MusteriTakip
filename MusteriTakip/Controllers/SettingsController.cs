using System.Globalization;
using System.Security.Claims;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Models.ViewModels;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>
/// Ayarlar sayfası — musteritakip.html'deki #panelAyarlar'ın karşılığı:
/// Genel Ayarlar · Arşiv ve Yedekleme · Tema · Güvenlik · Çöp Kutusu · Kısayol Ata · Verileri Sıfırla.
/// Tema, yazı boyutu, kısayollar, otomatik yedek ve otomatik kilit HTML'deki gibi tarayıcıda (localStorage) tutulur.
/// </summary>
public class SettingsController : Controller
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;
    private readonly TrashService _trash;
    private readonly BackupService _backup;
    private readonly ImageService _img;
    private readonly LedgerService _ledger;
    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _cfg;
    private readonly BackupMailService _bkMail;
    private readonly CodeService _codes;
    private readonly ActivityService _act;
    private readonly OrderFileService _files;
    private readonly IPasswordHasher<AppUser> _hasher = new PasswordHasher<AppUser>();

    public SettingsController(AppDbContext db, SettingsService settings, TrashService trash, BackupService backup,
        ImageService img, LedgerService ledger, IWebHostEnvironment env, IConfiguration cfg, BackupMailService bkMail,
        CodeService codes, ActivityService act, OrderFileService files)
    {
        _db = db; _settings = settings; _trash = trash; _backup = backup; _img = img; _ledger = ledger; _env = env; _cfg = cfg; _bkMail = bkMail;
        _codes = codes; _act = act; _files = files;
    }

    string ArchiveDir => Path.Combine(_env.ContentRootPath, "App_Data", "Arsiv");

    public async Task<IActionResult> Index()
    {
        var s = await _settings.GetAsync();
        var trash = await _trash.ListAsync();
        var (imgN, imgB) = ImageStats(await ImagePathsAsync());
        var recCount = await _db.OrderRecords.CountAsync();
        var payCount = await _db.Payments.CountAsync();
        var expCount = await _db.Expenses.CountAsync();
        return View(new SettingsVm
        {
            MumGrFiyat = s.MumGrFiyat,
            GumusGrFiyat = s.GumusGrFiyat,
            AltinFirePayi = s.AltinFirePayi,
            ShopName = s.ShopName,
            WatermarkBrand = s.WatermarkBrand,
            Tags = await _db.ExpenseTags.OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(),
            CustomerCount = await _db.Customers.CountAsync(),
            RecordCount = recCount,
            PaymentCount = payCount,
            ExpenseCount = expCount,
            TotalData = FmtBytes(await DbSizeAsync() + imgB),
            ImageText = $"{imgN} adet · {FmtBytes(imgB)}",
            EntryCount = recCount + payCount + expCount,
            Trash = trash,
            ArchiveYears = await _backup.ArchiveYearsAsync(),
            ClosedYear = s.ClosedYear,
            DevirYear = PeriodService.DevirYear(),
            BackupMailTo = s.BackupMailTo,
            BackupMailAuto = s.BackupMailAuto,
            BackupMailTime = BackupMailService.ParseTime(s.BackupMailTime).ToString("HH:mm", CultureInfo.InvariantCulture),
            MailConfigured = _bkMail.MailConfigured,
            BackupMailStatus = BackupMailStatus(s),
            BackupMailFailed = StaleError(s) == false
        });
    }

    // ======================= E-POSTA YEDEĞİ =======================

    static string When(DateTime utc)
    {
        var d = DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
        var diff = (d.Date - DateTime.Today).Days;
        var hm = d.ToString("HH:mm", CultureInfo.InvariantCulture);
        return diff switch { 0 => "bugün " + hm, -1 => "dün " + hm, 1 => "yarın " + hm, _ => d.ToString("dd.MM.yyyy ", CultureInfo.InvariantCulture) + hm };
    }

    /// <summary>Son hata gösterilmeli mi? null: hata yok; true: "ayarlar yapılmamış" hatası ama ayarlar artık yapılmış (eski, gösterilmez).</summary>
    bool? StaleError(AppSetting s) =>
        s.BackupMailError == null ? null
        : s.BackupMailError.EndsWith(BackupMailService.NotConfiguredText) && _bkMail.MailConfigured;

    string BackupMailStatus(AppSetting s)
    {
        var parts = new List<string> { s.BackupMailOkAt is { } ok ? "Son e-posta yedeği: " + When(ok) + " ✓" : "Henüz e-postayla yedek gönderilmedi" };
        if (StaleError(s) == false && s.BackupMailTryAt is { } tr) parts.Add($"Son deneme ({When(tr)}) başarısız: {s.BackupMailError}");
        if (s.BackupMailAuto && BackupMailService.ValidAddress(s.BackupMailTo))
        {
            var t = BackupMailService.ParseTime(s.BackupMailTime).ToTimeSpan();
            var next = DateTime.Today + t;
            if (BackupMailService.DueSlot(s, DateTime.Now, DateTime.UtcNow) != null) parts.Add("Sonraki otomatik gönderim: birkaç dakika içinde");
            else
            {
                if (next <= DateTime.Now || s.BackupMailOkAt >= next.ToUniversalTime()) next = next.AddDays(1);
                parts.Add("Sonraki otomatik gönderim: " + When(next.ToUniversalTime()));
            }
        }
        return string.Join(" · ", parts);
    }

    /// <summary>Formdaki adres / otomatik / saat değerlerini kaydeder; geçersizse hata metni döner.</summary>
    async Task<string?> ApplyBackupMailAsync(string? to, bool auto, string? time)
    {
        to = to?.Trim();
        if (string.IsNullOrEmpty(to)) to = null;
        if (to != null && !BackupMailService.ValidAddress(to)) return "Geçerli bir e-posta adresi girin.";
        if (auto && to == null) return "Otomatik gönderim için bir e-posta adresi girin.";
        var s = await _settings.GetAsync();
        // Yeni açıldıysa sayaç şimdiden başlasın: geçmiş saat için hemen gönderilmesin
        if (auto && !s.BackupMailAuto) s.BackupMailSince = DateTime.UtcNow;
        s.BackupMailTo = to;
        s.BackupMailAuto = auto;
        s.BackupMailTime = BackupMailService.ParseTime(time).ToString("HH:mm", CultureInfo.InvariantCulture);
        await _db.SaveChangesAsync();
        return null;
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveBackupMail(string? to, bool auto, string? time)
    {
        var err = await ApplyBackupMailAsync(to, auto, time);
        return await BackupMailResult(err == null, err ?? (auto
            ? "E-posta yedeği ayarlandı: her gün " + BackupMailService.ParseTime(time).ToString("HH:mm", CultureInfo.InvariantCulture) + "'de gönderilecek."
            : "E-posta yedeği ayarları kaydedildi."));
    }

    /// <summary>"Şimdi gönder": formdaki ayarlar kaydedilir, yedek hemen gönderilir.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SendBackupMail(string? to, bool auto, string? time)
    {
        var err = await ApplyBackupMailAsync(to, auto, time);
        if (err != null) return await BackupMailResult(false, err);
        var (ok, message) = await _bkMail.SendAsync(auto: false);
        return await BackupMailResult(ok, message);
    }

    /// <summary>Sayfa arka planda gönderdiyse (site.js) JSON döner: sayfa yenilenmeden balon ve durum satırı güncellenir.
    /// JS yoksa eskisi gibi Ayarlar'a dönülür.</summary>
    async Task<IActionResult> BackupMailResult(bool ok, string message)
    {
        if (Request.Headers.XRequestedWith == "XMLHttpRequest")
        {
            var s = await _settings.GetAsync();
            return Json(new { ok, message, status = BackupMailStatus(s), failed = StaleError(s) == false });
        }
        TempData[ok ? "Ok" : "Error"] = message;
        return Back("store");
    }

    // ======================= GENEL AYARLAR =======================

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SavePrices(decimal? mumGrFiyat, decimal? gumusGrFiyat, decimal? altinFirePayi)
    {
        var s = await _settings.GetAsync();
        s.MumGrFiyat = mumGrFiyat;
        s.GumusGrFiyat = gumusGrFiyat;
        // Fire payı tam sayı milyemdir (0–999); eksi ya da çok büyük değer kaydedilmez
        s.AltinFirePayi = altinFirePayi is { } f && f >= 0 && f < 1000 ? Math.Round(f, 0) : null;
        await _db.SaveChangesAsync();
        TempData["Ok"] = "Fiyatlar ve işçilikler kaydedildi.";
        return Back("prices");
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveShop(string? shopName, string? watermarkBrand)
    {
        var s = await _settings.GetAsync();
        shopName = shopName?.Trim();
        watermarkBrand = watermarkBrand?.Trim();
        s.ShopName = string.IsNullOrEmpty(shopName) ? null : shopName[..Math.Min(60, shopName.Length)];
        s.WatermarkBrand = string.IsNullOrEmpty(watermarkBrand) ? "ARTE DESIGN" : watermarkBrand[..Math.Min(40, watermarkBrand.Length)];
        await _db.SaveChangesAsync();
        TempData["Ok"] = "İşyeri adı kaydedildi.";
        return Back("shop");
    }

    static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    static string TagKey(string s) => s.Trim().ToLower(Tr);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddTag(string? name)
    {
        name = (name ?? "").Trim();
        if (name.Length > 60) name = name[..60].TrimEnd();
        if (name == "") return Back("tags");
        var tags = await _db.ExpenseTags.ToListAsync();
        // Büyük/küçük harf farkı Türkçe kurala göre yok sayılır (HTML: toLocaleLowerCase('tr-TR'))
        if (tags.Any(t => TagKey(t.Name) == TagKey(name))) TempData["Error"] = $"\"{name}\" etiketi zaten var.";
        else
        {
            _db.ExpenseTags.Add(new ExpenseTag { Name = name, SortOrder = tags.Count + 1 });
            await _db.SaveChangesAsync();
            TempData["Ok"] = $"\"{name}\" gider etiketi eklendi.";
        }
        return Back("tags");
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteTag(int id)
    {
        var t = await _db.ExpenseTags.FindAsync(id);
        if (t != null)
        {
            // Giderlerde etiket adı TagName olarak kalır
            _db.ExpenseTags.Remove(t);
            await _db.SaveChangesAsync();
            TempData["Ok"] = $"\"{t.Name}\" etiketi silindi. Bu etiketle kayıtlı giderler etiketlerini korur.";
            TempData["Del"] = "1";   // silme bildirimi: kırmızı balon
        }
        return Back("tags");
    }

    // ======================= DEPOLAMA: RESİMLERİ KÜÇÜLT =======================

    record ImgRef(string T, int Id, string Path, bool Profile);

    async Task<List<ImgRef>> ImagePathsAsync()
    {
        var list = new List<ImgRef>();
        list.AddRange((await _db.Customers.IgnoreQueryFilters().Where(c => c.ImagePath != null).Select(c => new { c.Id, c.ImagePath }).ToListAsync())
            .Select(c => new ImgRef("c", c.Id, c.ImagePath!, true)));
        list.AddRange((await _db.OrderRecords.IgnoreQueryFilters().Where(r => r.ImagePath != null).Select(r => new { r.Id, r.ImagePath }).ToListAsync())
            .Select(r => new ImgRef("r", r.Id, r.ImagePath!, false)));
        return list;
    }

    string? FullPath(string path) =>
        path.StartsWith("/uploads/") ? Path.Combine(_env.WebRootPath, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)) : null;

    (int n, long bytes) ImageStats(List<ImgRef> refs)
    {
        int n = 0; long b = 0;
        foreach (var r in refs)
        {
            var f = FullPath(r.Path);
            if (f == null || !System.IO.File.Exists(f)) continue;
            n++; b += new FileInfo(f).Length;
        }
        return (n, b);
    }

    /// <summary>Küçültülecek resimlerin listesi (tarayıcı her birini sıkıştırıp ReplaceImage ile geri gönderir).</summary>
    [HttpGet]
    public async Task<IActionResult> Images()
    {
        var outList = new List<object>();
        foreach (var r in await ImagePathsAsync())
        {
            var f = FullPath(r.Path);
            if (f == null || !System.IO.File.Exists(f)) continue;
            outList.Add(new { t = r.T, id = r.Id, src = r.Path, size = new FileInfo(f).Length, profile = r.Profile });
        }
        return Json(outList);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(64L * 1024 * 1024)]
    public async Task<IActionResult> ReplaceImage(string t, int id, string data)
    {
        string? old;
        if (t == "c")
        {
            var c = await _db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id);
            if (c == null) return NotFound();
            old = c.ImagePath;
            var np = await _img.SaveDataUrlAsync(data, "customers");
            if (np == null) return BadRequest();
            c.ImagePath = np;
        }
        else
        {
            var r = await _db.OrderRecords.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id);
            if (r == null) return NotFound();
            old = r.ImagePath;
            var np = await _img.SaveDataUrlAsync(data, "orders");
            if (np == null) return BadRequest();
            r.ImagePath = np;
        }
        await _db.SaveChangesAsync();
        _img.Delete(old);
        return Json(new { ok = true });
    }

    async Task<long> DbSizeAsync()
    {
        try
        {
            if (_db.Database.IsSqlServer())
                return await _db.Database.SqlQueryRaw<long>("SELECT CAST(ISNULL(SUM(CAST(size AS bigint)), 0) * 8192 AS bigint) AS [Value] FROM sys.database_files WHERE type = 0").SingleAsync();
            var cs = _cfg.GetConnectionString("Sqlite") ?? "";
            var file = cs.Split(';').Select(x => x.Split('=', 2)).FirstOrDefault(x => x.Length == 2 && x[0].Trim().Equals("Data Source", StringComparison.OrdinalIgnoreCase))?[1].Trim();
            if (file != null)
            {
                var full = Path.IsPathRooted(file) ? file : Path.Combine(_env.ContentRootPath, file);
                if (System.IO.File.Exists(full)) return new FileInfo(full).Length;
            }
        }
        catch { /* boyut bilinmiyorsa yalnızca resimler sayılır */ }
        return 0;
    }

    static string FmtBytes(long n) =>
        n <= 0 ? "0 KB" : n >= 1048576 ? (n / 1048576d).ToString("0.#", Tr) + " MB" : Math.Max(1, (int)Math.Round(n / 1024d)) + " KB";

    // ======================= ARŞİV =======================

    /// <summary>
    /// Yılı arşivle: yılın kayıtları arşiv dosyasına yazılır, sunucudaki arşiv klasörüne kaydedilir, yedek adresine e-postayla
    /// gönderilir ve indirilir. Hiçbir kayıt silinmez; tablolar sıfırlanmaz (bunu "Sene sonu devri" yapar).
    /// </summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Archive(int year)
    {
        if (year <= 1900 || year > Dates.Today.Year) { TempData["Error"] = "Arşivlenecek yılı seçin."; return Back("store"); }
        try
        {
            await _codes.BackfillCountersAsync();
            var (json, r, p, e, path) = await _backup.ArchiveYearAsync(year, ArchiveDir);
            var name = Path.GetFileName(path);
            var (_, mailMsg) = await _bkMail.SendFileAsync($"{year} yılı arşivi", name, json,
                $"{year} yılına ait {r} sipariş/borç, {p} ödeme ve {e} gider arşiv dosyasındadır. Geri yüklemek için: Admin Paneli → Arşiv ve Yedekleme → Arşivi geri yükle.");
            await _act.LogAsync(ActivityCat.File, $"{year} yılı arşivlendi ({r} sipariş/borç, {p} ödeme, {e} gider): {name}");
            // Dosyayı sayfa (fetch ile) indirir, sonra Ayarlar yenilenir ve bu mesaj görünür
            TempData["Ok"] = $"{year} arşivlendi: dosya indirildi ve arşiv klasörüne kaydedildi ({name}). {mailMsg} Hiçbir kayıt silinmedi.";
            TempData["OpenCard"] = "store";
            return File(json, "application/json", $"musteri-takip-arsiv-{year}.json");
        }
        catch (Exception ex)
        {
            var inner = ex; while (inner.InnerException != null) inner = inner.InnerException;
            return StatusCode(500, "Arşivlenemedi. " + inner.Message);
        }
    }

    /// <summary>Sene sonu devri onay penceresi için bilgi: kapatılacak yıl, kayıt sayıları, devredecek müşteri sayısı.</summary>
    [HttpGet]
    public async Task<IActionResult> YearEndInfo()
    {
        var s = await _settings.GetAsync();
        var year = PeriodService.DevirYear();
        var end = new DateOnly(year, 12, 31);
        var cs = await _ledger.LoadCustomersAsync();
        int debtors = 0, creditors = 0;
        foreach (var c in cs)
        {
            var usd = c.Records.Where(r => r.Date <= end).Sum(r => r.Price ?? 0m) - c.Payments.Where(p => p.Date <= end).Sum(LedgerService.PayUsd);
            var gold = c.Records.Where(r => r.Date <= end).Sum(LedgerService.RecGoldOut) - c.Payments.Where(p => p.Date <= end).Sum(LedgerService.GoldPaid);
            if (usd > 0.004m || gold > 0.0004m) debtors++;
            else if (usd < -0.004m || gold < -0.0004m) creditors++;
        }
        var later = cs.Sum(c => c.Records.Count(r => r.Date > end) + c.Payments.Count(p => p.Date > end));
        return Json(new { year, closed = s.ClosedYear, done = s.ClosedYear >= year, debtors, creditors, later });
    }

    /// <summary>
    /// Sene sonu devri: yıl kapatılır. Müşteri sayfalarında sipariş ve hareket tabloları, kasa hareketleri ve giderler yeni yıla
    /// sıfırlanır; kalan bakiyeler "2026 yılı Dolar ($) / Altın (gr) borcu devri" satırı olarak görünür (hesaplanır, kayıt silinmez).
    /// Önce otomatik yedek alınır (müşteri şifresi, giriş bilgileri ve izinleri olmadan): arşiv klasörüne kaydedilir ve e-postayla gönderilir.
    /// </summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> YearEnd()
    {
        var s = await _settings.GetAsync();
        var year = PeriodService.DevirYear();
        if (s.ClosedYear >= year) { TempData["Error"] = $"{s.ClosedYear} yılının devri zaten yapılmış."; return Back("store"); }
        var prev = s.ClosedYear;
        string name;
        byte[] json;
        try
        {
            // Her müşterinin son model numaraları saklanır. Devir kodları etkilemez: numaranın yılı siparişin tarihinden gelir
            await _codes.BackfillCountersAsync();
            s.PrevClosedYear = prev;
            s.ClosedYear = year;
            await _db.SaveChangesAsync();
            // Otomatik yedek (resimsiz; giriş bilgileri ve izinler hariç). Yedekte kapatılan yıl da yazılıdır.
            json = await _backup.ExportAsync(includeImages: false, includePortal: false);
            name = $"musteri-takip-sene-sonu-devri-{year}_{DateTime.Now:yyyyMMdd-HHmmss}.json";
            await BackupService.SaveToDirAsync(ArchiveDir, name, json);
        }
        catch (Exception ex)
        {
            // Yedek alınamadıysa devir yapılmaz
            s.ClosedYear = prev;
            s.PrevClosedYear = null;
            await _db.SaveChangesAsync();
            var inner = ex; while (inner.InnerException != null) inner = inner.InnerException;
            TempData["Error"] = "Sene sonu devri yapılamadı (yedek alınamadı); hiçbir şey değişmedi. " + inner.Message;
            return Back("store");
        }
        var (_, mailMsg) = await _bkMail.SendFileAsync($"{year} sene sonu devri yedeği", name, json,
            $"{year} yılı kapatıldı. Bu dosya devir anındaki tam yedektir (resimsiz). Geri yüklemek için zip'i açıp içindeki .json dosyasını Admin Paneli → Arşiv ve Yedekleme → Yedeği yükle ile seçin.");
        await _act.LogAsync(ActivityCat.Other, $"Sene sonu devri yapıldı: {year} yılı kapatıldı, yedek: {name}");
        TempData["Ok"] = $"{year} sene sonu devri yapıldı. Tablolar {year + 1} için sıfırlandı; kalan bakiyeler devir satırı olarak listelenir. " +
                         $"Yedek arşiv klasörüne kaydedildi ({name}). {mailMsg}";
        return Back("store");
    }

    /// <summary>Son sene sonu devrini geri alır: kapatılan yıl yeniden açık döneme katılır (hiçbir kayıt değişmez).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> YearEndUndo()
    {
        var s = await _settings.GetAsync();
        if (s.ClosedYear is not { } cy) { TempData["Error"] = "Geri alınacak sene sonu devri yok."; return Back("store"); }
        // Devirden önce kapalı olan yıl varsa ona dönülür (yoksa hiçbir yıl kapalı kalmaz)
        s.ClosedYear = s.PrevClosedYear < cy ? s.PrevClosedYear : null;
        s.PrevClosedYear = null;
        await _db.SaveChangesAsync();
        await _act.LogAsync(ActivityCat.Other, $"Sene sonu devri geri alındı: {cy} yılı yeniden açıldı");
        TempData["Ok"] = $"{cy} sene sonu devri geri alındı; {cy} kayıtları yeniden açık dönemde görünür." +
                         (s.ClosedYear != null ? $" ({s.ClosedYear} yılı kapalı kalmaya devam ediyor.)" : "");
        return Back("store");
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(512L * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 512L * 1024 * 1024)]
    public async Task<IActionResult> ArchiveRestore(IFormFile? file)
    {
        if (file == null || file.Length == 0) { TempData["Error"] = "Lütfen bir arşiv dosyası (.json) seçin."; return Back("store"); }
        try
        {
            await using var s = file.OpenReadStream();
            var (r, p, e, y) = await _backup.MergeArchiveAsync(s);
            TempData["Ok"] = $"{y} arşivi geri yüklendi: {r} sipariş, {p} ödeme, {e} gider.";
        }
        catch (Exception ex)
        {
            var inner = ex; while (inner.InnerException != null) inner = inner.InnerException;
            TempData["Error"] = ex is InvalidDataException || ex is System.Text.Json.JsonException
                ? "Bu dosya bir Müşteri Takip arşivi değil. Yıl arşivi olarak kaydedilmiş dosyayı seçin."
                : "Arşiv geri yüklenemedi: " + inner.Message;
        }
        return Back("store");
    }

    /// <summary>Arşiv onay mesajı için sayılar (HTML: archBtn → showConfirm).</summary>
    [HttpGet]
    public async Task<IActionResult> ArchiveInfo(int year)
    {
        var (r, p, e) = await _backup.ArchiveCountsAsync(year);
        return Json(new { recs = r, pays = p, exps = e });
    }

    // ======================= EXCEL'E AKTAR =======================

    record Col(string H, char T, double W, bool Sum = false);   // T: s=metin, d=tarih, u=2 ondalık, g=3 ondalık, n=tam sayı

    public async Task<IActionResult> Excel()
    {
        var cs = await _ledger.LoadCustomersAsync();
        var ex = await _ledger.LoadExpensesAsync();
        using var wb = new XLWorkbook();

        // 1) Genel kasa
        var kasa = LedgerService.Movements(cs, ex).OrderByDescending(m => m.Date).ThenByDescending(m => m.CreatedAt).Select(m => new object?[]
        {
            m.Date, m.TypeText, m.CustomerName,
            m.Type == MovementType.Expense ? string.Join(" · ", new[] { m.Exp?.TagName, m.Exp?.Note }.Where(x => !string.IsNullOrWhiteSpace(x))) : m.Description,
            m.Type is MovementType.Order or MovementType.Debt ? (decimal?)m.AmountUsd : null,
            m.Type == MovementType.Payment ? (decimal?)m.AmountUsd : null,
            m.Type == MovementType.Expense && !m.MissingRate ? (decimal?)m.AmountUsd : null,
            m.Type == MovementType.Expense ? m.AmountTl : null,
            m.Gold != 0 ? (decimal?)m.Gold : null
        }).ToList();
        Sheet(wb, "Genel Kasa", new[] { new Col("Tarih", 'd', 12), new Col("Tür", 's', 9), new Col("Müşteri / Gider", 's', 24), new Col("Açıklama", 's', 34), new Col("Borç ($)", 'u', 12, true), new Col("Ödeme ($)", 'u', 12, true), new Col("Gider ($)", 'u', 12, true), new Col("Gider (₺)", 'u', 13, true), new Col("Altın (gr)", 'g', 11, true) }, kasa);

        // 2) Girdiler
        var recRows = cs.SelectMany(c => c.Records.Select(r => (c, r))).OrderByDescending(x => x.r.Date).Select(x => new object?[]
        {
            x.c.Name, x.r.Code ?? "", Fmt.KindText(x.r.Kind), x.r.Model, x.r.Date, x.r.MumGram, x.r.MumIscilik, x.r.GumusGram, x.r.GumusUsd,
            x.r.AltinGram, x.r.AltinMilyem, x.r.AltinIscilikMilyem, x.r.AltinSatisMilyem, LedgerService.RecGoldOut(x.r) is var g && g > 0 ? (decimal?)g : null, x.r.AltinIscilik, x.r.Cizim,
            x.r.Price, LedgerService.RecordCost(x.r), LedgerService.RecordProfit(x.r),
            LedgerService.GoldProfit(x.r) is var gp && gp != 0 ? (decimal?)gp : null
        }).ToList();
        Sheet(wb, "Girdiler", new[] { new Col("Müşteri", 's', 22), new Col("Kod", 's', 11), new Col("İşlem türü", 's', 10), new Col("Model", 's', 20), new Col("Tarih", 'd', 12), new Col("Mum gr", 'g', 10), new Col("Mum $", 'u', 10, true), new Col("Gümüş gr", 'g', 10), new Col("Gümüş $", 'u', 10, true), new Col("Altın gr", 'u', 10), new Col("Gerçek milyem", 'n', 9), new Col("İşçilik payı", 'n', 9), new Col("Satış milyemi", 'n', 9), new Col("Altın çıkış gr", 'g', 13, true), new Col("Altın $", 'u', 10, true), new Col("Çizim $", 'u', 10, true), new Col("Fiyat $", 'u', 11, true), new Col("Maliyet $", 'u', 11, true), new Col("Kâr $", 'u', 11, true), new Col("Altın kârı gr", 'g', 12, true) }, recRows);

        // 3) Ödemeler
        var payRows = cs.SelectMany(c => c.Payments.Select(p => (c, p))).OrderByDescending(x => x.p.Date).Select(x => new object?[]
        {
            x.c.Name, x.p.Date, Fmt.KindText(x.p.Kind),
            x.p.Method == "Hurda altın" ? "Hurda altın" : x.p.PayType switch { OdemeTuru.Gram => "Altın (gr)", OdemeTuru.Usd => "Dolar ($)", OdemeTuru.Tl => "TL (₺)", OdemeTuru.Eur => "Euro (€)", _ => x.p.Method },
            x.p.Gram, x.p.Tl, x.p.Rate, x.p.HurdaGr, x.p.HurdaMil, x.p.HurdaHas, x.p.Amount, x.p.Note ?? ""
        }).ToList();
        Sheet(wb, "Ödemeler", new[] { new Col("Müşteri", 's', 24), new Col("Tarih", 'd', 12), new Col("İşlem türü", 's', 10), new Col("Ödeme türü", 's', 14), new Col("Altın gr", 'g', 10, true), new Col("TL (₺)", 'u', 12, true), new Col("Kur", 'g', 9), new Col("Hurda gr", 'u', 10), new Col("Milyem", 'n', 9), new Col("Has gr", 'g', 10), new Col("Tutar ($)", 'u', 12, true), new Col("Açıklama", 's', 28) }, payRows);

        // 4) Giderler
        var expRows = ex.OrderByDescending(e => e.Date).Select(e => new object?[]
        {
            e.Name ?? "", e.TagName ?? "", e.Note ?? "", e.Date, e.Amount, e.Rate, LedgerService.ExpenseUsd(e)
        }).ToList();
        Sheet(wb, "Giderler", new[] { new Col("Gider", 's', 24), new Col("Gider türü", 's', 16), new Col("Açıklama", 's', 28), new Col("Tarih", 'd', 12), new Col("Tutar (₺)", 'u', 13, true), new Col("Dolar kuru", 'g', 11), new Col("Dolar ($)", 'u', 12, true) }, expRows);

        // 5) Müşteriler
        var custRows = cs.OrderBy(c => c.Name, StringComparer.Create(Tr, false)).Select(c =>
        {
            var t = LedgerService.CustomerTotals(c);
            return new object?[] { c.Name, c.Phone ?? "", c.Records.Count, t.Ciro, t.Paid, t.Rest, t.GoldRest };
        }).ToList();
        Sheet(wb, "Müşteriler", new[] { new Col("Ad Soyad", 's', 24), new Col("Telefon", 's', 16), new Col("Girdi sayısı", 'n', 11), new Col("Toplam ciro ($)", 'u', 15, true), new Col("Ödenen ($)", 'u', 13, true), new Col("Kalan ($)", 'u', 13, true), new Col("Kalan altın (gr)", 'g', 15, true) }, custRows);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", StampName("musteri-takip-excel", "xlsx"));
    }

    static void Sheet(XLWorkbook wb, string name, Col[] cols, List<object?[]> rows)
    {
        var ws = wb.Worksheets.Add(name);
        for (int i = 0; i < cols.Length; i++)
        {
            ws.Cell(1, i + 1).Value = cols[i].H;
            ws.Column(i + 1).Width = cols[i].W;
        }
        var head = ws.Range(1, 1, 1, cols.Length);
        head.Style.Font.Bold = true; head.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF0");
        int r = 2;
        foreach (var row in rows)
        {
            for (int i = 0; i < cols.Length && i < row.Length; i++)
            {
                var v = row[i]; var cell = ws.Cell(r, i + 1);
                switch (v)
                {
                    case null: break;
                    case DateOnly d: cell.Value = d.ToDateTime(TimeOnly.MinValue); cell.Style.DateFormat.Format = "dd.mm.yyyy"; break;
                    case decimal m: cell.Value = (double)m; break;
                    case int n: cell.Value = n; break;
                    default: cell.Value = v.ToString(); break;
                }
                if (v is decimal or int)
                    cell.Style.NumberFormat.Format = cols[i].T switch { 'g' => "#,##0.000", 'n' => "0", _ => "#,##0.00" };
            }
            r++;
        }
        if (cols.Any(c => c.Sum))
        {
            ws.Cell(r, 1).Value = "Toplam";
            for (int i = 0; i < cols.Length; i++)
            {
                if (!cols[i].Sum) continue;
                var cell = ws.Cell(r, i + 1);
                cell.FormulaA1 = rows.Count > 0 ? $"SUM({ws.Cell(2, i + 1).Address}:{ws.Cell(r - 1, i + 1).Address})" : "0";
                cell.Style.NumberFormat.Format = cols[i].T == 'g' ? "#,##0.000" : "#,##0.00";
            }
            var tot = ws.Range(r, 1, r, cols.Length);
            tot.Style.Font.Bold = true; tot.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF0");
        }
        ws.SheetView.FreezeRows(1);
    }

    /// <summary>"önek 05-10-2026 saat 06.20.19.uzantı" (HTML: stampName).</summary>
    public static string StampName(string prefix, string ext)
    {
        var d = DateTime.Now;
        return $"{prefix} {d:dd-MM-yyyy} saat {d:HH.mm.ss}.{ext}";
    }

    // ======================= GÜVENLİK =======================

    /// <summary>Otomatik kilit ekranı: şifre doğrulama (HTML: lockForm).
    /// Giriş sayfasıyla aynı sayaç: 3 hatalı denemede hesap kilitlenir, oturum kapanır, giriş sayfasına dönülür.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Unlock(string? password)
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0");
        await LoginGuard.Gate.WaitAsync();
        try
        {
            var user = await _db.Users.FindAsync(id);
            if (user == null) return Json(new { ok = false });
            var wasLocked = LoginGuard.IsLocked(user);
            if (!wasLocked && _hasher.VerifyHashedPassword(user, user.PasswordHash, password ?? "") != PasswordVerificationResult.Failed)
            {
                LoginGuard.Clear(user);
                await _db.SaveChangesAsync();
                return Json(new { ok = true });
            }
            LoginGuard.Fail(user);
            var locked = LoginGuard.IsLocked(user);
            await _act.LogAsync(ActivityCat.Login, "Kilit ekranında hatalı şifre denemesi"
                + (!locked ? "" : wasLocked ? " · hesap kilitli, oturum kapatıldı" : $" · hesap {LoginGuard.LockMinutes} dakika kilitlendi, oturum kapatıldı"),
                bad: true, who: ActivityWho.System, user: user.UserName);
            if (!locked) return Json(new { ok = false, msg = $"Şifre yanlış. {LoginGuard.Left(user)} hakkınız kaldı." });
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            TempData["Error"] = LoginGuard.LockedMessage(user);
            return Json(new { ok = false, login = Url.Action("Login", "Account") });
        }
        finally { LoginGuard.Gate.Release(); }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(string? current, string? next)
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0");
        var user = await _db.Users.FindAsync(id);
        if (user == null) return RedirectToAction("Login", "Account");
        if (_hasher.VerifyHashedPassword(user, user.PasswordHash, current ?? "") == PasswordVerificationResult.Failed)
            TempData["Error"] = "Mevcut şifre yanlış.";
        else if (string.IsNullOrWhiteSpace(next) || next.Length < 4)
            TempData["Error"] = "Yeni şifre en az 4 karakter olmalı.";
        else
        {
            user.PasswordHash = _hasher.HashPassword(user, next);
            await _db.SaveChangesAsync();
            TempData["Ok"] = "Şifre değiştirildi.";
        }
        return Back("lock");
    }

    // ======================= VERİLERİ SIFIRLA =======================

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetEntries()
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var imgs = await _db.OrderRecords.IgnoreQueryFilters().Select(r => r.ImagePath).ToListAsync();
        _db.OrderExpenses.RemoveRange(await _db.OrderExpenses.ToListAsync());
        _db.OrderRecords.RemoveRange(await _db.OrderRecords.IgnoreQueryFilters().ToListAsync());
        _db.Payments.RemoveRange(await _db.Payments.IgnoreQueryFilters().ToListAsync());
        _db.Expenses.RemoveRange(await _db.Expenses.IgnoreQueryFilters().ToListAsync());
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        foreach (var p in imgs) _img.Delete(p);
        TempData["Ok"] = "Siparişler, ödemeler ve giderler silindi." + ResetFiles();
        TempData["Del"] = "1";   // silme bildirimi: kırmızı balon
        return Back(null);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetAll()
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var imgs = await _db.OrderRecords.IgnoreQueryFilters().Select(r => r.ImagePath).ToListAsync();
        imgs.AddRange(await _db.Customers.IgnoreQueryFilters().Select(c => c.ImagePath).ToListAsync());
        _db.OrderExpenses.RemoveRange(await _db.OrderExpenses.ToListAsync());
        _db.OrderRecords.RemoveRange(await _db.OrderRecords.IgnoreQueryFilters().ToListAsync());
        _db.Payments.RemoveRange(await _db.Payments.IgnoreQueryFilters().ToListAsync());
        _db.Customers.RemoveRange(await _db.Customers.IgnoreQueryFilters().ToListAsync());
        _db.Expenses.RemoveRange(await _db.Expenses.IgnoreQueryFilters().ToListAsync());
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        foreach (var p in imgs) _img.Delete(p);
        TempData["Ok"] = "Tüm müşteriler ve giderler silindi." + ResetFiles();
        TempData["Del"] = "1";   // silme bildirimi: kırmızı balon
        return Back(null);
    }

    /// <summary>Sıfırlamada sipariş dosyaları (STL…): sunucuda silinir, kendi bilgisayarında çalışırken kalır. Bildirime eklenecek metni döndürür.</summary>
    string ResetFiles()
    {
        if (!_files.ResetDeletesFiles(Request)) return " Sipariş dosyaları (STL) bu bilgisayarda bırakıldı.";
        var failed = _files.DeleteAll();
        return failed == 0 ? " Sipariş dosyaları (STL) da silindi." : $" {failed} siparişin dosya klasörü silinemedi (dosya kullanımda olabilir).";
    }

    /// <summary>İşlemden sonra Ayarlar'a, ilgili kart açık olarak dönülür.</summary>
    IActionResult Back(string? open)
    {
        if (open != null) TempData["OpenCard"] = open;
        return RedirectToAction(nameof(Index));
    }
}
