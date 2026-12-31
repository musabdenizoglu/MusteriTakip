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
    private readonly OrderPhotoService _photos;
    private readonly OrderFileService _files;
    private readonly SettingsService _settings;
    private readonly PeriodService _period;
    private readonly StatementArchiveService _stmts;

    public CustomersController(AppDbContext db, LedgerService ledger, CodeService codes, ImageService img, SettingsService settings, PeriodService period, OrderPhotoService photos, OrderFileService files, StatementArchiveService stmts)
    {
        _db = db; _ledger = ledger; _codes = codes; _img = img; _settings = settings; _period = period; _photos = photos; _files = files; _stmts = stmts;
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
    public async Task<IActionResult> Create(CustomerFormVm vm, bool fromList = false)
    {
        ViewData["FromList"] = fromList;   // kayıt hatasında form yeniden açılınca bilgi kaybolmasın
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
        // Müşteriler sayfası dışından eklendiyse doğrudan müşterinin Yeni Sipariş sayfası açılır
        if (!fromList) return RedirectToAction("Create", "Orders", new { customerId = c.Id });
        TempData["EditedRec"] = "customer:" + c.Id;   // listede yeni müşterinin satırı balonla birlikte yeşil yanar
        TempData["OpenAfter"] = Url.Action("Create", "Orders", new { customerId = c.Id });   // kısa süre sonra Yeni Sipariş penceresi açılır
        return RedirectToAction(nameof(Index));
    }

    // GET /Customers/Edit/5
    public async Task<IActionResult> Edit(int id)
    {
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return NotFound();
        return View("Form", new CustomerFormVm
        {
            Id = c.Id, Name = c.Name, Phone = c.Phone, Email = c.Email, Code = c.Code, Note = c.Note, ExistingImage = c.ImagePath
        });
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
        if (!ModelState.IsValid) { vm.Id = id; vm.ExistingImage = c.ImagePath; return View("Form", vm); }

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
        await _photos.SyncCustomerAsync(id);   // fotoğraf klasörünün adı müşterinin kodu ve adıdır
        await _files.SyncCustomerAsync(id);    // 3B dosya klasörü de öyle
        await _stmts.SyncCustomerAsync(id);    // ekstre klasörü de öyle
        TempData["Ok"] = "Müşteri bilgileri güncellendi.";
        return RedirectToAction(nameof(Details), new { id });
    }

    // GET /Customers/Details/5?tab=records|cari&kind=Altın&year=2026|all
    public async Task<IActionResult> Details(int id, string? tab, string? kind, string? year)
    {
        if (MobileView.UseMobile(HttpContext)) kind = null;   // telefon sürümünde işlem türü süzgeci yok
        var full = await _ledger.LoadCustomerAsync(id);
        if (full == null) return NotFound();
        // Yıl sonu devri yapıldıysa tablolar seçilen dönemi (varsayılan: açık dönem) ve devir satırlarını gösterir
        var per = await _period.ResolveAsync(year);
        var c = LedgerService.PeriodView(full, per);
        IslemTuru? k = kind switch { "Altın" => IslemTuru.Altin, "Kalıp" => IslemTuru.Kalip, _ => null };
        var totals = LedgerService.CustomerTotals(c, k);
        var all = LedgerService.CustomerTotals(full);

        // WhatsApp hesap özeti (HTML: waMessage) — gönderilmeden önce kartta düzenlenebilir
        var wa = new StringBuilder();
        wa.AppendLine($"Merhaba {full.Name},");
        wa.AppendLine($"{Fmt.Date(Dates.Today)} tarihli hesap özetiniz:");
        wa.AppendLine();
        wa.AppendLine($"Toplam: {Fmt.Usd(all.Ciro)}");
        wa.AppendLine($"Ödenen: {Fmt.Usd(all.Paid)}");
        wa.AppendLine(all.Rest > 0.004m ? $"Kalan borç: {Fmt.Usd(all.Rest)}" : all.Rest < -0.004m ? $"Alacağınız: {Fmt.Usd(-all.Rest)}" : "Borcunuz bulunmamaktadır.");
        if (Math.Abs(all.GoldRest) > 0.0005m) wa.AppendLine($"Kalan altın: {Fmt.Gr(all.GoldRest)}");
        var lastRecs = full.Records.OrderByDescending(r => r.Date).ThenByDescending(r => r.CreatedAt).Take(5).ToList();
        if (lastRecs.Count > 0)
        {
            wa.AppendLine(); wa.AppendLine("Son siparişler:");
            foreach (var r in lastRecs) wa.AppendLine($"• {r.Model} ({Fmt.Date(r.Date)}){(r.Price != null ? " – " + Fmt.Usd(r.Price) : "")}");
        }
        var lastPays = full.Payments.OrderByDescending(p => p.Date).ThenByDescending(p => p.CreatedAt).Take(3).ToList();
        if (lastPays.Count > 0)
        {
            wa.AppendLine(); wa.AppendLine("Son ödemeler:");
            foreach (var p in lastPays)
            {
                var pd = LedgerService.PayDesc(p);
                wa.AppendLine($"• {Fmt.Date(p.Date)} – {PayText(p)}{(string.IsNullOrWhiteSpace(pd) ? "" : " (" + pd + ")")}");
            }
        }
        wa.AppendLine();
        wa.Append("Teşekkür ederiz.");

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
    /// <summary>Ekstre verisi (JPG çizimi için). Seçilenler: ?sel=price:1,payment:2 · Dönem: ?from=2026-01-01&amp;to=2026-03-31 · ikisi de yoksa tüm zamanlar.</summary>
    public async Task<IActionResult> StatementData(int id, string? sel, string? from, string? to)
    {
        var c = await _ledger.LoadCustomerAsync(id);
        if (c == null) return NotFound();
        var st = await _settings.GetAsync();
        var set = string.IsNullOrWhiteSpace(sel) ? null : sel.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        var rows = LedgerService.Statement(c, set == null ? Dates.TryParse(from) : null, set == null ? Dates.TryParse(to) : null, set);
        return Json(new
        {
            shop = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName,
            name = c.Name, code = c.Code, phone = c.Phone,
            rows = rows.Select(r => new { date = Fmt.Date(r.Date), desc = r.Description, debt = r.Debt, pay = r.Pay, bal = r.Balance })
        });
    }

    // Seçilenlerle: /Customers/Statement/5?sel=price:1,payment:2&embed=1
    public async Task<IActionResult> Statement(int id, string? from, string? to, string? sel, bool print = false, bool embed = false, bool all = false)
    {
        ViewData["Embed"] = embed;
        var vm = await StatementVmAsync(id, from, to, sel, all);
        if (vm == null) return NotFound();
        vm.AutoPrint = print;
        return View(vm);
    }

    /// <summary>Ekstrenin PDF dosyası (önizleme için). Arşive burada yazılmaz: yalnız indirilince / gönderilince (StatementsController).</summary>
    public async Task<IActionResult> StatementPdf(int id, string? from, string? to, string? sel, bool all = false)
    {
        var vm = await StatementVmAsync(id, from, to, sel, all);
        return vm == null ? NotFound() : File(Services.StatementPdf.Build(vm), "application/pdf");
    }

    private async Task<StatementVm?> StatementVmAsync(int id, string? from, string? to, string? sel, bool all)
    {
        var c = await _ledger.LoadCustomerAsync(id);
        if (c == null) return null;
        var st = await _settings.GetAsync();
        var f = Dates.TryParse(from);
        var t = Dates.TryParse(to);
        var set = string.IsNullOrWhiteSpace(sel) ? null : sel.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        // Yıl sonu devri yapıldıysa tarih seçilmeyen ekstre açık dönemden başlar (önceki yıllar "Devreden bakiye" satırında)
        // all=true: "Tüm zamanlar" seçildi, ekstre ilk hareketten başlar
        if (!all && f == null && t == null && set == null && from == null && st.ClosedYear is { } cy) f = new DateOnly(cy + 1, 1, 1);
        return new StatementVm
        {
            Customer = c,
            ShopName = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName!,
            From = f,
            To = t,
            Rows = LedgerService.Statement(c, f, t, set),
            Totals = LedgerService.CustomerTotals(c),
            Sel = set == null ? null : sel
        };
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

    /// <summary>WhatsApp kartında girilen numara müşteriye kaydedilir (HTML: waSend). Sayfa yenilenmeden çağrılır.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SavePhone(int id, string? phone)
    {
        var c = await _db.Customers.FindAsync(id);
        if (c == null) return Json(new { ok = false });
        var p = phone?.Trim();
        if (!string.IsNullOrEmpty(p) && p != c.Phone) { c.Phone = p; await _db.SaveChangesAsync(); }
        return Json(new { ok = true, phone = c.Phone });
    }

    /// <summary>
    /// Müşteriyi birleştir (HTML: mergeForm): bu müşterinin bütün siparişleri, borçları ve ödemeleri
    /// seçilen müşteriye taşınır; boş kalan müşteri kaydı çöp kutusuna gider. Sayfa yenilenmeden çağrılır (JSON döner).
    /// </summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Merge(int id, string? target)
    {
        using var _ = await CodeService.LockAsync();
        var src = await _db.Customers.Include(c => c.ModelCounters).FirstOrDefaultAsync(c => c.Id == id);
        if (src == null) return Json(new { ok = false, msg = "Müşteri bulunamadı." });
        var name = Fmt.Upper(target);
        if (name == "") return Json(new { ok = false, msg = "Lütfen birleştirilecek müşteriyi seçin." });
        var dst = await _db.Customers.Include(c => c.ModelCounters).FirstOrDefaultAsync(c => c.Id != id && c.Name == name);
        if (dst == null) return Json(new { ok = false, msg = "Bu isimde başka bir müşteri yok. Listeden seçin." });

        // Çöp kutusundakiler de taşınır: kaynak müşteri kalıcı silinirken onlar da silinmesin
        var recs = await _db.OrderRecords.IgnoreQueryFilters().Where(r => r.CustomerId == id).ToListAsync();
        var pays = await _db.Payments.IgnoreQueryFilters().Where(p => p.CustomerId == id).ToListAsync();
        recs.ForEach(r => r.CustomerId = dst.Id);
        pays.ForEach(p => p.CustomerId = dst.Id);
        // Siparişlerin kodu değişmez. Numara sayaçlarında büyük olan geçerli olur: kaynakta verilmiş (silinmiş olsa bile) numara tekrar verilmez
        if (src.LastModelNo > (dst.LastModelNo ?? 0)) dst.LastModelNo = src.LastModelNo;
        foreach (var x in src.ModelCounters) CodeService.RaiseCounter(dst, x.Year, x.LastNo);
        CodeService.RaiseCounters(dst, recs.Select(r => r.Code));
        // Hedefte boş olan iletişim bilgileri kaynaktan tamamlanır
        if (string.IsNullOrWhiteSpace(dst.Phone) && !string.IsNullOrWhiteSpace(src.Phone)) dst.Phone = src.Phone;
        if (string.IsNullOrWhiteSpace(dst.Email) && !string.IsNullOrWhiteSpace(src.Email)) dst.Email = src.Email;
        if (string.IsNullOrWhiteSpace(dst.Note) && !string.IsNullOrWhiteSpace(src.Note)) dst.Note = src.Note;
        if (dst.ImagePath == null && src.ImagePath != null) { dst.ImagePath = src.ImagePath; src.ImagePath = null; }
        src.DeletedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _photos.SyncCustomerAsync(dst.Id);   // taşınan siparişlerin fotoğrafları da hedefin klasörüne geçer
        await _files.SyncCustomerAsync(dst.Id);
        await _stmts.MergeAsync(src.Id, dst.Id);
        TempData["Ok"] = $"“{src.Name}” kayıtları “{dst.Name}” müşterisine taşındı.";
        return Json(new { ok = true, url = Url.Action(nameof(Details), new { id = dst.Id }) });
    }

    /// <summary>WhatsApp özetindeki ödeme tutarı: altın ödemesinde gram, diğerlerinde ödenen tutar ($).</summary>
    static string PayText(Payment p) => p.PayType == OdemeTuru.Gram ? Fmt.Gr(p.Gram) + " altın" : Fmt.Usd(p.Amount);

    /// <summary>Ad yazarken öneri (datalist / otomatik tamamlama).</summary>
    [HttpGet]
    public async Task<IActionResult> Names() =>
        Json(await _db.Customers.OrderBy(c => c.Name).Select(c => new { c.Id, c.Name, c.Code }).ToListAsync());
}
