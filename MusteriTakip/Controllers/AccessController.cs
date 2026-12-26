using ClosedXML.Excel;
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
/// Admin Paneli → Müşteri Yönetimi: müşteri hesapları (giriş izni, kullanıcı adı, yetkiler, bakiye limiti, şifre)
/// ve programdaki tüm hareketlerin kaydı (HTML sürümündeki "Müşteri Hesapları ve Hareket Kayıtları" kartının karşılığı).
/// </summary>
public class AccessController : Controller
{
    private readonly AppDbContext _db;
    private readonly LedgerService _ledger;
    private readonly ActivityService _act;
    private readonly MailService _mail;
    private readonly SettingsService _settings;
    private readonly ILogger<AccessController> _log;
    private readonly PeriodService _period;
    private readonly IPasswordHasher<Customer> _hasher = new PasswordHasher<Customer>();

    private const int PageSize = 25;

    public AccessController(AppDbContext db, LedgerService ledger, ActivityService act, MailService mail, SettingsService settings, ILogger<AccessController> log, PeriodService period)
    {
        _db = db; _ledger = ledger; _act = act; _mail = mail; _settings = settings; _log = log; _period = period;
    }

    // ======================= MÜŞTERİ PORTALI ÖNİZLEMESİ =======================
    // Yönetici, müşterinin portalda gördüğü sayfayı aynen (aynı görünüm ve yetkilerle) görür.
    // Salt okunur: hareket kaydı yazılmaz, e-posta gönderilmez, müşterinin oturumu açılmaz.

    // GET /Access/Preview/5?tab=cari&kind=Altın&year=2025
    public async Task<IActionResult> Preview(int id, string? tab, string? kind, string? year)
    {
        var c = await _ledger.LoadCustomerAsync(id);
        if (c == null) return NotFound();
        var per = await _period.ResolveAsync(year);
        var st = await _settings.GetAsync();
        ViewData["PreviewId"] = c.Id;
        ViewData["PreviewName"] = c.Name;
        ViewData["PreviewOff"] = !c.PortalEnabled || string.IsNullOrEmpty(c.PasswordHash);
        // Telefonda müşterinin mobil sayfası önizlenir (tam yol görünüm arama kuralından geçmediği için burada seçilir)
        var engine = HttpContext.RequestServices.GetRequiredService<Microsoft.AspNetCore.Mvc.ViewEngines.ICompositeViewEngine>();
        return View(MobileView.Pick(HttpContext, engine, "~/Views/Portal/Index.cshtml"), PortalController.BuildVm(c, per, st.ShopName, tab, kind));
    }

    // GET /Access/PreviewStatement/5?from=..&to=..&print=true
    public async Task<IActionResult> PreviewStatement(int id, string? from, string? to, bool print = false, bool embed = false)
    {
        var c = await _ledger.LoadCustomerAsync(id);
        if (c == null) return NotFound();
        if (!c.PortalStatement) return RedirectToAction(nameof(Preview), new { id });
        var st = await _settings.GetAsync();
        ViewData["Portal"] = true;
        ViewData["Embed"] = embed;
        ViewData["PreviewId"] = c.Id;
        return View("~/Views/Customers/Statement.cshtml", PortalController.BuildStatementVm(c, st.ShopName, st.ClosedYear, from, to, print));
    }

    // ======================= HESAPLAR =======================

    // GET /Access?f=on|off|over|never&q=...&page=2&open=5
    public async Task<IActionResult> Index(string? f, string? q, int page = 1, int? open = null)
    {
        ViewData["Nav"] = "access";
        var all = (await _ledger.LoadCustomersAsync())
            .Select(c =>
            {
                var t = LedgerService.CustomerTotals(c);
                return new AccessRow { C = c, RestUsd = t.Rest, RestGold = t.GoldRest, Locked = LedgerService.DownloadLocked(c) };
            })
            .OrderBy(x => x.C.Name, StringComparer.Create(Fmt.Tr, false))
            .ToList();

        var terms = (q ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.ToLower(Fmt.Tr)).ToList();
        bool Match(AccessRow r)
        {
            if (terms.Count == 0) return true;
            var s = string.Join(" ", r.C.Name, r.C.Code, r.C.PortalUserName, r.C.Phone, r.C.Email).ToLower(Fmt.Tr);
            return terms.All(s.Contains);
        }
        var searched = all.Where(Match).ToList();
        f = f is "on" or "off" or "over" or "never" ? f : "";
        var list = (f switch
        {
            "on" => searched.Where(x => x.C.PortalEnabled),
            "off" => searched.Where(x => !x.C.PortalEnabled),
            "over" => searched.Where(x => x.Locked),
            "never" => searched.Where(x => x.C.PortalEnabled && x.C.PortalLastLogin == null),
            _ => searched
        }).ToList();

        var pages = Math.Max(1, (int)Math.Ceiling(list.Count / (double)PageSize));
        page = Math.Clamp(page, 1, pages);
        return View(new AccessListVm
        {
            Rows = list.Skip((page - 1) * PageSize).Take(PageSize).ToList(),
            Filter = f, Q = q, Page = page, Pages = pages,
            Shown = list.Count, FirstIndex = list.Count == 0 ? 0 : (page - 1) * PageSize + 1,
            CountAll = searched.Count,
            CountOn = searched.Count(x => x.C.PortalEnabled),
            CountOff = searched.Count(x => !x.C.PortalEnabled),
            CountOver = searched.Count(x => x.Locked),
            CountNever = searched.Count(x => x.C.PortalEnabled && x.C.PortalLastLogin == null),
            MailReady = _mail.IsConfigured,
            Open = open
        });
    }

