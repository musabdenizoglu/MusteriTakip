namespace MusteriTakip.Models.ViewModels;

// ---------------- Raporlar sayfası: kart modelleri ----------------
// Her kart kendi seçicisiyle (yıl / ay / tür / birim) sayfa yenilenmeden tazelenir: /Reports/Card?name=...

/// <summary>Kart başlığındaki seçiciler için ortak bilgiler.</summary>
public abstract class RepCardVm
{
    /// <summary>Kartın adı (Card?name= ve öğe kimliği rep-{Name}).</summary>
    public abstract string Name { get; }
    public List<int> Years { get; set; } = new();
    public int Year { get; set; }
    /// <summary>Kuru (dolar karşılığı) girilmemiş gider sayısı — gider içeren kartlarda uyarı.</summary>
    public int MissingRate { get; set; }
}

/// <summary>Grafik ve listelerde bir dilim / satır.</summary>
public class RepSlice
{
    public string Name { get; set; } = "";
    public decimal Value { get; set; }
    public decimal Pct { get; set; }
    /// <summary>Renk: "cat-1" … "cat-7" ya da "cat-other".</summary>
    public string Color { get; set; } = "cat-1";
    /// <summary>Tıklanınca müşteri sayfası açılır.</summary>
    public int? CustomerId { get; set; }
    /// <summary>Tıklanınca bu yılın Giderler sayfası açılır.</summary>
    public int? ExpYear { get; set; }
    public decimal? Extra { get; set; }
    public int Count { get; set; }
}

public class RepSeries
{
    public string Name { get; set; } = "";
    public string Color { get; set; } = "cat-1";
    public List<decimal> Data { get; set; } = new();
}

// 1. Dönem Karşılaştırması
public class PeriodRow
{
    public string Label { get; set; } = "";
    public decimal Prev { get; set; }
    public decimal Cur { get; set; }
    public decimal Diff => Cur - Prev;
    public decimal? Pct => Prev != 0 ? (Cur - Prev) / Math.Abs(Prev) * 100m : null;
    /// <summary>1: artış olumlu, −1: artış olumsuz (gider).</summary>
    public int Dir { get; set; } = 1;
    public bool? Good => Diff == 0 ? null : Diff * Dir > 0;
    /// <summary>%15 ve üzeri değişim (önceki ay 0 ise her değişim önemli).</summary>
    public bool Big => Diff != 0 && (Pct is { } p ? Math.Abs(p) >= 15m : true);
}

public class BridgeStep
{
    public string Name { get; set; } = "";
    public decimal From { get; set; }
    public decimal To { get; set; }
    public decimal Value { get; set; }
    /// <summary>base / up / down</summary>
    public string Kind { get; set; } = "base";
    public int? CustomerId { get; set; }
}

public class PeriodCardVm : RepCardVm
{
    public override string Name => "period";
    /// <summary>Kayıt olan aylar ("yyyy-MM"), en yeni üstte.</summary>
    public List<string> Keys { get; set; } = new();
    public string Cur { get; set; } = "";
    public string Prev { get; set; } = "";
    public string CurLabel { get; set; } = "";
    public string PrevLabel { get; set; } = "";
    public List<PeriodRow> Rows { get; set; } = new();
    public List<BridgeStep> Bridge { get; set; } = new();
    public bool BridgeMismatch { get; set; }
    /// <summary>"Dönem Raporu" penceresindeki cümleler.</summary>
    public List<string> Notes { get; set; } = new();
}

// 2. Kasa ve Bakiye Kontrolü
public class ReconCheck
{
    public string Title { get; set; } = "";
    public string Hint { get; set; } = "";
    public List<string> Items { get; set; } = new();
}

