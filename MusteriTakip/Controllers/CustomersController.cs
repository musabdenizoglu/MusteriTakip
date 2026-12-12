using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Models.ViewModels;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

public class CustomersController : Controller
{
    private readonly AppDbContext _db;
    private readonly LedgerService _ledger;
    private readonly CodeService _codes;
    private readonly ImageService _img;
    private readonly SettingsService _settings;
    private readonly PeriodService _period;

    public CustomersController(AppDbContext db, LedgerService ledger, CodeService codes, ImageService img, SettingsService settings, PeriodService period)
    {
        _db = db; _ledger = ledger; _codes = codes; _img = img; _settings = settings; _period = period;
    }

    // GET /Customers
    public async Task<IActionResult> Index(string? q, string? sort)
    {
        var customers = await _ledger.LoadCustomersAsync();
        // Arama: ad, kod, telefon, e-posta, son işlem tarihi; virgülle ayrılan terimlerin hepsi geçmeli
        var items = customers
            .Select(c =>
            {
                var t = LedgerService.CustomerTotals(c);
                var dates = c.Records.Select(r => r.Date).Concat(c.Payments.Select(p => p.Date)).ToList();
                return new CustomerListItem { Customer = c, Rest = t.Rest, GoldRest = t.GoldRest, LastDate = dates.Count > 0 ? dates.Max() : null };
            })
            .Where(x => CustomerListItem.MatchesAll(CustomerListItem.SearchText(x), q))
            .ToList()
            .AsEnumerable();
        items = sort switch
        {
            "az" => items.OrderBy(x => x.Customer.Name, StringComparer.Create(Fmt.Tr, false)),
            "debt" => items.OrderByDescending(x => x.Rest),
            "last" => items.OrderByDescending(x => x.LastDate ?? DateOnly.MinValue),
            _ => items.OrderBy(x => x.Customer.CreatedAt).ThenBy(x => x.Customer.Id) // HTML: kayıt sırası
        };
        var trash = await _db.Customers.IgnoreQueryFilters().CountAsync(c => c.DeletedAt != null)
                  + await _db.OrderRecords.IgnoreQueryFilters().CountAsync(r => r.DeletedAt != null)
                  + await _db.Payments.IgnoreQueryFilters().CountAsync(p => p.DeletedAt != null)
                  + await _db.Expenses.IgnoreQueryFilters().CountAsync(e => e.DeletedAt != null);
        return View(new CustomerListVm { Items = items.ToList(), Search = q, Sort = sort, TrashCount = trash, TotalCount = customers.Count });
    }

    // GET /Customers/SearchData — üst çubuktaki genel arama (gsearch) için müşteri + sipariş listesi
    [HttpGet]
    public async Task<IActionResult> SearchData()
    {
        var customers = await _db.Customers.AsNoTracking()
            .Select(c => new { id = c.Id, name = c.Name, code = c.Code, phone = c.Phone })
            .ToListAsync();
        var rows = await _db.OrderRecords.AsNoTracking()
            .Select(r => new { r.Id, r.CustomerId, r.Model, r.Code, r.Note, r.Date, r.EditedAt, r.Price, r.ImagePath })
            .ToListAsync();
        // edited: değiştirme tarihi, yerel saate çevrilmiş arama metni ("gg.aa.yyyy yyyy-aa-gg")
        var records = rows.Select(r => new { id = r.Id, cid = r.CustomerId, model = r.Model, code = r.Code, note = r.Note, date = r.Date, edited = Fmt.EditSearch(r.EditedAt), price = r.Price, image = r.ImagePath });
        return Json(new { customers, records });
    }