    // GET /Access/Panel/5?tab=log — sağdan açılan panelin içeriği
    public async Task<IActionResult> Panel(int id, string? tab, string? returnUrl)
    {
        var c = await _ledger.LoadCustomerAsync(id);
        if (c == null) return NotFound();
        var t = LedgerService.CustomerTotals(c);
        var logs = _db.ActivityLogs.AsNoTracking().Where(x => x.CustomerId == id);
        return PartialView("_Panel", new AccessPanelVm
        {
            C = c, RestUsd = t.Rest, RestGold = t.GoldRest, Locked = LedgerService.DownloadLocked(c),
            MailReady = _mail.IsConfigured,
            Logs = await logs.OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(40).ToListAsync(),
            LogCount = await logs.CountAsync(),
            ReturnUrl = SafeReturn(returnUrl),
            Tab = tab
        });
    }

    /// <summary>Kaydet: giriş izni, kullanıcı adı, e-posta, yetkiler, bakiye limitleri.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int id, AccessSaveVm vm)
    {
        var back = SafeReturn(vm.ReturnUrl);
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return NotFound();

        var un = (vm.UserName ?? "").Trim();
        var email = (vm.Email ?? "").Trim();
        var err = await CheckUserEmailAsync(id, un, email);
        if (err != null)
        {
            TempData["Error"] = err;
            return Redirect(WithOpen(back, id));
        }

        var before = Snapshot(c);
        c.PortalEnabled = vm.Enabled;
        c.PortalUserName = un == "" ? null : un;
        c.Email = email == "" ? null : email;
        ApplyPerms(c, vm);   // müşteri sayfasındaki kartla ortak seçenekler
        c.PortalLimitUsd = vm.LimitUsd is > 0 ? Math.Round(vm.LimitUsd.Value, 2) : null;
        c.PortalLimitGold = vm.LimitGold is > 0 ? Math.Round(vm.LimitGold.Value, 3) : null;
        foreach (var line in Changes(before, Snapshot(c)))
            _act.Add(ActivityCat.Account, line, c.Id);
        await _db.SaveChangesAsync();
        TempData["Ok"] = $"{c.Name} hesabı kaydedildi.";
        TempData["EditedRec"] = "account:" + c.Id;   // dönülen listede bu müşterinin satırı balonla birlikte yeşil yanar
        return Redirect(back);
    }

    /// <summary>Kullanıcı adı (isteğe bağlı; 3–60 karakter, boşluksuz; yöneticide ya da başka müşteride kullanılmıyor olmalı)
    /// ve e-posta denetimi. Hata yoksa null.</summary>
    private async Task<string?> CheckUserEmailAsync(int id, string un, string email)
    {
        if (un != "")
        {
            var key = AccountController.UserKey(un);
            if (un.Length < 3) return "Kullanıcı adı en az 3 karakter olmalı.";
            if (un.Any(char.IsWhiteSpace)) return "Kullanıcı adında boşluk olmamalı (ör. kemal.yildiz).";
            if ((await _db.Users.Select(u => u.UserName).ToListAsync()).Any(u => AccountController.UserKey(u) == key))
                return "Bu kullanıcı adı yönetici hesabında kullanılıyor. Başka bir ad seçin.";
            if ((await _db.Customers.Where(x => x.Id != id && x.PortalUserName != null).Select(x => x.PortalUserName).ToListAsync()).Any(u => AccountController.UserKey(u) == key))
                return "Bu kullanıcı adı başka bir müşteride kullanılıyor.";
        }
        if (email != "" && !IsEmail(email)) return "E-posta adresi geçerli görünmüyor.";
        return null;
    }

    // ======================= MÜŞTERİ SAYFASI → "MÜŞTERİ ERİŞİMİ" KARTI =======================
    // Müşteri sayfasının sağ üstündeki düğmeyle açılan kart. Kayıt ve hesap kaldırma sayfa yenilenmeden (fetch) yapılır.

    // GET /Access/CustCard/5
    public async Task<IActionResult> CustCard(int id)
    {
        var c = await _ledger.LoadCustomerAsync(id);
        if (c == null) return NotFound();
        var t = LedgerService.CustomerTotals(c);
        var logs = _db.ActivityLogs.AsNoTracking().Where(x => x.CustomerId == id);
        return PartialView("_CustCard", new AccessPanelVm
        {
            C = c, RestUsd = t.Rest, RestGold = t.GoldRest, Locked = LedgerService.DownloadLocked(c),
            MailReady = _mail.IsConfigured,
            Logs = await logs.OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(500).ToListAsync(),
            LogCount = await logs.CountAsync()
        });
    }

