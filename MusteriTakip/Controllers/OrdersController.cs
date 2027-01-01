using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Models.ViewModels;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Siparişler (iş kayıtları) ve elle eklenen eski borçlar.</summary>
public partial class OrdersController : Controller
{
    private readonly AppDbContext _db;
    private readonly CodeService _codes;
    private readonly OrderPhotoService _photos;
    private readonly SettingsService _settings;
    private readonly PeriodService _period;
    private readonly MailService _mail;
    private readonly ActivityService _act;
    private readonly ILogger<OrdersController> _log;
    private readonly OrderFileService _files;

    public OrdersController(AppDbContext db, CodeService codes, OrderPhotoService photos, SettingsService settings, PeriodService period, MailService mail, ActivityService act, ILogger<OrdersController> log, OrderFileService files)
    {
        _db = db; _codes = codes; _photos = photos; _settings = settings; _period = period; _mail = mail; _act = act; _log = log; _files = files;
    }

    /// <summary>Yeni Sipariş: müşteri seçilmemişse önce müşteri seçtirir.</summary>
    public async Task<IActionResult> New()
    {
        ViewBag.Customers = await _db.Customers.OrderBy(c => c.Name).ToListAsync();
        return View();
    }

    public async Task<IActionResult> Create(int customerId)
    {
        var c = await _db.Customers.FindAsync(customerId);
        if (c == null) return RedirectToAction(nameof(New));
        // Kodu olmayan (ör. içe aktarılmış) müşteriye addan kod önerilir; kayıtta müşteriye yazılır
        var cc = c.Code ?? await _codes.UniqueCodeAsync(c.Name, c.Id);
        var vm = new OrderFormVm
        {
            CustomerId = c.Id,
            CustomerName = c.Name,
            CustCode = cc,
            ModelNo = await _codes.NextModelNoAsync(c.Id, Dates.Today),
            Date = Fmt.InputDate(Dates.Today)
        };
        await FillSettings(vm);
        return View("Form", vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequestFormLimits(ValueLengthLimit = OrderPhotoService.MaxFormValue, MultipartBodyLengthLimit = 512L * 1024 * 1024)]
    public async Task<IActionResult> Create(OrderFormVm vm)
    {
        using var _ = await CodeService.LockAsync();
        var c = await _db.Customers.Include(x => x.ModelCounters).FirstOrDefaultAsync(x => x.Id == vm.CustomerId);
        if (c == null) return NotFound();
        var code = await ValidateAsync(vm, c, null);
        CheckStamp(vm, code);
        if (!ModelState.IsValid) { vm.CustomerName = c.Name; await FillSettings(vm); return View("Form", vm); }

        var r = new OrderRecord { CustomerId = c.Id, CreatedAt = DateTime.UtcNow };
        SyncCustomerCode(c, code);
        await ApplyAsync(r, vm, c, code, snapshot: true);
        _db.OrderRecords.Add(r);
        await _db.SaveChangesAsync();
        await _photos.SyncCustomerAsync(c.Id);
        await _files.SyncCustomerAsync(c.Id);
        TempData["Ok"] = $"Sipariş kaydedildi{(code != null ? " (" + code + ")" : "")}." + await _period.ClosedNoteAsync(r.Date);
        TempData["EditedRec"] = "price:" + r.Id;   // yeni siparişin satırı balonla birlikte yeşil yanar
        return RedirectToAction("Details", "Customers", new { id = c.Id });
    }

    public async Task<IActionResult> Edit(int id, string? returnUrl)
    {
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) ViewData["ReturnUrl"] = returnUrl;
        var r = await _db.OrderRecords.Include(x => x.Customer).Include(x => x.Expenses).FirstOrDefaultAsync(x => x.Id == id);
        if (r == null) return NotFound();
        if (r.IsDebt) return RedirectToAction(nameof(EditDebt), new { id });
        var (cc, no) = CodeParts(r);
        var vm = new OrderFormVm
        {
            Id = r.Id,
            CustomerId = r.CustomerId,
            CustomerName = r.Customer?.Name ?? "",
            CustCode = cc,
            ModelNo = no,
            Model = r.Model,
            Date = Fmt.InputDate(r.Date),
            MumGram = r.MumGram, MumIscilik = r.MumIscilik,
            GumusGram = r.GumusGram, GumusUsd = r.GumusUsd,
            AltinGram = r.AltinGram, AltinMilyem = r.AltinMilyem, AltinSatisMilyem = r.AltinSatisMilyem, AltinIscilikMilyem = r.AltinIscilikMilyem, AltinCikis = r.AltinCikis, AltinIscilik = r.AltinIscilik,
            Cizim = r.Cizim,
            Price = r.Price,
            Note = r.Note,
            EditNote = r.EditNote,
            ExistingImage = r.ImagePath,
            Expenses = r.Expenses.Select(e => new OrderExpenseVm { Desc = e.Description, Amount = e.Amount }).ToList()
        };
        await FillSettings(vm);
        return View("Form", vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequestFormLimits(ValueLengthLimit = OrderPhotoService.MaxFormValue, MultipartBodyLengthLimit = 512L * 1024 * 1024)]
    public async Task<IActionResult> Edit(int id, OrderFormVm vm, string? returnUrl)
    {
        using var _ = await CodeService.LockAsync();
        var r = await _db.OrderRecords.Include(x => x.Customer!).ThenInclude(x => x.ModelCounters).Include(x => x.Expenses).AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id);
        if (r == null || r.Customer == null) return NotFound();
        var localReturn = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        ViewData["ReturnUrl"] = localReturn;
        var code = await ValidateAsync(vm, r.Customer, r);
        CheckStamp(vm, code);
        if (!ModelState.IsValid) { vm.Id = id; vm.CustomerName = r.Customer.Name; vm.ExistingImage = r.ImagePath; await FillSettings(vm); return View("Form", vm); }

        // Kod elle değiştirildi ama eski fotoğraf duruyorsa filigranda eski kod kalır: bildirimde söylenir
        var oldCode = r.Code;
        var staleStamp = oldCode != null && code != oldCode && r.ImagePath != null && !vm.RemoveImage && string.IsNullOrEmpty(vm.ImageData);
        _db.OrderExpenses.RemoveRange(r.Expenses);
        r.Expenses.Clear();
        var oldPhoto = PhotoRef.Of(r);
        if (code != oldCode) SyncCustomerCode(r.Customer, code);
        await ApplyAsync(r, vm, r.Customer, code, snapshot: false);
        r.EditedAt = DateTime.UtcNow;
        if (vm.Bump) r.UpdatedAt = r.EditedAt;
        r.EditNote = string.IsNullOrWhiteSpace(vm.EditNote) ? null : vm.EditNote.Trim();
        await _db.SaveChangesAsync();
        if (r.ImagePath != oldPhoto.ImagePath) _photos.Delete(oldPhoto);   // eskisi ancak kayıt tamamlanınca silinir
        await _photos.SyncCustomerAsync(r.CustomerId);   // kod değiştiyse dosya ve klasör adları da değişir
        await _files.SyncCustomerAsync(r.CustomerId);
        TempData["Ok"] = "Sipariş güncellendi." + (staleStamp ? $" Fotoğrafın filigranında eski kod ({oldCode}) yazılı; yeni kod için fotoğrafı yeniden yükleyin." : "") + await _period.ClosedNoteAsync(r.Date);
        TempData["EditedRec"] = "price:" + r.Id;   // dönülen sayfada bu siparişin satırı kısa süre yeşil yanar
        if (localReturn != null) return Redirect(localReturn);   // düzenlemenin açıldığı sayfaya dön
        return RedirectToAction("Details", "Customers", new { id = r.CustomerId });
    }

