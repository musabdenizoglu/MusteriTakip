using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;

namespace MusteriTakip.Services;

/// <summary>
/// Tablolarda gösterilen dönem. "Sene sonu devri" yapılmadıysa (ClosedYear boş) her şey gösterilir.
/// Yapıldıysa varsayılan "açık dönem": kapatılan yıldan sonraki kayıtlar; önceki yıllardan kalan bakiye devir satırı olur.
/// Kapanmış bir yıl seçilirse o yılın kayıtları (ve ondan önceki yıllardan devir), "all" seçilirse tüm kayıtlar.
/// </summary>
public class PeriodSel
{
    /// <summary>Dönem başı (dahil); null ise başlangıçtan.</summary>
    public DateOnly? From { get; init; }
    /// <summary>Dönem sonu (dahil); null ise bugüne kadar.</summary>
    public DateOnly? To { get; init; }
    /// <summary>Seçim değeri: "" açık dönem, "all" tüm yıllar, "2026" kapanmış yıl.</summary>
    public string Key { get; init; } = "";
    /// <summary>Kapatılan son yıl (yoksa null: dönem seçimi gösterilmez).</summary>
    public int? ClosedYear { get; init; }
    /// <summary>Seçilebilecek kapanmış yıllar (yeniden eskiye).</summary>
    public List<int> Years { get; init; } = new();

    /// <summary>Süzme var mı (yoksa tüm kayıtlar gösterilir).</summary>
    public bool Active => From != null || To != null;
    /// <summary>Devir satırlarının ait olduğu yıl (dönem başından bir önceki yıl).</summary>
    public int? CarryYear => From?.Year - 1;
    /// <summary>Devir satırlarının tarihi: dönem başından bir gün önce (31 Aralık).</summary>
    public DateOnly? CarryDate => From?.AddDays(-1);

    public bool Contains(DateOnly d) => (From == null || d >= From) && (To == null || d <= To);

    /// <summary>Açık dönemin ilk yılı (kapatılan yıldan sonraki yıl).</summary>
    public int? OpenYear => ClosedYear + 1;

    public string Label => Key switch
    {
        "" => ClosedYear == null ? "Tümü" : $"{OpenYear} (açık dönem)",
        "all" => "Tüm yıllar",
        _ => Key
    };

    public static readonly PeriodSel None = new();
}

public class PeriodService
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;
    public PeriodService(AppDbContext db, SettingsService settings) { _db = db; _settings = settings; }

    public async Task<int?> ClosedYearAsync() => (await _settings.GetAsync()).ClosedYear;

    /// <summary>Kapanmış yıla kayıt yapıldıysa mesajın sonuna eklenecek not (değilse boş).</summary>
    public async Task<string> ClosedNoteAsync(DateOnly date)
    {
        var cy = await ClosedYearAsync();
        return cy != null && date.Year <= cy
            ? $" Not: kayıt kapanmış {date.Year} yılına yazıldı; açık dönemde görünmez, devir tutarları kendiliğinden güncellendi."
            : "";
    }

    /// <summary>Sorgudaki "year" değerinden dönemi çözer.</summary>
    public async Task<PeriodSel> ResolveAsync(string? year)
    {
        var cy = await ClosedYearAsync();
        if (cy == null) return PeriodSel.None;
        var years = await ClosedYearsAsync(cy.Value);
        year = (year ?? "").Trim();
        if (year == "all") return new PeriodSel { Key = "all", ClosedYear = cy, Years = years };
        if (int.TryParse(year, out var y) && y <= cy && y > 1900)
            return new PeriodSel { Key = year, From = new DateOnly(y, 1, 1), To = new DateOnly(y, 12, 31), ClosedYear = cy, Years = years };
        return new PeriodSel { Key = "", From = new DateOnly(cy.Value + 1, 1, 1), ClosedYear = cy, Years = years };
    }

    /// <summary>Kayıt bulunan en eski yıldan kapatılan yıla kadar (yeniden eskiye).</summary>
    async Task<List<int>> ClosedYearsAsync(int closed)
    {
        var mins = new List<int>();
        if (await _db.OrderRecords.AnyAsync()) mins.Add(await _db.OrderRecords.MinAsync(r => r.Date.Year));
        if (await _db.Payments.AnyAsync()) mins.Add(await _db.Payments.MinAsync(p => p.Date.Year));
        if (await _db.Expenses.AnyAsync()) mins.Add(await _db.Expenses.MinAsync(e => e.Date.Year));
        var min = mins.Count > 0 ? Math.Min(mins.Min(), closed) : closed;
        return Enumerable.Range(min, closed - min + 1).Reverse().ToList();
    }

    /// <summary>"Sene sonu devri" ile kapatılacak yıl: Aralık'ta bu yıl, diğer aylarda geçen yıl.</summary>
    public static int DevirYear() => Dates.Today.Month == 12 ? Dates.Today.Year : Dates.Today.Year - 1;
}