    /// <summary>Kartın Kaydet düğmesi: giriş izni, kullanıcı adı, şifre, e-posta, bildirim ve görünürlük seçenekleri.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CustSave(int id, CustAccessSaveVm vm)
    {
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return Json(new { ok = false, msg = "Müşteri bulunamadı." });
        var un = (vm.UserName ?? "").Trim();
        var email = (vm.Email ?? "").Trim();
        var pw = vm.NewPassword ?? "";
        var err = await CheckUserEmailAsync(id, un, email);
        if (err == null && pw != "" && pw.Trim().Length < 4) err = "Şifre en az 4 karakter olmalı.";
        if (err == null && pw != "" && pw.Trim() == "1234") err = "1234 ilk giriş şifresidir; başka bir şifre yazın.";
        if (err == null && vm.NotifyFiles && email == "") err = "E-posta bildirimi için önce müşterinin e-posta adresini yazın.";
        decimal? limUsd = null, limGold = null;
        if (err == null && !TryLimit(vm.LimitUsd, out limUsd)) err = "Dolar limiti geçerli bir sayı olmalı (ör. 1500 ya da 1500,50).";
        if (err == null && !TryLimit(vm.LimitGold, out limGold)) err = "Altın limiti geçerli bir sayı olmalı (ör. 50 ya da 12,5).";
        if (err != null) return Json(new { ok = false, msg = err });

        var before = Snapshot(c);
        c.PortalEnabled = vm.Enabled;
        c.PortalUserName = un == "" ? null : un;
        c.Email = email == "" ? null : email;
        c.PortalNotifyFiles = vm.NotifyFiles;
        ApplyPerms(c, vm);   // Müşteri Yönetimi paneliyle ortak seçenekler
        c.PortalLimitUsd = limUsd is > 0 ? Math.Round(limUsd.Value, 2) : null;
        c.PortalLimitGold = limGold is > 0 ? Math.Round(limGold.Value, 3) : null;
        foreach (var line in Changes(before, Snapshot(c)))
            _act.Add(ActivityCat.Account, line, c.Id);
        if (pw != "")
        {
            c.PasswordHash = _hasher.HashPassword(c, pw.Trim());
            LoginGuard.Clear(c);   // yeni şifre: deneme kilidi de açılır
            c.PortalPasswordAt = DateTime.UtcNow;
            _act.Add(ActivityCat.Account, "Şifre yönetici tarafından değiştirildi", c.Id);
        }
        await _db.SaveChangesAsync();
        return Json(new { ok = true, msg = $"{c.Name}: müşteri erişimi kaydedildi.", on = c.PortalEnabled, hasPw = !string.IsNullOrEmpty(c.PasswordHash), user = c.PortalUserName != null });
    }

    /// <summary>Limit kutusu: boş → sınır yok; "1500", "1500,50", "1500.50", "1.500,50" kabul edilir. Negatif ya da geçersizse false.</summary>
    private static bool TryLimit(string? s, out decimal? v)
    {
        v = null;
        s = (s ?? "").Trim().Replace(" ", "").Replace("$", "").Replace("gr", "", StringComparison.OrdinalIgnoreCase);
        if (s == "") return true;
        if (s.Contains(',')) s = s.Replace(".", "").Replace(',', '.');   // Türkçe yazım: nokta binlik, virgül ondalık
        if (!decimal.TryParse(s, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d) || d < 0) return false;
        v = d;
        return true;
    }

    /// <summary>Kartın "Şifreyi sıfırla" düğmesi: müşteri ilk girişteki gibi 1234 ile girip yeni şifresini oluşturur.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CustReset(int id)
    {
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return Json(new { ok = false, msg = "Müşteri bulunamadı." });
        c.PasswordHash = null;
        c.PortalPasswordAt = null;
        LoginGuard.Clear(c);
        _act.Add(ActivityCat.Account, "Şifre sıfırlandı (müşteri 1234 ile girip yeni şifre oluşturacak)", c.Id);
        await _db.SaveChangesAsync();
        return Json(new { ok = true, hasPw = false, msg = $"{c.Name}: şifre sıfırlandı. Müşteri 1234 ile girip yeni şifresini oluşturacak." });
    }

    /// <summary>Kartın "Yeni şifre oluştur" düğmesi: rastgele şifre müşteriye e-postayla gönderilir, ekranda gösterilmez.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CustNewPassword(int id)
    {
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return Json(new { ok = false, msg = "Müşteri bulunamadı." });
        if (!_mail.IsConfigured) return Json(new { ok = false, msg = MailMissing });
        if (!IsEmail(c.Email)) return Json(new { ok = false, msg = NoEmail });
        var pw = GenPassword();
        var err = await SendInfoCoreAsync(c, pw);
        if (err != null) return Json(new { ok = false, msg = err });
        c.PasswordHash = _hasher.HashPassword(c, pw);
        LoginGuard.Clear(c);
        c.PortalPasswordAt = DateTime.UtcNow;
        _act.Add(ActivityCat.Account, "Yeni şifre oluşturuldu ve müşterinin e-postasına gönderildi", c.Id);
        await _db.SaveChangesAsync();
        return Json(new { ok = true, hasPw = true, msg = $"{c.Name}: yeni şifre oluşturuldu ve {c.Email} adresine gönderildi." });
    }