public class ReconCardVm : RepCardVm
{
    public override string Name => "recon";
    /// <summary>Tüm siparişler ve eski borçlar ($).</summary>
    public decimal CiroAll { get; set; }
    /// <summary>Kasaya giren nakit ($).</summary>
    public decimal TahsilatCash { get; set; }
    public decimal KasaRest => CiroAll - TahsilatCash;
    public decimal Debt { get; set; }
    public decimal Credit { get; set; }
    public decimal CustNet => Debt - Credit;
    public decimal Diff => Math.Round(KasaRest - CustNet, 2);
    /// <summary>Altın borcuna sayılan nakit (kasaya girer ama dolar bakiyesinden düşmez).</summary>
    public decimal GoldEqCash { get; set; }
    /// <summary>Kalemlerle açıklanamayan fark (Diff + GoldEqCash).</summary>
    public decimal Unexplained => Math.Round(Diff + GoldEqCash, 2);
    public int DebtorCount { get; set; }
    public List<ReconCheck> Checks { get; set; } = new();
}

// 10. Açık Bakiyeler
public class OpenBalanceRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Rest { get; set; }
    public decimal GoldRest { get; set; }
    public DateOnly? LastPay { get; set; }
    /// <summary>Son ödemeden (hiç ödeme yoksa ilk borçtan) bu yana geçen gün.</summary>
    public int Days { get; set; }
    public string Group => Days <= 30 ? "0–30 gün" : Days <= 60 ? "31–60 gün" : "60+ gün";
    public string GroupCls => Days <= 30 ? "g1" : Days <= 60 ? "g2" : "g3";
}

public class OpenBalancesCardVm : RepCardVm
{
    public override string Name => "open";
    public List<OpenBalanceRow> Rows { get; set; } = new();
    public decimal TotalRest => Rows.Where(r => r.Rest > 0).Sum(r => r.Rest);
    public decimal TotalGold => Rows.Where(r => r.GoldRest > 0).Sum(r => r.GoldRest);
}

// 9. Uzun süredir sipariş vermeyenler
public class InactiveRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public DateOnly LastOrder { get; set; }
    public int Days { get; set; }
    public int Orders { get; set; }
    public decimal Rest { get; set; }
}

public class InactiveCardVm : RepCardVm
{
    public override string Name => "inactive";
    public int Days { get; set; } = 60;
    public List<InactiveRow> Rows { get; set; } = new();
}

// En çok iş yapılan müşteriler (mevcut)
public class TopCustomersCardVm : RepCardVm
{
    public override string Name => "top";
    public List<NameValue> Items { get; set; } = new();
}

// 3. Müşteri bazlı kârlılık
public class CustProfitRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Orders { get; set; }
    public decimal Ciro { get; set; }
    public decimal Cost { get; set; }
    public decimal Profit => Ciro - Cost;
    public decimal? Ratio => Ciro != 0 ? Profit / Ciro * 100m : null;
    /// <summary>Altın kârı (gr) — dolar kârından ayrı.</summary>
    public decimal GoldProfit { get; set; }
}

public class CustProfitCardVm : RepCardVm
{
    public override string Name => "custprofit";
    public List<CustProfitRow> Rows { get; set; } = new();
    public CustProfitRow Total => new()
    {
        Name = "Toplam",
        Orders = Rows.Sum(r => r.Orders),
        Ciro = Rows.Sum(r => r.Ciro),
        Cost = Rows.Sum(r => r.Cost),
        GoldProfit = Rows.Sum(r => r.GoldProfit)
    };
}

// 4. Kâr raporu
public class ProfitCardVm : RepCardVm
{
    public override string Name => "profit";
    /// <summary>"" (tümü), "Altın", "Kalıp".</summary>
    public string Kind { get; set; } = "";
    public List<MonthRow> Months { get; set; } = new();
    /// <summary>İşlem türüne göre ciro (Tümü seçiliyken küçük özet).</summary>
    public List<NameValue> KindSplit { get; set; } = new();
}

// 5. Gider türleri
public class ExpenseTypesCardVm : RepCardVm
{
    public override string Name => "exptypes";
    /// <summary>"usd" ya da "tl".</summary>
    public string Unit { get; set; } = "usd";
    /// <summary>Tüm türler: Value = $, Extra = ₺, Count = adet.</summary>
    public List<NameValue> Tags { get; set; } = new();
    /// <summary>Grafik serileri (en büyük 6 + Diğer), seçilen birimde, 12 ay.</summary>
    public List<RepSeries> Series { get; set; } = new();
}

