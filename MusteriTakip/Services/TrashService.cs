using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;
using MusteriTakip.Models.ViewModels;

namespace MusteriTakip.Services;

/// <summary>Çöp kutusu: silinenler 30 gün tutulur (Çöp Kutusu sayfası ve Ayarlar → Çöp Kutusu kartı ortak kullanır).</summary>
public class TrashService
{
    public const int Days = 30;
    private readonly AppDbContext _db;
    private readonly ImageService _img;

    private readonly OrderFileService _files;
    private readonly OrderPhotoService _photos;
    private readonly StatementArchiveService _stmts;
    public TrashService(AppDbContext db, ImageService img, OrderFileService files, OrderPhotoService photos, StatementArchiveService stmts) { _db = db; _img = img; _files = files; _photos = photos; _stmts = stmts; }

    /// <summary>30 günü dolanları temizler, kalanları en son silinen üstte döndürür.</summary>
    public async Task<List<TrashItem>> ListAsync()
    {
        await PurgeOldAsync();
        var items = new List<TrashItem>();

        foreach (var c in await _db.Customers.IgnoreQueryFilters().Where(x => x.DeletedAt != null).ToListAsync())
            items.Add(new TrashItem { Type = "customer", Id = c.Id, Title = c.Name, Value = "", DeletedAt = c.DeletedAt!.Value });

        foreach (var r in await _db.OrderRecords.IgnoreQueryFilters().Include(x => x.Customer).Where(x => x.DeletedAt != null).ToListAsync())
            items.Add(new TrashItem { Type = r.IsDebt ? "debt" : "record", Id = r.Id, Title = (r.Customer?.Name ?? "?") + " · " + (r.Code != null ? r.Code + " · " : "") + r.Model, Value = Fmt.Usd(r.Price), DeletedAt = r.DeletedAt!.Value });

        foreach (var p in await _db.Payments.IgnoreQueryFilters().Include(x => x.Customer).Where(x => x.DeletedAt != null).ToListAsync())
            items.Add(new TrashItem { Type = "payment", Id = p.Id, Title = (p.Customer?.Name ?? "?") + " · " + LedgerService.PayDesc(p), Value = Fmt.Usd(p.Amount), DeletedAt = p.DeletedAt!.Value });

        foreach (var e in await _db.Expenses.IgnoreQueryFilters().Where(x => x.DeletedAt != null).ToListAsync())
            items.Add(new TrashItem { Type = "expense", Id = e.Id, Title = LedgerService.ExpenseLabel(e) + (e.Note != null ? " · " + e.Note : ""), Value = Fmt.Tl(e.Amount), DeletedAt = e.DeletedAt!.Value });

        return items.OrderByDescending(i => i.DeletedAt).ToList();
    }

    /// <summary>Geri alır. Hata varsa mesajını döndürür.</summary>
    public async Task<string?> RestoreAsync(string type, int id)
    {
        switch (type)
        {
            case "customer":
                var c = await _db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id);
                if (c != null) c.DeletedAt = null;
                break;
            case "record":
            case "debt":
                var r = await _db.OrderRecords.IgnoreQueryFilters().Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == id);
                if (r != null)
                {
                    if (r.Customer?.DeletedAt != null) return $"“{r.Customer.Name}” müşterisi de silinmiş. Önce müşteriyi geri alın.";
                    r.DeletedAt = null;
                }
                break;
            case "payment":
                var p = await _db.Payments.IgnoreQueryFilters().Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == id);
                if (p != null)
                {
                    if (p.Customer?.DeletedAt != null) return $"“{p.Customer.Name}” müşterisi de silinmiş. Önce müşteriyi geri alın.";
                    p.DeletedAt = null;
                }
                break;
            case "expense":
                var e = await _db.Expenses.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id);
                if (e != null) e.DeletedAt = null;
                break;
        }
        await _db.SaveChangesAsync();
        return null;
    }

    public async Task PurgeAsync(string type, int id)
    {
        switch (type)
        {
            case "customer":
                var c = await _db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id);
                if (c != null)
                {
                    _img.Delete(c.ImagePath);
                    var recs = await _db.OrderRecords.IgnoreQueryFilters().Where(x => x.CustomerId == id).ToListAsync();
                    foreach (var r in recs) { _photos.Delete(PhotoRef.Of(r)); await _files.DeleteForRecordAsync(r.Id); }   // sipariş dosyaları da kalıcı silinir
                    await _stmts.DeleteForCustomerAsync(id);
                    _db.OrderRecords.RemoveRange(recs);
                    _db.Payments.RemoveRange(await _db.Payments.IgnoreQueryFilters().Where(x => x.CustomerId == id).ToListAsync());
                    _db.Customers.Remove(c);
                }
                break;
            case "record":
            case "debt":
                var rr = await _db.OrderRecords.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id);
                if (rr != null) { _photos.Delete(PhotoRef.Of(rr)); await _files.DeleteForRecordAsync(rr.Id); _db.OrderRecords.Remove(rr); }
                break;
            case "payment":
                var p = await _db.Payments.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id);
                if (p != null) _db.Payments.Remove(p);
                break;
            case "expense":
                var e = await _db.Expenses.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id);
                if (e != null) _db.Expenses.Remove(e);
                break;
        }
    }

    /// <summary>30 günden eski (ya da verilen süreden eski) silinenleri kalıcı siler.</summary>
    public async Task PurgeOldAsync(TimeSpan? age = null)
    {
        var limit = DateTime.UtcNow - (age ?? TimeSpan.FromDays(Days));
        var cs = await _db.Customers.IgnoreQueryFilters().Where(x => x.DeletedAt != null && x.DeletedAt <= limit).Select(x => x.Id).ToListAsync();
        foreach (var id in cs) await PurgeAsync("customer", id);
        var rs = await _db.OrderRecords.IgnoreQueryFilters().Where(x => x.DeletedAt != null && x.DeletedAt <= limit).Select(x => x.Id).ToListAsync();
        foreach (var id in rs) await PurgeAsync("record", id);
        var ps = await _db.Payments.IgnoreQueryFilters().Where(x => x.DeletedAt != null && x.DeletedAt <= limit).Select(x => x.Id).ToListAsync();
        foreach (var id in ps) await PurgeAsync("payment", id);
        var es = await _db.Expenses.IgnoreQueryFilters().Where(x => x.DeletedAt != null && x.DeletedAt <= limit).Select(x => x.Id).ToListAsync();
        foreach (var id in es) await PurgeAsync("expense", id);
        await _db.SaveChangesAsync();
    }
}