    /// <summary>Kartın "Hesabı kaldır" düğmesi: giriş kapanır, şifre ve kullanıcı adı silinir (yetki ayarları kalır).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CustRemove(int id)
    {
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return Json(new { ok = false, msg = "Müşteri bulunamadı." });
        c.PortalEnabled = false;
        c.PasswordHash = null;
        c.PortalPasswordAt = null;
        LoginGuard.Clear(c);
        c.PortalUserName = null;
        _act.Add(ActivityCat.Account, "Müşteri hesabı kaldırıldı (giriş kapatıldı, şifre ve kullanıcı adı silindi)", c.Id);
        await _db.SaveChangesAsync();
        return Json(new { ok = true, msg = $"{c.Name}: hesap kaldırıldı. Müşteri artık giriş yapamaz." });
    }

    /// <summary>Listedeki giriş tiki (arka planda): girişi açar / kapatır.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Toggle(int id, bool on)
    {
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return Json(new { ok = false });
        if (c.PortalEnabled != on)
        {
            c.PortalEnabled = on;
            _act.Add(ActivityCat.Account, on ? "Giriş izni açıldı" : "Giriş izni kapatıldı", c.Id);
            await _db.SaveChangesAsync();
        }
        return Json(new { ok = true, on, msg = $"{c.Name}: giriş {(on ? "açıldı" : "kapatıldı")}." });
    }

    /// <summary>"Müşteri neleri yapabilsin ?" seçenekleri — müşteri sayfasındaki Müşteri Erişimi kartı (_CustCard) ve
    /// Müşteri Yönetimi paneli (_Panel) ikisi de bu listeyi gösterir; kayıtta ikisi de <see cref="ApplyPerms"/> ile yazar.
    /// Böylece birinde yapılan değişiklik öbüründe de aynen görünür. Files: son sıradaki 3 seçenek (panelde "Sipariş dosyaları").
    /// İlk kez erişim açılacaksa (giriş hiç açılmamış, şifre / kullanıcı adı yok, hiç giriş yapmamış) seçenekler kapalı gelir.</summary>
    public static (string Name, bool On, string Text)[] Perms(Customer c)
    {
        var fresh = !c.PortalEnabled && string.IsNullOrEmpty(c.PasswordHash) && string.IsNullOrEmpty(c.PortalUserName) && c.PortalLastLogin == null;
        bool V(bool v) => !fresh && v;
        return new[]
        {
            ("Records", V(c.PortalOrders), "Sipariş geçmişi sayfasını görsün."),
            ("Movements", V(c.PortalMovements), "Ödemelerim sayfasını görsün."),
            ("Prices", V(c.PortalPrices), "Sipariş fiyatlarını görsün."),
            ("Balance", V(c.PortalBalance), "Nakit/Altın bakiyesini (toplam/ödenen/kalan) görsün."),
            ("ModelName", V(c.PortalRecords), "Model adı / Açıklamayı görsün."),
            ("Zoom", V(!c.PortalNoZoom), "Model fotosu tıklamayla açılsın."),
            ("Download", V(c.PortalDownload), "Dosyaları indirebilsin."),
            ("Mail", V(c.PortalMail), "Dosya ve linkleri E-postasına gönderebilsin."),
            ("Files", V(c.PortalFiles), "3B dosyaları tarayıcıda önizleyebilsin.")
        };
    }

    /// <summary>"Müşteri neleri yapabilsin ?" seçeneklerini müşteriye yazar (kart ve panel ortak).</summary>
    private static void ApplyPerms(Customer c, IPermsVm vm)
    {
        // Sipariş geçmişi: tam (model adı açık) ya da sınırlı (model adı / açıklama gizli); sayfa kapalıysa ikisi de kapalı
        c.PortalRecords = vm.Records && vm.ModelName;
        c.PortalRecordsBasic = vm.Records && !vm.ModelName;
        c.PortalNoZoom = !vm.Zoom;
        c.PortalPrices = vm.Prices;
        // Nakit ve altın bakiyesi tek seçim: portalda ikisi birlikte açılır / kapanır
        c.PortalBalance = vm.Balance;
        c.PortalGold = vm.Balance;
        c.PortalMovements = vm.Movements;
        c.PortalDownload = vm.Download;
        c.PortalFiles = vm.Files;
        c.PortalMail = vm.Mail;
    }

    /// <summary>Hazır yetki şablonları (toplu işlemde uygulanır).</summary>
    public static readonly (string Key, string Label, string Desc)[] Templates =
    {
        ("full", "Tam erişim", "Sipariş geçmişi (fiyatlı), ödemeler, bakiye, ekstre, dosyaları görüntüleme, indirme ve e-posta"),
        ("balance", "Sadece bakiye", "Ödemeler, bakiye, ekstre; sipariş geçmişi ve dosyalar kapalı"),
        ("basic", "Sınırlı sipariş", "Sipariş geçmişi fiyatsız ve model adı olmadan, ödemeler, bakiye, dosya indirme ve e-posta")
    };