// 6. Dağılım
public class DistributionCardVm : RepCardVm
{
    public override string Name => "dist";
    public List<RepSlice> Customers { get; set; } = new();
    public decimal CustomersTotal { get; set; }
    public List<RepSlice> Expenses { get; set; } = new();
    public decimal ExpensesTotal { get; set; }
}

// Yıl — aylık özet (mevcut)
public class MonthlyCardVm : RepCardVm
{
    public override string Name => "monthly";
    public List<MonthRow> Months { get; set; } = new();
}

// 7. Yıllara göre ciro ve kâr
public class YearRow
{
    public int Year { get; set; }
    public int Orders { get; set; }
    public decimal Ciro { get; set; }
    public decimal Cost { get; set; }
    public decimal Profit => Ciro - Cost;
    /// <summary>Altın kârı (gr) — dolar kârından ayrı.</summary>
    public decimal GoldProfit { get; set; }
}

public class YearsCardVm : RepCardVm
{
    public override string Name => "years";
    public List<YearRow> Rows { get; set; } = new();
}

// 8. Aylık / yıllık rapor
public class BreakdownCardVm : RepCardVm
{
    private readonly string _name;
    public BreakdownCardVm(string name) { _name = name; }
    /// <summary>"monthrep" ya da "yearrep".</summary>
    public override string Name => _name;
    public bool IsMonth => _name == "monthrep";
    /// <summary>Aylık raporda seçilen ay ("yyyy-MM") ve seçilebilecek aylar.</summary>
    public string Month { get; set; } = "";
    public List<string> MonthKeys { get; set; } = new();
    public string PeriodLabel { get; set; } = "";
    /// <summary>ciro / odeme / kar / gider</summary>
    public string Value { get; set; } = "ciro";
    public List<RepSlice> Items { get; set; } = new();
    /// <summary>Halka grafikte gösterilenler (en büyük 5 + Diğer, yalnız artı değerler).</summary>
    public List<RepSlice> Donut { get; set; } = new();
    public decimal Total { get; set; }

    public static readonly (string Key, string Label)[] Values =
    {
        ("ciro", "Müşteri ciroları"),
        ("odeme", "Müşterilerden alınan ödemeler"),
        ("kar", "Kâr"),
        ("gider", "Giderler")
    };
}

/// <summary>Raporlar sayfası: tüm kartlar (sayfa düzeni sırasıyla).</summary>
public class ReportsPageVm
{
    public PeriodCardVm Period { get; set; } = new();
    public ReconCardVm Recon { get; set; } = new();
    public OpenBalancesCardVm Open { get; set; } = new();
    public InactiveCardVm Inactive { get; set; } = new();
    public TopCustomersCardVm Top { get; set; } = new();
    public CustProfitCardVm CustProfit { get; set; } = new();
    public ProfitCardVm Profit { get; set; } = new();
    public ExpenseTypesCardVm ExpTypes { get; set; } = new();
    public DistributionCardVm Dist { get; set; } = new();
    public MonthlyCardVm Monthly { get; set; } = new();
    public YearsCardVm YearsCard { get; set; } = new();
    public BreakdownCardVm MonthRep { get; set; } = new("monthrep");
    public BreakdownCardVm YearRep { get; set; } = new("yearrep");
}

/// <summary>Müşteri sayfasındaki "Müşteri Özeti" kutusu.</summary>
public class CustInsightVm
{
    public bool HasAny { get; set; }
    /// <summary>ok / info / warn / bad</summary>
    public string PillCls { get; set; } = "info";
    public string PillTxt { get; set; } = "";
    public string Text { get; set; } = "";
    public decimal Ratio { get; set; }
    public int? DaysOrder { get; set; }
    public int? DaysPay { get; set; }
    public decimal Avg { get; set; }
    public decimal Last90 { get; set; }
    public decimal? Trend { get; set; }

    public static string Ago(int? d) => d == null ? "—" : d == 0 ? "bugün" : d + " gün önce";
}