    // GET /Customers/Create
    public IActionResult Create() => View("Form", new CustomerFormVm());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CustomerFormVm vm)
    {
        var name = Fmt.Upper(vm.Name);
        if (name != "" && await _db.Customers.AnyAsync(c => c.Name == name))
            ModelState.AddModelError(nameof(vm.Name), "Bu müşteri zaten kayıtlı.");
        var (code, err) = await _codes.MakeCustomerCodeAsync(vm.Code, name, null);
        if (err != null) ModelState.AddModelError(nameof(vm.Code), err);
        // Telefon ya da e-postadan en az biri dolu olmalı
        if (string.IsNullOrWhiteSpace(vm.Phone) && string.IsNullOrWhiteSpace(vm.Email))
            ModelState.AddModelError(nameof(vm.Phone), "Telefon ya da e-postadan en az birini doldurun.");
        if (!ModelState.IsValid) return View("Form", vm);

        var c = new Customer
        {
            Name = name,
            Phone = vm.Phone?.Trim(),
            Email = vm.Email?.Trim(),
            Code = code,
            Note = vm.Note?.Trim(),
            CreatedAt = DateTime.UtcNow,
            ImagePath = await _img.SaveDataUrlAsync(vm.ImageData, "customers")
        };
        if (vm.OpeningBalance > 0)
        {
            c.Records.Add(new OrderRecord
            {
                Model = string.IsNullOrWhiteSpace(vm.OpeningDesc) ? "Açılış (Eski) bakiyesi" : vm.OpeningDesc.Trim(),
                IsDebt = true,
                IsOpening = true,
                Code = code != null ? code + "-Eski B." : null,
                Date = Dates.Today,
                Price = Math.Round(vm.OpeningBalance.Value, 2),
                CreatedAt = DateTime.UtcNow
            });
        }
        _db.Customers.Add(c);
        await _db.SaveChangesAsync();
        TempData["Ok"] = $"{c.Name} kaydedildi.";
        // HTML'deki gibi: kayıttan sonra müşterinin sayfası ve Yeni Sipariş açılır
        return RedirectToAction("Create", "Orders", new { customerId = c.Id });
    }

    // GET /Customers/Edit/5
    public async Task<IActionResult> Edit(int id)
    {
        var c = await _ledger.LoadCustomerAsync(id);   // kayıtlar ve ödemeler: formda kalan bakiye gösterilir
        if (c == null) return NotFound();
        return View("Form", new CustomerFormVm
        {
            Id = c.Id, Name = c.Name, Phone = c.Phone, Email = c.Email, Code = c.Code, Note = c.Note, ExistingImage = c.ImagePath,
            Portal = PortalOf(c)
        });
    }

    private static PortalSettingsVm PortalOf(Customer c) => new()
    {
        CustomerId = c.Id,
        LimitUsd = c.PortalLimitUsd,
        LimitGold = c.PortalLimitGold,
        RestUsd = LedgerService.CustomerTotals(c).Rest,
        RestGold = LedgerService.CustomerTotals(c).GoldRest,
        Enabled = c.PortalEnabled,
        Records = c.PortalRecords,
        RecordsBasic = c.PortalRecordsBasic,
        Movements = c.PortalMovements,
        Statement = c.PortalStatement,
        HasPassword = !string.IsNullOrEmpty(c.PasswordHash),
        HasPhone = (c.Phone ?? "").Count(char.IsDigit) >= 4,
        LastLogin = c.PortalLastLogin
    };

    /// <summary>Müşteri girişi ayarları: erişim, yetkiler, şifre belirleme / sıfırlama.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Portal(int id, PortalSettingsVm vm)
    {
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return NotFound();
        var pw = vm.NewPassword?.Trim();
        if (!string.IsNullOrEmpty(pw) && pw.Length < 4)
        {
            TempData["Error"] = "Müşteri şifresi en az 4 karakter olmalı.";
            return RedirectToAction(nameof(Details), new { id });
        }
        c.PortalEnabled = vm.Enabled;
        // İkisi birden işaretlenirse sınırlı görünüm geçerli olur (daha az bilgi gösteren)
        c.PortalRecordsBasic = vm.RecordsBasic;
        c.PortalRecords = vm.Records && !vm.RecordsBasic;
        c.PortalMovements = vm.Movements;
        c.PortalStatement = vm.Statement;
        // Bakiye limitleri: boş, 0 ya da eksi = sınır yok
        c.PortalLimitUsd = vm.LimitUsd is > 0 ? Math.Round(vm.LimitUsd.Value, 2) : null;
        c.PortalLimitGold = vm.LimitGold is > 0 ? Math.Round(vm.LimitGold.Value, 3) : null;
        string msg = "Müşteri girişi ayarları kaydedildi.";
        if (!string.IsNullOrEmpty(pw))
        {
            c.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<Customer>().HashPassword(c, pw);
            msg = "Müşteri şifresi belirlendi, ayarlar kaydedildi.";
        }
        else if (vm.ClearPassword)
        {
            c.PasswordHash = null;
            msg = "Müşteri şifresi sıfırlandı; müşteri 1234 ile girip yeni şifre oluşturacak.";
        }
        await _db.SaveChangesAsync();
        TempData["Ok"] = msg;
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, CustomerFormVm vm)
    {
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return NotFound();
        var name = Fmt.Upper(vm.Name);
        if (name != "" && await _db.Customers.AnyAsync(x => x.Name == name && x.Id != id))
            ModelState.AddModelError(nameof(vm.Name), "Bu isimde başka bir müşteri var.");
        var (code, err) = await _codes.MakeCustomerCodeAsync(string.IsNullOrWhiteSpace(vm.Code) ? c.Code : vm.Code, name, id);
        if (err != null) ModelState.AddModelError(nameof(vm.Code), err);
        if (!ModelState.IsValid) { vm.Id = id; vm.ExistingImage = c.ImagePath; vm.Portal = PortalOf(await _ledger.LoadCustomerAsync(id) ?? c); return View("Form", vm); }

        c.Name = name;
        c.Phone = vm.Phone?.Trim();
        c.Email = vm.Email?.Trim();
        c.Code = code;
        c.Note = vm.Note?.Trim();
        if (vm.RemoveImage || !string.IsNullOrEmpty(vm.ImageData))
        {
            _img.Delete(c.ImagePath);
            c.ImagePath = vm.RemoveImage ? null : await _img.SaveDataUrlAsync(vm.ImageData, "customers");
        }
        await _db.SaveChangesAsync();
        TempData["Ok"] = "Müşteri bilgileri güncellendi.";
        return RedirectToAction(nameof(Details), new { id });
    }

    // GET /Customers/Details/5?tab=records|cari&kind=Altın&year=2026|all
    public async Task<IActionResult> Details(int id, string? tab, string? kind, string? year)
    {
        var full = await _ledger.LoadCustomerAsync(id);
        if (full == null) return NotFound();
        // Sene sonu devri yapıldıysa tablolar seçilen dönemi (varsayılan: açık dönem) ve devir satırlarını gösterir
        var per = await _period.ResolveAsync(year);
        var c = LedgerService.PeriodView(full, per);
        IslemTuru? k = kind switch { "Altın" => IslemTuru.Altin, "Kalıp" => IslemTuru.Kalip, _ => null };
        var totals = LedgerService.CustomerTotals(c, k);
        var all = LedgerService.CustomerTotals(full);

        var wa = new StringBuilder();
        wa.AppendLine($"Sayın {c.Name},");
        wa.AppendLine($"Hesap özetiniz ({Fmt.Date(Dates.Today)}):");
        wa.AppendLine($"Toplam: {Fmt.Usd(all.Ciro)}");
        wa.AppendLine($"Ödenen: {Fmt.Usd(all.Paid)}");
        wa.AppendLine($"Kalan: {Fmt.Usd(all.Rest)}");
        if (Math.Abs(all.GoldRest) > 0.0005m) wa.AppendLine($"Kalan altın: {Fmt.Gr(all.GoldRest)}");
        wa.Append("Teşekkürler.");

        return View(new CustomerDetailsVm
        {
            Customer = c,
            Totals = totals,
            KindFilter = kind,
            Tab = tab == "cari" ? "cari" : "records",
            Records = c.Records.Where(r => !r.IsDebt).OrderByDescending(r => r.Date).ThenByDescending(r => r.CreatedAt).ToList(),
            History = LedgerService.Movements(new[] { c }, null).Where(m => k == null || m.Kind == k || m.Kind == null).ToList(),
            WhatsAppText = wa.ToString(),
            Full = full,
            Period = per
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveNote(int id, string? note)
    {
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return NotFound();
        c.Note = note?.Trim();
        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Müşteriyi çöp kutusuna taşır (30 gün içinde geri alınabilir).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return NotFound();
        c.DeletedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        TempData["Ok"] = $"{c.Name} çöp kutusuna taşındı.";
        TempData["Undo"] = "customer:" + c.Id;
        return RedirectToAction(nameof(Index));
    }

    // GET /Customers/Statement/5?from=2026-01-01&to=2026-12-31
    /// <summary>Seçilen hareketlerin ekstresi (JPG çizimi için): /Customers/StatementData/5?sel=price:1,payment:2</summary>
    public async Task<IActionResult> StatementData(int id, string? sel)
    {
        var c = await _ledger.LoadCustomerAsync(id);
        if (c == null) return NotFound();
        var st = await _settings.GetAsync();
        var set = (sel ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        var rows = LedgerService.Statement(c, null, null, set);
        return Json(new
        {
            shop = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName,
            name = c.Name, code = c.Code, phone = c.Phone,
            rows = rows.Select(r => new { date = Fmt.Date(r.Date), desc = r.Description, debt = r.Debt, pay = r.Pay, bal = r.Balance })
        });
    }

    // Seçilenlerle: /Customers/Statement/5?sel=price:1,payment:2&embed=1
    public async Task<IActionResult> Statement(int id, string? from, string? to, string? sel, bool print = false, bool embed = false)
    {
        ViewData["Embed"] = embed;
        var c = await _ledger.LoadCustomerAsync(id);
        if (c == null) return NotFound();
        var st = await _settings.GetAsync();
        var f = Dates.TryParse(from);
        var t = Dates.TryParse(to);
        var set = string.IsNullOrWhiteSpace(sel) ? null : sel.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        // Sene sonu devri yapıldıysa tarih seçilmeyen ekstre açık dönemden başlar (önceki yıllar "Devreden bakiye" satırında)
        if (f == null && t == null && set == null && from == null && st.ClosedYear is { } cy) f = new DateOnly(cy + 1, 1, 1);
        return View(new StatementVm
        {
            Customer = c,
            ShopName = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName!,
            From = f,
            To = t,
            Rows = LedgerService.Statement(c, f, t, set),
            Totals = LedgerService.CustomerTotals(c),
            Sel = set == null ? null : sel,
            AutoPrint = print
        });
    }

    /// <summary>Hesap hareketlerinde seçilen sipariş/borç ve ödemeleri topluca çöp kutusuna taşır.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteMovements(int id, string[] keys)
    {
        int Id(string k, string pre) => k.StartsWith(pre) && int.TryParse(k[pre.Length..], out var v) ? v : 0;
        var recIds = keys.Select(k => Id(k, "price:")).Where(v => v > 0).ToList();
        var payIds = keys.Select(k => Id(k, "payment:")).Where(v => v > 0).ToList();
        var now = DateTime.UtcNow;
        var recs = await _db.OrderRecords.Where(r => r.CustomerId == id && recIds.Contains(r.Id)).ToListAsync();
        var pays = await _db.Payments.Where(p => p.CustomerId == id && payIds.Contains(p.Id)).ToListAsync();
        recs.ForEach(r => r.DeletedAt = now);
        pays.ForEach(p => p.DeletedAt = now);
        await _db.SaveChangesAsync();
        var n = recs.Count + pays.Count;
        if (n > 0) TempData["Ok"] = $"{n} kayıt çöp kutusuna taşındı.";
        if (n > 0) TempData["Undo"] = string.Join(",", recs.Select(r => "record:" + r.Id).Concat(pays.Select(p => "payment:" + p.Id)));
        return RedirectToAction(nameof(Details), new { id, tab = "cari" });
    }

    /// <summary>Ad yazarken öneri (datalist / otomatik tamamlama).</summary>
    [HttpGet]
    public async Task<IActionResult> Names() =>
        Json(await _db.Customers.OrderBy(c => c.Name).Select(c => new { c.Id, c.Name, c.Code }).ToListAsync());
}