    private static void ApplyTemplate(Customer c, string key)
    {
        c.PortalGold = true;
        switch (key)
        {
            case "full":
                c.PortalRecords = true; c.PortalRecordsBasic = false; c.PortalPrices = true; c.PortalMovements = true; c.PortalBalance = true;
                c.PortalNoZoom = false; c.PortalStatement = true; c.PortalFiles = true; c.PortalDownload = true; c.PortalMail = true; break;
            case "balance":
                c.PortalRecords = false; c.PortalRecordsBasic = false; c.PortalPrices = false; c.PortalMovements = true; c.PortalBalance = true;
                c.PortalNoZoom = true; c.PortalStatement = true; c.PortalFiles = false; c.PortalDownload = false; c.PortalMail = false; break;
            case "basic":
                c.PortalRecords = false; c.PortalRecordsBasic = true; c.PortalPrices = false; c.PortalMovements = true; c.PortalBalance = true;
                c.PortalNoZoom = false; c.PortalStatement = false; c.PortalFiles = true; c.PortalDownload = true; c.PortalMail = true; break;
        }
    }

    /// <summary>Toplu işlem: seçili hesaplarda girişi aç / kapat, şablon uygula, giriş bilgisi gönder.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Bulk(int[]? ids, string? op, string? template, string? returnUrl)
    {
        var back = SafeReturn(returnUrl);
        var set = (ids ?? Array.Empty<int>()).Distinct().ToList();
        if (set.Count == 0) { TempData["Error"] = "Önce listeden müşteri seçin."; return Redirect(back); }
        var list = await _db.Customers.Where(c => set.Contains(c.Id)).ToListAsync();

        switch (op)
        {
            case "enable":
            case "disable":
            {
                var on = op == "enable"; var n = 0;
                foreach (var c in list.Where(c => c.PortalEnabled != on))
                {
                    c.PortalEnabled = on; n++;
                    _act.Add(ActivityCat.Account, on ? "Giriş izni açıldı (toplu işlem)" : "Giriş izni kapatıldı (toplu işlem)", c.Id);
                }
                await _db.SaveChangesAsync();
                TempData["Ok"] = n == 0 ? "Seçilen hesaplarda değişiklik yok." : $"{n} hesapta giriş {(on ? "açıldı" : "kapatıldı")}.";
                break;
            }
            case "template":
            {
                var tp = Templates.FirstOrDefault(t => t.Key == template);
                if (tp.Key == null) { TempData["Error"] = "Uygulanacak yetki şablonunu seçin."; break; }
                foreach (var c in list)
                {
                    var before = Snapshot(c);
                    ApplyTemplate(c, tp.Key);
                    var ch = Changes(before, Snapshot(c)).ToList();
                    if (ch.Count > 0) _act.Add(ActivityCat.Account, $"\"{tp.Label}\" yetki şablonu uygulandı · " + string.Join(" · ", ch), c.Id);
                }
                await _db.SaveChangesAsync();
                TempData["Ok"] = $"\"{tp.Label}\" şablonu {list.Count} hesaba uygulandı.";
                break;
            }
            case "sendinfo":
            {
                if (!_mail.IsConfigured) { TempData["Error"] = MailMissing; break; }
                int ok = 0, noMail = 0, fail = 0;
                foreach (var c in list)
                {
                    var r = await SendInfoCoreAsync(c, null);
                    if (r == null) ok++; else if (r == NoEmail) noMail++; else fail++;
                }
                await _db.SaveChangesAsync();
                var parts = new List<string>();
                if (ok > 0) parts.Add($"{ok} müşteriye giriş bilgisi gönderildi");
                if (noMail > 0) parts.Add($"{noMail} müşterinin e-posta adresi yok");
                if (fail > 0) parts.Add($"{fail} e-posta gönderilemedi");
                TempData[ok > 0 ? "Ok" : "Error"] = string.Join(", ", parts) + ".";
                break;
            }
            default:
                TempData["Error"] = "İşlem seçilmedi.";
                break;
        }
        return Redirect(back);
    }

    /// <summary>Şifreyi sıfırla: müşteri ilk girişteki gibi 1234 ile girip yeni şifresini oluşturur.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(int id, string? returnUrl)
    {
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return NotFound();
        c.PasswordHash = null;
        c.PortalPasswordAt = null;
        LoginGuard.Clear(c);
        _act.Add(ActivityCat.Account, "Şifre sıfırlandı (müşteri 1234 ile girip yeni şifre oluşturacak)", c.Id);
        await _db.SaveChangesAsync();
        TempData["Ok"] = $"{c.Name}: şifre sıfırlandı. Müşteri 1234 ile girip yeni şifresini oluşturacak.";
        return Redirect(WithOpen(SafeReturn(returnUrl), id));
    }

    /// <summary>Yeni şifre oluştur: rastgele şifre müşteriye e-postayla gönderilir, ekranda gösterilmez.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> NewPassword(int id, string? returnUrl)
    {
        var back = WithOpen(SafeReturn(returnUrl), id);
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return NotFound();
        if (!_mail.IsConfigured) { TempData["Error"] = MailMissing; return Redirect(back); }
        if (!IsEmail(c.Email)) { TempData["Error"] = NoEmail; return Redirect(back); }
        var pw = GenPassword();
        var err = await SendInfoCoreAsync(c, pw);
        if (err != null) { TempData["Error"] = err; return Redirect(back); }
        c.PasswordHash = _hasher.HashPassword(c, pw);
        LoginGuard.Clear(c);
        c.PortalPasswordAt = DateTime.UtcNow;
        _act.Add(ActivityCat.Account, "Yeni şifre oluşturuldu ve müşterinin e-postasına gönderildi", c.Id);
        await _db.SaveChangesAsync();
        TempData["Ok"] = $"{c.Name}: yeni şifre oluşturuldu ve {c.Email} adresine gönderildi.";
        return Redirect(back);
    }

