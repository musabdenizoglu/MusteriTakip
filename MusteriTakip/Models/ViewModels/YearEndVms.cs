namespace MusteriTakip.Models.ViewModels;

// ---------------- Yıl Sonu Raporu ----------------
// YearEndVm yıl kapatılırken JSON olarak saklanır (YearReport.Json): alan adı değişirse eski raporlarda o alan boş gelir.

public class YearItem
{
    /// <summary>Müşteri (varsa bağlantı verilir).</summary>
    public int? Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Value { get; set; }
}

/// <summary>Geçen yılla karşılaştırma. Yıl bitmediyse iki değer de yılın aynı günlerine aittir.</summary>
public class YearCmp
{
    public bool HasPrev { get; set; }
    public decimal Prev { get; set; }
    public decimal Cur { get; set; }
    /// <summary>Yüzde fark; geçen yıl 0 ya da iki yıldan biri zarar ise anlamlı olmadığı için null.</summary>
    public decimal? Pct => HasPrev && Prev > 0 && Cur >= 0 ? Math.Round((Cur - Prev) / Prev * 100m, 1, MidpointRounding.AwayFromZero) : null;
}

/// <summary>Müşterinin yıl içindeki hesabı: yıl başı + borç − ödenen = devreden ($ ve gr ayrı).</summary>
public class YearBalance
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal UsdOpen { get; set; }
    public decimal UsdDebt { get; set; }
    public decimal UsdPaid { get; set; }
    public decimal UsdClose { get; set; }
    public decimal GoldOpen { get; set; }
    public decimal GoldDebt { get; set; }
    public decimal GoldPaid { get; set; }
    public decimal GoldClose { get; set; }
    // Eşikler devir satırlarıyla aynı (LedgerService.PeriodView)
    public bool UsdOwes => UsdClose > 0.004m;
    public bool UsdCredit => UsdClose < -0.004m;
    public bool GoldOwes => GoldClose > 0.0004m;
    public bool GoldCredit => GoldClose < -0.0004m;
    public bool AnyUsd => UsdOpen != 0 || UsdDebt != 0 || UsdPaid != 0;
    public bool AnyGold => GoldOpen != 0 || GoldDebt != 0 || GoldPaid != 0;
    public bool Any => AnyUsd || AnyGold;
}

public class YearCheck
{
    public string Title { get; set; } = "";
    public List<YearItem> Items { get; set; } = new();
}

public class YearEndVm
{
    public int Year { get; set; }
    /// <summary>Raporun hesaplandığı an (UTC).</summary>
    public DateTime CreatedAt { get; set; }
    public bool Partial { get; set; }
    public string CmpLabel { get; set; } = "";
    public string PrevLabel { get; set; } = "";
    public int Orders { get; set; }
    public decimal Ciro { get; set; }
    public decimal Cost { get; set; }
    public decimal Gider { get; set; }
    public int MissingRate { get; set; }
    public decimal NetProfit => Ciro - Cost - Gider;
    public decimal GoldProfit { get; set; }
    public YearCmp NetCmp { get; set; } = new();
    public YearCmp GoldCmp { get; set; } = new();
    public decimal Tahsilat { get; set; }
    public decimal Has { get; set; }
    public decimal Hurda { get; set; }
    public YearItem? BestMonth { get; set; }
    public YearItem? WorstMonth { get; set; }
    public List<YearItem> TopCustomers { get; set; } = new();
    public List<YearItem> TopExpenses { get; set; } = new();
    public List<YearBalance> Balances { get; set; } = new();
    public List<YearCheck> Checks { get; set; } = new();
    /// <summary>31 Aralık'tan sonraki tarihli sipariş ve ödeme sayısı (yeni yılda kalır).</summary>
    public int Later { get; set; }
}

public class YearEndPageVm
{
    public YearEndVm R { get; set; } = new();
    public List<int> Years { get; set; } = new();
    public int DevirYear { get; set; }
    public int? ClosedYear { get; set; }
    public bool IsClosed => R.Year <= ClosedYear;
    public bool CanClose => R.Year == DevirYear && !IsClosed;
    /// <summary>Yılın bitmesine kalan gün (bittiyse 0).</summary>
    public int DaysLeft { get; set; }
    /// <summary>Gösterilen, kapanış anında saklanan rapor mu?</summary>
    public bool Saved { get; set; }
    /// <summary>Kapanıştan sonra yılın rakamları değişti.</summary>
    public bool Changed { get; set; }
    /// <summary>Bugün var olan müşteriler (numara → ad).</summary>
    public Dictionary<int, string> Customers { get; set; } = new();

    /// <summary>Rapordaki satırın müşteri bağlantısı. Saklanan rapordaki numara yedekten yüklemede başka müşteriye geçmiş olabilir:
    /// ad tutmuyorsa ada göre aranır, bulunamazsa (müşteri silinmiş) bağlantı verilmez.</summary>
    /// <param name="text">Müşteri adı ya da adla başlayan açıklama.</param>
    public int? Link(int? id, string text)
    {
        if (id is not { } i) return null;
        bool Is(string name) => text == name || text.StartsWith(name + " ", StringComparison.Ordinal);
        if (Customers.TryGetValue(i, out var n) && Is(n)) return i;
        var m = Customers.Where(c => Is(c.Value)).OrderByDescending(c => c.Value.Length).ToList();
        return m.Count > 0 ? m[0].Key : null;
    }
}
