using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Çöp kutusu: silinenler 30 gün tutulur, geri alınabilir ya da kalıcı silinir.</summary>
public class TrashController : Controller
{
    private readonly AppDbContext _db;
    private readonly TrashService _trash;

    public TrashController(AppDbContext db, TrashService trash) { _db = db; _trash = trash; }

    public async Task<IActionResult> Index() => View(await _trash.ListAsync());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(string type, int id, string? returnUrl)
    {
        var err = await _trash.RestoreAsync(type, id);
        if (err != null) TempData["Error"] = err; else TempData["Ok"] = "Geri alındı.";
        return Back(returnUrl);
    }

    /// <summary>Silme sonrası alttaki "Geri al" çubuğu: az önce silinenleri (customer:1,record:2…) geri getirir, aynı sayfaya döner.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Undo(string items, string? returnUrl)
    {
        var keys = (items ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        List<int> Ids(string pre) => keys.Where(k => k.StartsWith(pre + ":")).Select(k => int.TryParse(k[(pre.Length + 1)..], out var v) ? v : 0).Where(v => v > 0).ToList();
        var cs = Ids("customer"); var rs = Ids("record"); var ps = Ids("payment"); var es = Ids("expense");
        foreach (var c in await _db.Customers.IgnoreQueryFilters().Where(x => cs.Contains(x.Id)).ToListAsync()) c.DeletedAt = null;
        foreach (var r in await _db.OrderRecords.IgnoreQueryFilters().Where(x => rs.Contains(x.Id)).ToListAsync()) r.DeletedAt = null;
        foreach (var p in await _db.Payments.IgnoreQueryFilters().Where(x => ps.Contains(x.Id)).ToListAsync()) p.DeletedAt = null;
        foreach (var e in await _db.Expenses.IgnoreQueryFilters().Where(x => es.Contains(x.Id)).ToListAsync()) e.DeletedAt = null;
        await _db.SaveChangesAsync();
        TempData["Ok"] = "Geri alındı.";
        if (cs.Count == 1 && keys.Length == 1) return RedirectToAction("Details", "Customers", new { id = cs[0] });
        return Back(returnUrl);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Purge(string type, int id, string? returnUrl)
    {
        await _trash.PurgeAsync(type, id);
        await _db.SaveChangesAsync();
        TempData["Ok"] = "Kalıcı olarak silindi.";
        TempData["Del"] = "1";   // silme bildirimi: kırmızı balon
        return Back(returnUrl);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public new async Task<IActionResult> Empty(string? returnUrl)
    {
        await _trash.PurgeOldAsync(TimeSpan.Zero);
        TempData["Ok"] = "Çöp kutusu boşaltıldı.";
        TempData["Del"] = "1";   // silme bildirimi: kırmızı balon
        return Back(returnUrl);
    }

    IActionResult Back(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction(nameof(Index));
}