    /// <summary>Giriş bilgisi gönder: giriş adresi ve kullanıcı adı müşterinin e-postasına gider.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SendInfo(int id, string? returnUrl)
    {
        var back = WithOpen(SafeReturn(returnUrl), id);
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return NotFound();
        if (!_mail.IsConfigured) { TempData["Error"] = MailMissing; return Redirect(back); }
        var err = await SendInfoCoreAsync(c, null);
        await _db.SaveChangesAsync();
        if (err != null) TempData["Error"] = err; else TempData["Ok"] = $"Giriş bilgisi {c.Email} adresine gönderildi.";
        return Redirect(back);
    }

    /// <summary>Hesabı kaldır: giriş kapanır, şifre ve kullanıcı adı silinir (yetki ayarları kalır).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(int id, string? returnUrl)
    {
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return NotFound();
        c.PortalEnabled = false;
        c.PasswordHash = null;
        c.PortalPasswordAt = null;
        LoginGuard.Clear(c);
        c.PortalUserName = null;
        _act.Add(ActivityCat.Account, "Müşteri hesabı kaldırıldı (giriş kapatıldı, şifre ve kullanıcı adı silindi)", c.Id);
        await _db.SaveChangesAsync();
        TempData["Ok"] = $"{c.Name}: hesap kaldırıldı. Müşteri artık giriş yapamaz.";
        TempData["Del"] = "1";   // silme bildirimi: kırmızı balon
        return Redirect(SafeReturn(returnUrl));
    }

    private const string MailMissing = "E-posta gönderimi ayarlanmamış (appsettings.json → \"Mail\" bölümü).";
    private const string NoEmail = "Bu müşterinin kayıtlı bir e-posta adresi yok. Önce e-posta adresini yazıp kaydedin.";

