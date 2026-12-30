using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Services;

namespace MusteriTakip.Data;

/// <summary>
/// Kaydedilen sipariş, borç, ödeme, gider ve müşteri değişikliklerini hareket kaydı olarak aynı kayıtla birlikte yazar
/// (HTML sürümündeki diffCustomers / diffExpenses'in karşılığı). Müşteri girişi alanları (yetkiler, şifre, son giriş)
/// burada yazılmaz; onları Müşteri Yönetimi ve giriş sayfası kendisi anlamlı cümlelerle kaydeder.
/// </summary>
public class ActivityInterceptor : SaveChangesInterceptor
{
    private readonly IHttpContextAccessor _http;
    /// <summary>Tek kayıtta bundan fazla değişiklik varsa (yedek yükleme, arşiv, sıfırlama) tek satır yazılır.</summary>
    private const int BulkLimit = 200;

    public ActivityInterceptor(IHttpContextAccessor http) { _http = http; }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Collect(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Collect(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Collect(DbContext? ctx)
    {
        if (ctx is not AppDbContext db) return;
        try
        {
            var entries = db.ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted && e.Entity is not ActivityLog)
                .ToList();
            if (entries.Count == 0) return;

            var logs = new List<(string cat, string text, int? cust)>();
            foreach (var e in entries)
            {
                var x = Describe(e);
                if (x != null) logs.Add(x.Value);
            }
            if (logs.Count == 0) return;

            var (who, user) = ActivityService.Actor(_http.HttpContext?.User);
            var now = DateTime.UtcNow;
            if (logs.Count > BulkLimit)
                logs = new() { (ActivityCat.Other, $"{logs.Count} kayıt toplu olarak değişti (yedek / arşiv yükleme ya da sıfırlama)", null) };
            foreach (var (cat, text, cust) in logs)
                db.ActivityLogs.Add(new ActivityLog
                {
                    At = now, Who = who, UserName = ActivityService.Cut(user, 120),
                    CustomerId = cust is > 0 ? cust : null, Category = cat, Text = ActivityService.Cut(text, 500) ?? ""
                });
        }
        catch
        {
            // Kayıt yazılamasa da asıl işlem engellenmez
        }
    }

    /// <summary>Silindi mi / geri alındı mı (DeletedAt değişimi)?</summary>
    private static string Verb(EntityEntry e, string added, string edited)
    {
        if (e.State == EntityState.Added) return added;
        if (e.State == EntityState.Deleted) return "kalıcı olarak silindi";
        var p = e.Properties.FirstOrDefault(x => x.Metadata.Name == "DeletedAt");
        if (p != null && p.IsModified)
        {
            if (p.OriginalValue == null && p.CurrentValue != null) return "silindi (çöp kutusuna taşındı)";
            if (p.OriginalValue != null && p.CurrentValue == null) return "çöp kutusundan geri alındı";
        }
        return edited;
    }

    /// <summary>Gerçekten değişen alan var mı (yalnız belirtilen alanlar değiştiyse yok sayılır)?</summary>
    private static bool ChangedExcept(EntityEntry e, Func<string, bool> ignore) =>
        e.Properties.Any(p => p.IsModified && !ignore(p.Metadata.Name) && !Equals(p.OriginalValue, p.CurrentValue));

    private static (string, string, int?)? Describe(EntityEntry e)
    {
        switch (e.Entity)
        {
            case OrderRecord r:
            {
                // Paylaşım alanları (özel link, açılma sayacı) ve harici link ayrıca, kendi metniyle kaydedilir (📎 kartı)
                if (e.State == EntityState.Modified && !ChangedExcept(e, n => n is "UpdatedAt" or "DownloadUrl" or "DownloadName" || n.StartsWith("Share"))) return null;
                var what = r.IsDebt ? (r.IsOpening ? "Açılış bakiyesi" : "Borç") : "Sipariş";
                var v = Verb(e, "eklendi", "düzenlendi");
                return (ActivityCat.Order, $"{what} {v}: {RecTxt(r)}", r.CustomerId);
            }
            case Payment p:
            {
                if (e.State == EntityState.Modified && !ChangedExcept(e, _ => false)) return null;
                return (ActivityCat.Payment, $"Ödeme {Verb(e, "eklendi", "düzenlendi")}: {PayTxt(p)}", p.CustomerId);
            }
            case Expense x:
            {
                if (e.State == EntityState.Modified && !ChangedExcept(e, _ => false)) return null;
                return (ActivityCat.Expense, $"Gider {Verb(e, "eklendi", "düzenlendi")}: {ExpTxt(x)}", null);
            }
            case Customer c:
            {
                // Müşteri girişi alanları (yetkiler, şifre, son giriş) ayrıca ve daha açık yazılır
                // LastModelNo: eski düzenin model numarası sayacı (sipariş kaydında / yıl sonu devrinde kendiliğinden güncellenir)
                if (e.State == EntityState.Modified && !ChangedExcept(e, n => n.StartsWith("Portal") || n == "PasswordHash" || n == "LastModelNo" || n.StartsWith("Login"))) return null;
                var v = Verb(e, "eklendi", "bilgileri değişti");
                return (ActivityCat.Customer, v == "bilgileri değişti" ? $"Müşteri bilgileri değişti: {c.Name}" : $"Müşteri {v}: {c.Name}", c.Id);
            }
            case AppUser u:
            {
                if (e.State == EntityState.Added) return (ActivityCat.Account, $"Yönetici hesabı oluşturuldu: {u.UserName}", null);
                if (e.State == EntityState.Modified && e.Property(nameof(AppUser.PasswordHash)).IsModified) return (ActivityCat.Account, "Yönetici şifresi değiştirildi", null);
                return null;
            }
            case AppSetting:
                // Yıl sonu devri (ClosedYear) ayrıca açık bir cümleyle kaydedilir
                if (e.State == EntityState.Modified && ChangedExcept(e, n => n is "ClosedYear" or "PrevClosedYear")) return (ActivityCat.Other, "Genel ayarlar değişti", null);
                return null;
            default:
                return null;
        }
    }

    private static string RecTxt(OrderRecord r) =>
        (string.IsNullOrWhiteSpace(r.Model) ? "Sipariş" : r.Model) + (string.IsNullOrEmpty(r.Code) ? "" : $" ({r.Code})")
        + (r.Price is > 0 ? " · " + Fmt.Usd(r.Price) : "");

    private static string PayTxt(Payment p)
    {
        var a = p.PayType switch
        {
            OdemeTuru.Gram => Fmt.Gr(p.Gram ?? p.HurdaHas) + (p.Method == "Hurda altın" ? " hurda" : " has"),
            OdemeTuru.Tl when p.Tl is > 0 => Fmt.Tl(p.Tl),
            OdemeTuru.Eur when p.Eur is > 0 => Fmt.Eur(p.Eur),
            _ => Fmt.Usd(p.Amount)
        };
        return a + (string.IsNullOrWhiteSpace(p.Note) ? "" : " · " + p.Note);
    }

    private static string ExpTxt(Expense x)
    {
        var name = new[] { x.TagName, x.Name }.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "Gider";
        return name + (string.IsNullOrWhiteSpace(x.Note) ? "" : " · " + x.Note) + " · " + Fmt.Tl(x.Amount);
    }
}
