using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;
using MusteriTakip.Models;

namespace MusteriTakip.Services;

/// <summary>Hareket kayıtları: girişler, müşteri ekranı, dosya indirme, hesap değişiklikleri.
/// Sipariş / ödeme / gider / müşteri değişiklikleri ActivityInterceptor ile kendiliğinden yazılır.</summary>
public class ActivityService
{
    private readonly AppDbContext _db;
    private readonly IHttpContextAccessor _http;

    public ActivityService(AppDbContext db, IHttpContextAccessor http) { _db = db; _http = http; }

    /// <summary>Oturumdaki kişi: yönetici, müşteri ya da (giriş yoksa) sistem.</summary>
    public static (string who, string? user) Actor(ClaimsPrincipal? u)
    {
        if (u?.Identity?.IsAuthenticated != true) return (ActivityWho.System, null);
        var name = u.FindFirst("DisplayName")?.Value ?? u.Identity?.Name;
        return u.IsInRole(AuthPolicies.CustomerRole) ? (ActivityWho.Customer, name) : (ActivityWho.Admin, name);
    }

    /// <summary>Kaydı ekler ve hemen kaydeder (bekleyen başka değişiklik varsa onlar da kaydedilir).</summary>
    public async Task LogAsync(string cat, string text, int? customerId = null, bool bad = false, string? who = null, string? user = null)
    {
        Add(cat, text, customerId, bad, who, user);
        await _db.SaveChangesAsync();
    }

    /// <summary>Kaydı ekler; bir sonraki SaveChanges ile yazılır.</summary>
    public void Add(string cat, string text, int? customerId = null, bool bad = false, string? who = null, string? user = null)
    {
        var (w, u) = Actor(_http.HttpContext?.User);
        _db.ActivityLogs.Add(new ActivityLog
        {
            At = DateTime.UtcNow,
            Who = who ?? w,
            UserName = Cut(user ?? u, 120),
            CustomerId = customerId,
            Category = cat,
            Text = Cut(text, 500) ?? "",
            Bad = bad
        });
    }

    internal static string? Cut(string? s, int n) => s == null ? null : (s.Length > n ? s[..n] : s);

    /// <summary>Son bir saatte bu kullanıcı adıyla yapılan hatalı giriş sayısı (bu deneme hariç).</summary>
    public async Task<int> RecentFailsAsync(string userName)
    {
        var since = DateTime.UtcNow.AddHours(-1);
        return await _db.ActivityLogs.CountAsync(x => x.Category == ActivityCat.Login && x.Bad && x.At >= since && x.UserName == userName);
    }
}