    /// <summary>Giriş bilgisi e-postası; pw doluysa yeni şifre de yazılır. Hata yoksa null döner.</summary>
    private async Task<string?> SendInfoCoreAsync(Customer c, string? pw)
    {
        if (!IsEmail(c.Email)) return NoEmail;
        var st = await _settings.GetAsync();
        var shop = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName!;
        var url = $"{Request.Scheme}://{Request.Host}{Url.Action("Login", "Account")}";
        string H(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
        var login = !string.IsNullOrEmpty(c.PortalUserName) ? c.PortalUserName : c.Name;
        var pwLine = pw != null
            ? $"<p>Şifreniz: <b style=\"font-size:17px;letter-spacing:1px\">{H(pw)}</b><br><span style=\"color:#666\">Giriş yaptıktan sonra bu e-postayı silmenizi öneririz.</span></p>"
            : string.IsNullOrEmpty(c.PasswordHash)
                ? "<p>İlk girişinizde şifre olarak <b>1234</b> yazın; açılan pencerede kendi şifrenizi oluşturacaksınız.</p>"
                : "<p>Daha önce belirlediğiniz şifrenizle giriş yapabilirsiniz.</p>";
        var html =
            "<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:15px;color:#222\">" +
            $"<p>Merhaba {H(c.Name)},</p>" +
            $"<p>{H(shop)} müşteri sayfanıza aşağıdaki bilgilerle girebilirsiniz.</p>" +
            $"<p>Giriş adresi: <a href=\"{H(url)}\">{H(url)}</a><br>Kullanıcı adı: <b>{H(login)}</b>" +
            (string.IsNullOrEmpty(c.PortalUserName) ? "" : $" <span style=\"color:#666\">(adınız, telefonunuz ya da e-postanızla da girebilirsiniz)</span>") + "</p>" +
            pwLine +
            (c.PortalEnabled ? "" : "<p style=\"color:#9E2F2F\">Not: Giriş izniniz şu anda kapalı; işletme açtığında giriş yapabilirsiniz.</p>") +
            $"<p>İyi günler dileriz.<br>{H(shop)}</p></div>";
        try
        {
            await _mail.SendAsync(c.Email!, $"{shop} · Müşteri girişi bilgileriniz", html, shop);
            if (pw == null) _act.Add(ActivityCat.Account, $"Giriş bilgisi e-postayla gönderildi ({c.Email})", c.Id);
            return null;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Giriş bilgisi e-postası gönderilemedi (müşteri {CustomerId})", c.Id);
            return "E-posta gönderilemedi. E-posta ayarlarını ve adresi kontrol edin.";
        }
    }

    private static string GenPassword()
    {
        const string a = "abcdefghjkmnpqrstuvwxyz23456789";
        var b = System.Security.Cryptography.RandomNumberGenerator.GetBytes(10);
        return new string(b.Select(x => a[x % a.Length]).ToArray());
    }

    private static bool IsEmail(string? s)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length > 120 || s.Contains(',') || s.Contains(';')) return false;
        try { var m = new System.Net.Mail.MailAddress(s); return m.Address == s && s.Split('@')[1].Contains('.'); }
        catch { return false; }
    }

    /// <summary>Yalnız bu uygulamanın içine dönülür; yoksa liste.</summary>
    private string SafeReturn(string? u) =>
        !string.IsNullOrEmpty(u) && Url.IsLocalUrl(u) ? u : Url.Action(nameof(Index))!;

    /// <summary>Dönüş adresine ?open=id ekler (panel yeniden açık gelsin).</summary>
    private static string WithOpen(string url, int id)
    {
        var parts = url.Split('?', 2);
        var qs = parts.Length > 1 ? string.Join("&", parts[1].Split('&').Where(p => !p.StartsWith("open="))) : "";
        return parts[0] + "?" + (qs == "" ? "" : qs + "&") + "open=" + id;
    }

    // ---- Değişiklikleri cümle olarak yazmak için ----
    private record Snap(bool En, string? User, string? Email, string Rec, bool Pr, bool Mv, bool Bl, bool Nz, bool St, bool Fl, bool Dl, bool Ml, decimal? LUsd, decimal? LGold, bool Gd, bool Nf);
    private static Snap Snapshot(Customer c) => new(c.PortalEnabled, c.PortalUserName, c.Email,
        c.PortalRecordsBasic ? "basic" : (c.PortalRecords ? "full" : "off"),
        c.PortalPrices, c.PortalMovements, c.PortalBalance, c.PortalNoZoom, c.PortalStatement, c.PortalFiles, c.PortalDownload, c.PortalMail, c.PortalLimitUsd, c.PortalLimitGold,
        c.PortalGold, c.PortalNotifyFiles);

    private static string RecText(string r) => r switch { "full" => "tam", "basic" => "sınırlı", _ => "kapalı" };

    private static IEnumerable<string> Changes(Snap a, Snap b)
    {
        if (a.En != b.En) yield return b.En ? "Giriş izni açıldı" : "Giriş izni kapatıldı";
        if ((a.User ?? "") != (b.User ?? "")) yield return string.IsNullOrEmpty(b.User) ? "Kullanıcı adı silindi" : $"Kullanıcı adı: {b.User}";
        if ((a.Email ?? "") != (b.Email ?? "")) yield return string.IsNullOrEmpty(b.Email) ? "E-posta adresi silindi" : $"E-posta adresi: {b.Email}";
        var perms = new List<string>();
        if (a.Rec != b.Rec) perms.Add($"sipariş geçmişi {RecText(b.Rec)}");
        void P(bool x, bool y, string n) { if (x != y) perms.Add(n + (y ? " açıldı" : " kapatıldı")); }
        P(a.Pr, b.Pr, "fiyatlar"); P(a.Mv, b.Mv, "Ödemelerim sayfası"); P(a.Bl, b.Bl, "bakiye kutuları");
        if (a.Nz != b.Nz) perms.Add(b.Nz ? "model fotosu büyütme kapatıldı" : "model fotosu büyütme açıldı");
        P(a.St, b.St, "ekstre"); P(a.Fl, b.Fl, "dosyaları görüntüleme"); P(a.Dl, b.Dl, "dosya indirme"); P(a.Ml, b.Ml, "e-postaya gönderme");
        P(a.Gd, b.Gd, "altın bilgisi");
        if (perms.Count > 0) yield return "Yetkiler değişti: " + string.Join(", ", perms);
        if (a.Nf != b.Nf) yield return b.Nf ? "Yeni dosya e-posta bildirimi açıldı" : "Yeni dosya e-posta bildirimi kapatıldı";
        if (a.LUsd != b.LUsd) yield return b.LUsd == null ? "Dolar limiti kaldırıldı" : $"Dolar limiti: {Fmt.Usd(b.LUsd)}";
        if (a.LGold != b.LGold) yield return b.LGold == null ? "Altın limiti kaldırıldı" : $"Altın limiti: {Fmt.Gr(b.LGold)}";
    }

    // ======================= HAREKET KAYITLARI =======================

    private (DateTime? from, DateTime? to) RangeOf(string range, string? from, string? to)
    {
        var today = DateTime.Today;
        DateTime? f = range switch
        {
            "today" => today,
            "30" => today.AddDays(-29),
            "month" => new DateTime(today.Year, today.Month, 1),
            "all" => null,
            "custom" => Dates.TryParse(from)?.ToDateTime(TimeOnly.MinValue),
            _ => today.AddDays(-6)
        };
        DateTime? t = range == "custom" ? Dates.TryParse(to)?.ToDateTime(TimeOnly.MinValue).AddDays(1) : null;
        return (f?.ToUniversalTime(), t?.ToUniversalTime());
    }

    private IQueryable<ActivityLog> Query(string? q, string? who, string? cat, string range, string? from, string? to)
    {
        var x = _db.ActivityLogs.AsNoTracking().AsQueryable();
        var (f, t) = RangeOf(range, from, to);
        if (f != null) x = x.Where(l => l.At >= f);
        if (t != null) x = x.Where(l => l.At < t);
        if (!string.IsNullOrEmpty(cat)) x = x.Where(l => l.Category == cat);
        switch (who)
        {
            case "@admin": x = x.Where(l => l.Who == ActivityWho.Admin); break;
            case "@customers": x = x.Where(l => l.Who == ActivityWho.Customer); break;
            case "@system": x = x.Where(l => l.Who == ActivityWho.System); break;
            default:
                if (int.TryParse(who, out var cid)) x = x.Where(l => l.CustomerId == cid);
                break;
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var s = q.Trim();
            var ids = _db.Customers.IgnoreQueryFilters().Where(c => c.Name.Contains(s)).Select(c => c.Id);
            x = x.Where(l => l.Text.Contains(s) || (l.UserName != null && l.UserName.Contains(s)) || (l.CustomerId != null && ids.Contains(l.CustomerId.Value)));
        }
        return x;
    }

    private async Task<Dictionary<int, string>> NamesAsync(IEnumerable<int?> ids)
    {
        var set = ids.Where(i => i != null).Select(i => i!.Value).Distinct().ToList();
        return await _db.Customers.IgnoreQueryFilters().Where(c => set.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
    }

    // GET /Access/Logs?q=&who=&cat=&range=7&from=&to=&take=150
    public async Task<IActionResult> Logs(string? q, string? who, string? cat, string? range, string? from, string? to, int take = 150)
    {
        ViewData["Nav"] = "access";
        range = range is "today" or "7" or "30" or "month" or "all" or "custom" ? range : "7";
        take = Math.Clamp(take, 50, 5000);
        var x = Query(q, who, cat, range, from, to);
        var total = await x.CountAsync();
        var rows = await x.OrderByDescending(l => l.At).ThenByDescending(l => l.Id).Take(take).ToListAsync();
        var names = await NamesAsync(rows.Select(r => r.CustomerId));

        var day = DateTime.Today.ToUniversalTime();
        var todayQ = _db.ActivityLogs.AsNoTracking().Where(l => l.At >= day);
        var people = await _db.Customers
            .Where(c => c.PortalEnabled || c.PasswordHash != null || _db.ActivityLogs.Any(l => l.CustomerId == c.Id && l.Who == ActivityWho.Customer))
            .Select(c => new { c.Id, c.Name }).ToListAsync();

        return View(new LogsVm
        {
            Items = rows.Select(r => new LogItem { L = r, CustomerName = r.CustomerId is { } id && names.TryGetValue(id, out var n) ? n : null }).ToList(),
            Total = total, Take = take, Q = q, Who = who, Cat = cat, Range = range, From = from, To = to,
            People = people.OrderBy(p => p.Name, StringComparer.Create(Fmt.Tr, false)).Select(p => (p.Id, p.Name)).ToList(),
            TodayCount = await todayQ.CountAsync(),
            TodayLogins = await todayQ.CountAsync(l => l.Category == ActivityCat.Login && l.Who == ActivityWho.Customer && !l.Bad && l.Text.StartsWith("Programa giriş")),
            TodayDownloads = await todayQ.CountAsync(l => l.Category == ActivityCat.File && !l.Bad && l.Text.StartsWith("Dosyayı indirdi")),
            TodayFails = await todayQ.CountAsync(l => l.Category == ActivityCat.Login && l.Bad)
        });
    }

    // GET /Access/LogsExcel?... — süzgeçteki hareketler Excel'e
    public async Task<IActionResult> LogsExcel(string? q, string? who, string? cat, string? range, string? from, string? to)
    {
        range = range is "today" or "7" or "30" or "month" or "all" or "custom" ? range : "7";
        var rows = await Query(q, who, cat, range, from, to).OrderByDescending(l => l.At).ThenByDescending(l => l.Id).Take(100000).ToListAsync();
        var names = await NamesAsync(rows.Select(r => r.CustomerId));
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Hareket kayıtları");
        string[] head = { "Tarih", "Saat", "Kim", "Kişi", "Tür", "Müşteri", "Hareket", "Uyarı" };
        double[] w = { 12, 9, 11, 22, 16, 24, 70, 8 };
        for (int i = 0; i < head.Length; i++) { ws.Cell(1, i + 1).Value = head[i]; ws.Column(i + 1).Width = w[i]; }
        var hr = ws.Range(1, 1, 1, head.Length); hr.Style.Font.Bold = true; hr.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF0");
        int r = 2;
        foreach (var l in rows)
        {
            var at = DateTime.SpecifyKind(l.At, DateTimeKind.Utc).ToLocalTime();
            ws.Cell(r, 1).Value = at.Date; ws.Cell(r, 1).Style.DateFormat.Format = "dd.mm.yyyy";
            ws.Cell(r, 2).Value = at.ToString("HH:mm:ss");
            ws.Cell(r, 3).Value = l.Who switch { ActivityWho.Admin => "Yönetici", ActivityWho.Customer => "Müşteri", _ => "Sistem" };
            ws.Cell(r, 4).Value = l.UserName ?? "";
            ws.Cell(r, 5).Value = ActivityCat.ShortOf(l.Category);
            ws.Cell(r, 6).Value = l.CustomerId is { } id && names.TryGetValue(id, out var n) ? n : "";
            ws.Cell(r, 7).Value = l.Text;
            ws.Cell(r, 8).Value = l.Bad ? "Evet" : "";
            if (l.Bad) ws.Range(r, 1, r, head.Length).Style.Font.FontColor = XLColor.FromHtml("#9E2F2F");
            r++;
        }
        ws.SheetView.FreezeRows(1);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", SettingsController.StampName("hareket-kayitlari", "xlsx"));
    }
}