    /// <summary>Siparişi kopyala: aynı bilgilerle yeni numaralı sipariş formu açar.</summary>
    public async Task<IActionResult> Duplicate(int id)
    {
        var r = await _db.OrderRecords.Include(x => x.Customer).Include(x => x.Expenses).FirstOrDefaultAsync(x => x.Id == id);
        if (r == null || r.Customer == null) return NotFound();
        var vm = new OrderFormVm
        {
            CustomerId = r.CustomerId,
            CustomerName = r.Customer.Name,
            CustCode = r.Customer.Code,
            ModelNo = r.Customer.Code != null ? await _codes.NextModelNoAsync(r.CustomerId, Dates.Today) : null,
            Model = r.Model,
            Date = Fmt.InputDate(Dates.Today),
            MumGram = r.MumGram, MumIscilik = r.MumIscilik,
            GumusGram = r.GumusGram, GumusUsd = r.GumusUsd,
            AltinGram = r.AltinGram, AltinMilyem = r.AltinMilyem, AltinSatisMilyem = r.AltinSatisMilyem, AltinIscilikMilyem = r.AltinIscilikMilyem, AltinCikis = r.AltinCikis, AltinIscilik = r.AltinIscilik,
            Cizim = r.Cizim,
            Price = r.Price,
            Note = r.Note,
            Expenses = r.Expenses.Select(e => new OrderExpenseVm { Desc = e.Description, Amount = e.Amount }).ToList()
        };
        await FillSettings(vm);
        return View("Form", vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, string? returnUrl)
    {
        var r = await _db.OrderRecords.FindAsync(id);
        if (r == null) return NotFound();
        r.DeletedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        TempData["Ok"] = "Kayıt çöp kutusuna taşındı.";
        TempData["Undo"] = "record:" + r.Id;
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
        return RedirectToAction("Details", "Customers", new { id = r.CustomerId });
    }

    /// <summary>Müşteri sayfasında seçilen siparişleri topluca çöp kutusuna taşır.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteMany(int customerId, int[] ids, string? returnUrl)
    {
        var recs = await _db.OrderRecords.Where(r => r.CustomerId == customerId && ids.Contains(r.Id)).ToListAsync();
        var now = DateTime.UtcNow;
        foreach (var r in recs) r.DeletedAt = now;
        await _db.SaveChangesAsync();
        if (recs.Count > 0) TempData["Ok"] = $"{recs.Count} kayıt çöp kutusuna taşındı.";
        if (recs.Count > 0) TempData["Undo"] = string.Join(",", recs.Select(r => "record:" + r.Id));
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
        return RedirectToAction("Details", "Customers", new { id = customerId });
    }

    // GET /Orders/PhotoOriginal/5 — yüklenen fotoğrafın filigransız orijinali (yalnız yönetici)
    [HttpGet]
    public async Task<IActionResult> PhotoOriginal(int id)
    {
        var r = await _db.OrderRecords.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (r == null || _photos.OpenOriginal(r) is not { } s) return NotFound("Orijinal fotoğraf bulunamadı.");
        return File(s, "application/octet-stream", Path.GetFileName(r.PhotoOriginal));
    }

    // ---------------- Model numarası (formdan, sayfa yenilenmeden) ----------------

    /// <summary>Yeni sipariş formunda tarih değişince: o tarihe göre sıradaki numara.</summary>
    [HttpGet]
    public async Task<IActionResult> NextNo(int customerId, string? date) =>
        Json(new { no = await _codes.NextModelNoAsync(customerId, Dates.ParseOrToday(date)) });

    /// <summary>Fotoğrafa filigran basılmadan önce form denetlenir ve kaydedilecek kod döndürülür: filigrandaki kodu tarayıcı
    /// kendisi oluşturmaz. Hiçbir şey kaydedilmez.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckCode(int? id, OrderFormVm vm)
    {
        var r = id == null ? null : await _db.OrderRecords.Include(x => x.Customer).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        var c = id == null ? await _db.Customers.FindAsync(vm.CustomerId) : r?.Customer;
        if (c == null) return NotFound();
        var code = await ValidateAsync(vm, c, r);
        if (!ModelState.IsValid)
            return Json(new { ok = false, msg = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).Distinct()) });
        // Kutular kesin kodla doldurulur (boş bırakılan ya da "5" yazılan numara); değişmeyen kodda kutulara dokunulmaz
        var parts = code != null && code != r?.Code ? code.Split('-', 2) : null;
        return Json(new { ok = true, code, cust = parts?[0], no = parts?[1] });
    }

    // ---------------- Eski borç ----------------

    public async Task<IActionResult> AddDebt(int customerId)
    {
        var c = await _db.Customers.FindAsync(customerId);
        if (c == null) return NotFound();
        return View("DebtForm", new DebtFormVm { CustomerId = c.Id, CustomerName = c.Name, Date = Fmt.InputDate(Dates.Today) });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddDebt(DebtFormVm vm)
    {
        var c = await _db.Customers.FindAsync(vm.CustomerId);
        if (c == null) return NotFound();
        if (!ModelState.IsValid) { vm.CustomerName = c.Name; return View("DebtForm", vm); }
        var debtDate = Dates.ParseOrToday(vm.Date);
        var r = new OrderRecord
        {
            CustomerId = c.Id,
            Model = vm.Description.Trim(),
            IsDebt = true,
            Date = debtDate,
            Price = Math.Round(vm.Amount!.Value, 2),
            Note = vm.Note?.Trim(),
            Kind = vm.Kind == "Kalıp" ? IslemTuru.Kalip : IslemTuru.Altin,
            CreatedAt = DateTime.UtcNow
        };
        _db.OrderRecords.Add(r);
        await _db.SaveChangesAsync();
        TempData["Ok"] = "Borç eklendi." + await _period.ClosedNoteAsync(debtDate);
        TempData["EditedRec"] = "price:" + r.Id;   // yeni borcun satırı balonla birlikte yeşil yanar
        if (!string.IsNullOrEmpty(vm.ReturnUrl) && Url.IsLocalUrl(vm.ReturnUrl)) return Redirect(vm.ReturnUrl);
        return RedirectToAction("Details", "Customers", new { id = c.Id, tab = "cari" });
    }

    public async Task<IActionResult> EditDebt(int id)
    {
        var r = await _db.OrderRecords.Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == id && x.IsDebt);
        if (r == null) return NotFound();
        return View("DebtForm", new DebtFormVm
        {
            Id = r.Id, CustomerId = r.CustomerId, CustomerName = r.Customer?.Name ?? "",
            Description = r.Model, Amount = r.Price, Date = Fmt.InputDate(r.Date), Note = r.Note, Kind = Fmt.KindText(r.Kind)
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> EditDebt(int id, DebtFormVm vm)
    {
        var r = await _db.OrderRecords.Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == id && x.IsDebt);
        if (r == null) return NotFound();
        if (!ModelState.IsValid) { vm.Id = id; vm.CustomerName = r.Customer?.Name ?? ""; return View("DebtForm", vm); }
        r.Model = vm.Description.Trim();
        r.Price = Math.Round(vm.Amount!.Value, 2);
        r.Date = Dates.ParseOrToday(vm.Date);
        r.Note = vm.Note?.Trim();
        if (!string.IsNullOrEmpty(vm.Kind)) r.Kind = vm.Kind == "Kalıp" ? IslemTuru.Kalip : IslemTuru.Altin;
        r.EditedAt = r.UpdatedAt = DateTime.UtcNow; // borç düzenlemesi soru sormadan en üste çıkar (önceki davranış)
        await _db.SaveChangesAsync();
        TempData["Ok"] = "Borç güncellendi." + await _period.ClosedNoteAsync(r.Date);
        TempData["EditedRec"] = "price:" + r.Id;   // dönülen sayfada bu borcun satırı kısa süre yeşil yanar
        if (!string.IsNullOrEmpty(vm.ReturnUrl) && Url.IsLocalUrl(vm.ReturnUrl)) return Redirect(vm.ReturnUrl);
        return RedirectToAction("Details", "Customers", new { id = r.CustomerId, tab = "cari" });
    }

    // ---------------- yardımcılar ----------------

    private async Task FillSettings(OrderFormVm vm)
    {
        var s = await _settings.GetAsync();
        vm.SetMum = s.MumGrFiyat;
        vm.SetGumus = s.GumusGrFiyat;
        vm.SetFire = s.AltinFirePayi;
        // Kutudaki numara bu değilse kullanıcı elle yazmıştır: tarih değişince üzerine yazılmaz
        if (vm.Id == null) vm.AutoNo = await _codes.NextModelNoAsync(vm.CustomerId, Dates.ParseOrToday(vm.Date));
        vm.Brand = string.IsNullOrWhiteSpace(s.WatermarkBrand) ? "ARTE DESIGN" : s.WatermarkBrand!;
    }

    /// <summary>Kayıtlı kodun formdaki iki kutuya (müşteri kodu, model no) ayrılmış hâli.</summary>
    private static (string? cust, string? no) CodeParts(OrderRecord r)
    {
        var i = r.Code?.IndexOf('-') ?? -1;
        return i < 0 ? (r.Customer?.Code, null) : (r.Code![..i], r.Code[(i + 1)..]);
    }

    /// <summary>Fotoğrafa basılan kod kaydedilecek koddan farklıysa kayıt yapılmaz, fotoğraf yeniden istenir.</summary>
    private void CheckStamp(OrderFormVm vm, string? code)
    {
        if (string.IsNullOrEmpty(vm.ImageData)) return;
        string? err = null;
        // Form hatayla yeniden açılınca tarayıcı seçilen dosyayı tutmaz: orijinalsiz kayıt olmasın diye yeniden istenir
        if (!ModelState.IsValid) err = "Fotoğrafı yeniden seçin.";
        else if (vm.OriginalPhoto == null || vm.OriginalPhoto.Length == 0) err = "Fotoğrafın orijinali alınamadı. Fotoğrafı yeniden seçip kaydedin.";
        else if (!OrderPhotoService.IsAllowed(vm.OriginalPhoto.FileName) || ImageService.Decode(vm.ImageData) == null)
            err = "Bu fotoğraf biçimi desteklenmiyor. JPG ya da PNG bir fotoğraf seçin.";
        else if ((vm.StampedCode ?? "") != (code ?? ""))
            err = $"Fotoğrafın filigranındaki kod ({(string.IsNullOrEmpty(vm.StampedCode) ? "yok" : vm.StampedCode)}) siparişin koduyla aynı değil. Fotoğrafı yeniden seçip kaydedin.";
        if (err == null) return;
        ModelState.Remove(nameof(vm.ImageData)); ModelState.Remove(nameof(vm.StampedCode));
        ModelState.AddModelError("", err);
        vm.ImageData = vm.StampedCode = null;
    }

    /// <summary>Formu doğrular, model kodunu ("KOD-0001", tarihi 2027 ve sonrası olanlarda "KOD-27001") döndürür.
    /// Düzenlemede değiştirilmemiş kod, sipariş tarihi başka yıla alınsa bile olduğu gibi kalır.</summary>
    private async Task<string?> ValidateAsync(OrderFormVm vm, Customer c, OrderRecord? rec)
    {
        if ((vm.AltinGram != null) != (vm.AltinMilyem != null))
            ModelState.AddModelError(vm.AltinGram != null ? nameof(vm.AltinMilyem) : nameof(vm.AltinGram),
                vm.AltinGram != null ? "Altın (gr) girildi; lütfen milyemi de girin." : "Milyem girildi; lütfen Altın (gr) de girin.");
        if (vm.Price < 0) ModelState.AddModelError(nameof(vm.Price), "Fiyat negatif olamaz.");

        var sameNo = false;
        if (!string.IsNullOrEmpty(rec?.Code))
        {
            var (oldCust, oldNo) = CodeParts(rec);
            sameNo = (vm.ModelNo ?? "").Trim() == (oldNo ?? "").Trim();
            if (sameNo && string.Equals((vm.CustCode ?? "").Trim(), (oldCust ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return rec.Code;
            sameNo = sameNo && !string.IsNullOrWhiteSpace(oldNo);
        }

        var cc = CodeService.LettersOnly(vm.CustCode);
        if (cc == "") return null;
        if (cc.Length < 2 || cc.Length > 3) { ModelState.AddModelError(nameof(vm.CustCode), "Müşteri kodu 2 veya 3 harf olmalı."); return null; }
        var owner = await _db.Customers.Where(x => x.Code == cc && x.Id != c.Id).Select(x => x.Name).FirstOrDefaultAsync();
        if (owner != null) { ModelState.AddModelError(nameof(vm.CustCode), $"“{cc}” kodu başka bir müşteride kayıtlı ({owner})."); return null; }

        var date = Dates.ParseOrToday(vm.Date);
        // Yalnız müşteri kodu değiştirildiyse eski numara yıl denetimine takılmasın
        var (no, err) = sameNo ? (vm.ModelNo!.Trim(), null) : await _codes.ResolveModelNoAsync(c.Id, vm.ModelNo, date);
        if (err != null) { ModelState.AddModelError(nameof(vm.ModelNo), err); return null; }
        var code = cc + "-" + no;
        if (await _codes.ModelCodeTakenAsync(c.Id, code, rec?.Id))
            ModelState.AddModelError(nameof(vm.ModelNo), $"“{code}” numarası bu müşterinin başka bir kaydında kullanılıyor (sıradaki: {cc}-{await _codes.NextModelNoAsync(c.Id, date)}).");
        return code;
    }

    /// <summary>İndirme linki: yalnız mutlak http/https adresi kabul edilir (javascript: vb. reddedilir); boşsa null.</summary>
    internal static string? CleanUrl(string? s)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length > 1000) return null;
        return Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) ? s : null;
    }

    private async Task ApplyAsync(OrderRecord r, OrderFormVm vm, Customer c, string? code, bool snapshot)
    {
        r.Model = Fmt.Upper(vm.Model);
        r.Code = code;
        r.Date = Dates.ParseOrToday(vm.Date);
        r.MumGram = vm.MumGram;
        r.MumIscilik = vm.MumIscilik;
        r.GumusGram = vm.GumusGram;
        r.GumusUsd = vm.GumusUsd;
        r.AltinGram = vm.AltinGram;
        r.AltinMilyem = vm.AltinMilyem;
        // Satış milyemi yalnız gerçek milyemle birlikte anlamlı; boşsa gerçek milyem kullanılır
        r.AltinSatisMilyem = vm.AltinMilyem != null ? vm.AltinSatisMilyem : null;
        // İşçilik payı da yalnız gerçek milyemle birlikte anlamlı; 0 ya da boşsa altın kârı yok
        r.AltinIscilikMilyem = vm.AltinMilyem != null && vm.AltinIscilikMilyem > 0 ? Math.Round(vm.AltinIscilikMilyem.Value) : null;
        // Altın çıkış (müşterinin altın hesabına yazılan) satış milyemiyle hesaplanır; elle girildiyse o kalır
        var saleMil = r.AltinSatisMilyem ?? r.AltinMilyem;
        r.AltinCikis = vm.AltinCikis ?? (vm.AltinGram > 0 && saleMil > 0 ? (decimal?)LedgerService.CalcHas(vm.AltinGram.Value, saleMil.Value) : null);
        r.AltinIscilik = vm.AltinIscilik;
        r.Cizim = vm.Cizim;
        // HTML'deki kural: altın gr ve milyem girildiyse "Altın", değilse "Kalıp"
        r.Kind = vm.AltinGram != null && vm.AltinMilyem != null ? IslemTuru.Altin : IslemTuru.Kalip;
        r.Price = vm.Price.HasValue ? Math.Round(vm.Price.Value, 2) : null;
        r.Note = string.IsNullOrWhiteSpace(vm.Note) ? null : vm.Note.Trim();
        foreach (var e in vm.Expenses.Where(e => !string.IsNullOrWhiteSpace(e.Desc) || e.Amount > 0))
            r.Expenses.Add(new OrderExpense { Description = (e.Desc ?? "").Trim(), Amount = Math.Round(e.Amount ?? 0m, 2) });

        if (vm.RemoveImage) r.ImagePath = r.PhotoFile = r.PhotoOriginal = null;
        else if (!string.IsNullOrEmpty(vm.ImageData))
        {
            await using var orig = vm.OriginalPhoto!.OpenReadStream();
            await _photos.SaveAsync(r, c, vm.ImageData, orig, vm.OriginalPhoto.FileName, thumbDataUrl: vm.ThumbData);
        }

        if (snapshot || r.SnapDate == null)
        {
            var s = await _settings.GetAsync();
            r.SnapMumGrFiyat = s.MumGrFiyat;
            r.SnapGumusGrFiyat = s.GumusGrFiyat;
            r.SnapUsdTry = vm.LiveUsdTry > 0 ? vm.LiveUsdTry : null;
            r.SnapGramAltinTl = vm.LiveGramAltinTl > 0 ? vm.LiveGramAltinTl : null;
            r.SnapDate = Dates.Today;
        }
    }

    private static void SyncCustomerCode(Customer c, string? code)
    {
        if (code == null) return;
        var cc = code.Split('-')[0];
        if (c.Code != cc) c.Code = cc;
        // Verilen en büyük numara saklanır (eski düzende LastModelNo, yıllı düzende o yılın sayacı): kayıt silinse bile tekrar verilmez
        CodeService.RaiseCounters(c, new[] { code });
    }
}
