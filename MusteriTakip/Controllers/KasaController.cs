using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Helpers;
using MusteriTakip.Models.ViewModels;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Genel Kasa: tüm sipariş, borç, ödeme ve gider hareketleri.</summary>
public class KasaController : Controller
{
    private readonly LedgerService _ledger;
    private readonly SettingsService _settings;
    private readonly MusteriTakip.Data.AppDbContext _db;
    private readonly PeriodService _period;
    public KasaController(LedgerService ledger, SettingsService settings, MusteriTakip.Data.AppDbContext db, PeriodService period) { _ledger = ledger; _settings = settings; _db = db; _period = period; }

    // ---------------- Seçilen kasa hareketleri: ekstre / silme (HTML: kasaStatement, deleteKasaSelected) ----------------

    static HashSet<string> Keys(string? sel) =>
        (sel ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();

    /// <summary>Seçilenlerin müşterileri; tek müşteriyse o, birden çoksa "Seçili kayıtlar (n müşteri)".</summary>
    private async Task<(List<MusteriTakip.Models.Customer> cs, MusteriTakip.Models.Customer head, bool multi)> SelCustomersAsync(HashSet<string> set)
    {
        var all = await _ledger.LoadCustomersAsync();
        var cs = all.Where(c => c.Records.Any(r => set.Contains("price:" + r.Id)) || c.Payments.Any(p => set.Contains("payment:" + p.Id))).ToList();
        var multi = cs.Count > 1;
        var head = cs.Count == 1 ? cs[0] : new MusteriTakip.Models.Customer { Name = $"Seçili kayıtlar ({cs.Count} müşteri)" };
        return (cs, head, multi);
    }

    /// <summary>Eski ekstre sayfasının adresi: aynı ekstrenin PDF'i açılır.</summary>
    public IActionResult Statement(string? sel) => RedirectToAction(nameof(StatementPdf), new { sel });

    /// <summary>Seçilenlerin ekstresi: PDF ya da (jpg) resim. Önizleme içindir, arşive burada yazılmaz.</summary>
    public async Task<IActionResult> StatementPdf(string? sel, bool jpg = false)
    {
        var set = Keys(sel);
        var (cs, head, _) = await SelCustomersAsync(set);
        var st = await _settings.GetAsync();
        return this.StatementFile(StatementBuilder.Build(cs, head, st.ShopName, null, null, set), jpg);
    }

    /// <summary>Seçilenlerin müşterisi (önizlemedeki dosya adı, WhatsApp, mail ve arşiv için). Birden çok müşteride id 0: arşiv ve mail yoktur.</summary>
    public async Task<IActionResult> StatementCust(string? sel)
    {
        var (_, head, multi) = await SelCustomersAsync(Keys(sel));
        return Json(new { id = multi ? 0 : head.Id, name = head.Name, code = head.Code, wa = multi ? "" : Fmt.WaPhone(head.Phone), email = multi ? "" : head.Email });
    }

    static List<int> Ids(string[] keys, string pre) =>
        keys.Where(k => k.StartsWith(pre)).Select(k => int.TryParse(k[pre.Length..], out var v) ? v : 0).Where(v => v > 0).Distinct().ToList();

    /// <summary>Telefondaki seçimin (mobile-pick.js) güncel hâli: türü, müşterisi ve adı. Seçim sayfalar arasında taşındığı için
    /// arada silinmiş (ya da müşterisi silinmiş) kayıtlar listede dönmez; birleştirilen müşterinin yeni adı gelir.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SelectedInfo(string[] keys)
    {
        var (recIds, payIds, expIds) = (Ids(keys, "price:"), Ids(keys, "payment:"), Ids(keys, "expense:"));
        var recs = await _db.OrderRecords.AsNoTracking().Where(r => recIds.Contains(r.Id) && r.Customer!.DeletedAt == null)
            .Select(r => new { r.Id, r.IsDebt, r.CustomerId, r.Customer!.Name }).ToListAsync();
        var pays = await _db.Payments.AsNoTracking().Where(p => payIds.Contains(p.Id) && p.Customer!.DeletedAt == null)
            .Select(p => new { p.Id, p.CustomerId, p.Customer!.Name }).ToListAsync();
        var exps = await _db.Expenses.AsNoTracking().Where(e => expIds.Contains(e.Id)).Select(e => e.Id).ToListAsync();
        return Json(recs.Select(r => new { k = "price:" + r.Id, t = r.IsDebt ? "debt" : "order", c = r.CustomerId, n = r.Name })
            .Concat(pays.Select(p => new { k = "payment:" + p.Id, t = "payment", c = p.CustomerId, n = p.Name }))
            .Concat(exps.Select(id => new { k = "expense:" + id, t = "expense", c = 0, n = "" })));
    }

    /// <summary>Seçilen sipariş, borç, ödeme ve giderleri tek kayıtta çöp kutusuna taşır (hepsi ya da hiçbiri).
    /// Masaüstü Kasa'da gider seçilemez; gider yalnız telefondaki seçimden gelir.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSelected(string[] keys, string? returnUrl)
    {
        var (recIds, payIds, expIds) = (Ids(keys, "price:"), Ids(keys, "payment:"), Ids(keys, "expense:"));
        var now = DateTime.UtcNow;
        var recs = await _db.OrderRecords.Where(r => recIds.Contains(r.Id)).ToListAsync();
        var pays = await _db.Payments.Where(p => payIds.Contains(p.Id)).ToListAsync();
        var exps = await _db.Expenses.Where(e => expIds.Contains(e.Id)).ToListAsync();
        recs.ForEach(r => r.DeletedAt = now);
        pays.ForEach(p => p.DeletedAt = now);
        exps.ForEach(e => e.DeletedAt = now);
        await _db.SaveChangesAsync();
        var n = recs.Count + pays.Count + exps.Count;
        if (n > 0) TempData["Ok"] = $"{n} kayıt çöp kutusuna taşındı.";
        if (n > 0) TempData["Undo"] = string.Join(",", recs.Select(r => "record:" + r.Id).Concat(pays.Select(p => "payment:" + p.Id)).Concat(exps.Select(e => "expense:" + e.Id)));
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Index(string? q, string? period, string? year)
    {
        var per = await _period.ResolveAsync(year);
        var (items, totals) = await LoadAsync(q, period, per);
        var vm = new KasaVm
        {
            Totals = totals,
            Items = items,
            Search = q,
            Period = period,
            Filtered = !string.IsNullOrWhiteSpace(q) || !string.IsNullOrEmpty(period),
            SumDebt = items.Where(i => i.Type is MovementType.Order or MovementType.Debt).Sum(i => i.AmountUsd),
            SumPay = items.Where(i => i.Type == MovementType.Payment).Sum(i => i.CashUsd),
            SumExpense = items.Where(i => i.Type == MovementType.Expense).Sum(i => i.AmountUsd),
            Year = per,
            CarryRows = LedgerService.KasaCarryRows(totals, per)
        };
        return View(vm);
    }

    /// <summary>Hareketleri Excel dosyasına aktar (filtre uygulanmış hali).</summary>
    public async Task<IActionResult> Excel(string? q, string? period, string? year)
    {
        var (items, _) = await LoadAsync(q, period, await _period.ResolveAsync(year));
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Hareketler");
        string[] head = { "Tarih", "Tür", "Müşteri / Gider", "Kod", "Açıklama", "Tutar ($)", "Kasaya giren ($)", "TL (₺)", "Altın (gr)" };
        for (int i = 0; i < head.Length; i++) ws.Cell(1, i + 1).Value = head[i];
        ws.Row(1).Style.Font.Bold = true;
        int r = 2;
        foreach (var m in items)
        {
            ws.Cell(r, 1).Value = m.Date.ToDateTime(TimeOnly.MinValue);
            ws.Cell(r, 1).Style.DateFormat.Format = "dd.mm.yyyy";
            ws.Cell(r, 2).Value = m.TypeText;
            ws.Cell(r, 3).Value = m.CustomerName;
            ws.Cell(r, 4).Value = m.Code ?? "";
            ws.Cell(r, 5).Value = m.Description;
            ws.Cell(r, 6).Value = (double)(m.Type == MovementType.Expense ? -m.AmountUsd : m.AmountUsd);
            ws.Cell(r, 7).Value = (double)m.CashUsd;
            if (m.AmountTl.HasValue) ws.Cell(r, 8).Value = (double)m.AmountTl.Value;
            ws.Cell(r, 9).Value = (double)m.Gold;
            r++;
        }
        ws.Range(2, 6, Math.Max(2, r), 8).Style.NumberFormat.Format = "#,##0.00";
        ws.Range(2, 9, Math.Max(2, r), 9).Style.NumberFormat.Format = "#,##0.000";
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"kasa-hareketleri-{Dates.Today:yyyy-MM-dd}.xlsx");
    }

    private async Task<(List<Movement> items, KasaTotals totals)> LoadAsync(string? q, string? period, PeriodSel per)
    {
        var customers = await _ledger.LoadCustomersAsync();
        var expenses = await _ledger.LoadExpensesAsync();
        var totals = LedgerService.Kasa(customers, expenses, per);
        // Yıl sonu devri yapıldıysa yalnız seçilen dönemin hareketleri (devir satırları ayrıca: KasaCarryRows)
        IEnumerable<Movement> items = LedgerService.Movements(customers, expenses).Where(m => per.Contains(m.Date));

        var range = Dates.Period(period);
        if (range != null) items = items.Where(m => m.Date >= range.Value.from && m.Date <= range.Value.to);

        if (!string.IsNullOrWhiteSpace(q))
        {
            var terms = q.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(t => t.ToLower(Fmt.Tr)).ToList();
            items = items.Where(m => terms.Any(t =>
                m.CustomerName.ToLower(Fmt.Tr).Contains(t) ||
                m.Description.ToLower(Fmt.Tr).Contains(t) ||
                (m.Code ?? "").ToLower(Fmt.Tr).Contains(t) ||
                m.TypeText.ToLower(Fmt.Tr).Contains(t) ||
                Fmt.Date(m.Date).Contains(t)));
        }
        return (items.ToList(), totals);
    }
}
