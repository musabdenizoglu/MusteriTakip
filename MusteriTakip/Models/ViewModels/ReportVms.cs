using MusteriTakip.Helpers;

namespace MusteriTakip.Models.ViewModels;

// ---------------- Raporlar sayfası ----------------
// Sayfanın tamamı için tek dönem (yıl + ay ya da "Tüm yıl") ve dört sekme: Özet | Nakit ($) | Altın (gr) | Kontrol.
// Seçim adreste tutulur (/Reports?year=2026&month=12&tab=nakit); sekme içeriği /Reports/Panel ile sayfa yenilenmeden gelir.

/// <summary>Adresteki seçim. Boş ya da geçersiz değerler varsayılana döner (bu ay, Özet).</summary>
public class RepQuery
{
    public int? Year { get; set; }
    /// <summary>"1" … "12" ya da "all" (tüm yıl). Yıl verilip ay verilmezse tüm yıl.</summary>
    public string? Month { get; set; }
    public string? Tab { get; set; }
    /// <summary>Nakit sekmesi sipariş türü süzgeci: "altin" / "kalip" (boş: tümü).</summary>
    public string? Kind { get; set; }
    /// <summary>Gider türleri birimi: "usd" / "tl".</summary>
    public string? Unit { get; set; }
    /// <summary>Sipariş vermeyen müşteriler: 30 / 60 / 90 gün.</summary>
    public int? Days { get; set; }
}

/// <summary>Seçilen dönem ve karşılaştırılacağı önceki dönem (ay → önceki ay, tüm yıl → önceki yıl).</summary>
public class RepPeriod
{
    public int Year { get; private init; }
    /// <summary>1–12; 0 = tüm yıl.</summary>
    public int Month { get; private init; }
    public DateOnly From { get; private init; }
    public DateOnly To { get; private init; }
    public string Label { get; private init; } = "";
    /// <summary>Dönem sürüyor (bugün dönemin içinde ve son günü değil): karşılaştırma aynı günlerle yapılır.</summary>
    public bool Partial { get; private init; }
    /// <summary>Dönem henüz başlamadı: karşılaştırma yapılmaz.</summary>
    public bool NotStarted { get; private init; }
    /// <summary>Karşılaştırmada bu dönemin son günü (dönem sürüyorsa bugün).</summary>
    public DateOnly CmpTo { get; private init; }
    public DateOnly PrevFrom { get; private init; }
    public DateOnly PrevTo { get; private init; }
    /// <summary>Karşılaştırılan aralıkların adları: "1–27 Aralık 2026" / "1–27 Kasım 2026" ya da "Aralık 2025" / "Kasım 2025".</summary>
    public string CmpLabel { get; private init; } = "";
    public string PrevLabel { get; private init; } = "";

    public string MonthValue => Month == 0 ? "all" : Month.ToString();
    public bool Contains(DateOnly d) => d >= From && d <= To;

    public static RepPeriod Create(int year, int month, DateOnly today)
    {
        var all = month == 0;
        var from = new DateOnly(year, all ? 1 : month, 1);
        var to = (all ? from.AddYears(1) : from.AddMonths(1)).AddDays(-1);
        var pFrom = all ? from.AddYears(-1) : from.AddMonths(-1);
        var pTo = from.AddDays(-1);
        var partial = today >= from && today < to;
        var cmpTo = partial ? today : to;
        // Aynı günler: kısa ayda / artık yılda o gün yoksa ayın son günü (AddMonths ve AddYears kendisi kısaltır)
        if (partial) pTo = all ? today.AddYears(-1) : today.AddMonths(-1);
        string Name(DateOnly f, DateOnly t) => !partial
            ? (all ? f.Year.ToString() : Fmt.Month(f.Year, f.Month))
            : all ? $"1 Ocak – {t.ToString("d MMMM yyyy", Fmt.Tr)}"
            : t.Day == 1 ? t.ToString("d MMMM yyyy", Fmt.Tr) : $"1–{t.ToString("d MMMM yyyy", Fmt.Tr)}";
        return new RepPeriod
        {
            Year = year, Month = month, From = from, To = to, Partial = partial, NotStarted = today < from,
            Label = all ? $"{year} (tüm yıl)" : Fmt.Month(year, month),
            CmpTo = cmpTo, PrevFrom = pFrom, PrevTo = pTo, CmpLabel = Name(from, cmpTo), PrevLabel = Name(pFrom, pTo)
        };
    }
}

/// <summary>Çözülmüş seçim: sayfa, sekmeler ve bağlantılar bunu kullanır.</summary>
public class RepState
{
    public RepPeriod Per { get; init; } = null!;
    public List<int> Years { get; init; } = new();
    /// <summary>ozet / nakit / altin / kontrol</summary>
    public string Tab { get; init; } = "ozet";
    public string Kind { get; init; } = "";
    public string Unit { get; init; } = "usd";
    public int Days { get; init; } = 60;

    public static readonly (string Key, string Label)[] Tabs =
        { ("ozet", "Özet"), ("nakit", "Nakit ($)"), ("altin", "Altın (gr)"), ("kontrol", "Kontrol") };

    public string KindLabel => Kind switch { "altin" => "Altın", "kalip" => "Kalıp", _ => "" };

    /// <summary>Aynı dönemde başka bir sekmenin (isteğe bağlı sıralama ve bölümüyle) adres sorgusu.</summary>
    public string Query(string tab, string? sort = null, string? anchor = null) =>
        $"?year={Per.Year}&month={Per.MonthValue}&tab={tab}{(sort != null ? "&sort=" + sort : "")}{(anchor != null ? "#" + anchor : "")}";
}

// ---------------- Ortak satırlar ----------------

/// <summary>Nakit ($) toplamları: bir dönem, bir ay ya da bir yıl.</summary>
public class CashRow
{
    public string Label { get; set; } = "";
    public int Orders { get; set; }
    public decimal Ciro { get; set; }
    public decimal Cost { get; set; }
    public decimal Profit => Ciro - Cost;
    /// <summary>Kasaya giren nakit.</summary>
    public decimal Tahsilat { get; set; }
    /// <summary>Tahsilatın altın borcuna sayılan kısmı (PayCash − PayUsd).</summary>
    public decimal ToGold { get; set; }
    public decimal Gider { get; set; }
    public decimal Net => Tahsilat - Gider;
    /// <summary>Kuru girilmemiş (0 $ sayılan) gider sayısı.</summary>
    public int MissingRate { get; set; }
}

/// <summary>Altın (gr) toplamları.</summary>
public class GoldRow
{
    public string Label { get; set; } = "";
    /// <summary>Altın çıkış: siparişler ve eski altın borçları.</summary>
    public decimal Out { get; set; }
    /// <summary>Çıkışın eski borç kayıtlarından gelen kısmı.</summary>
    public decimal OutDebt { get; set; }
    public decimal Has { get; set; }
    /// <summary>Hurdanın has karşılığı.</summary>
    public decimal Hurda { get; set; }
    /// <summary>Nakitle kapatılan (GoldEq): fiilen gelen altın değildir.</summary>
    public decimal CashEq { get; set; }
    public decimal Profit { get; set; }
    /// <summary>Fiilen gelen altın.</summary>
    public decimal In => Has + Hurda;
    /// <summary>Altın borcundan düşen toplam.</summary>
    public decimal Settled => In + CashEq;
    public bool Any => Out != 0 || In != 0 || CashEq != 0 || Profit != 0;
}

public class CashCustRow : CashRow
{
    public int Id { get; set; }
    public decimal? Ratio => Ciro != 0 ? Profit / Ciro * 100m : null;
    public BalanceRow Bal { get; set; } = new();
}

public class GoldCustRow : GoldRow
{
    public int Id { get; set; }
    public BalanceRow Bal { get; set; } = new();
}

/// <summary>Müşterinin bugünkü bakiyesi (dönemden bağımsız) ve ödeme gecikmesi.</summary>
public class BalanceRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Rest { get; set; }
    public decimal GoldRest { get; set; }
    public DateOnly? LastPay { get; set; }
    /// <summary>Son ödemeden (hiç ödeme yoksa ilk kayıttan) bu yana geçen gün.</summary>
    public int Days { get; set; }
    public bool UsdDebtor => Rest > 0.005m;
    public bool UsdCreditor => Rest < -0.005m;
    public bool GoldDebtor => GoldRest > 0.0005m;
    public bool GoldCreditor => GoldRest < -0.0005m;
    public string Group => Days <= 30 ? "0–30 gün" : Days <= 60 ? "31–60 gün" : "60+ gün";
    public string GroupCls => Days <= 30 ? "g1" : Days <= 60 ? "g2" : "g3";
}

/// <summary>Bugünkü toplam alacak. Fazla ödeme yapanlar düşülmez, ayrıca gösterilir.</summary>
public class ReceivableVm
{
    /// <summary>"usd" ya da "gr".</summary>
    public string Unit { get; init; } = "usd";
    public decimal Total { get; init; }
    public int Count { get; init; }
    public decimal Credit { get; init; }
    public int CreditCount { get; init; }
    public List<(int Id, string Name, decimal Value)> Top { get; init; } = new();
}

public class PeriodRow
{
    public string Label { get; set; } = "";
    public decimal Prev { get; set; }
    public decimal Cur { get; set; }
    public decimal Diff => Cur - Prev;
    public decimal? Pct => Prev != 0 ? (Cur - Prev) / Math.Abs(Prev) * 100m : null;
    /// <summary>1: artış olumlu, −1: artış olumsuz (gider).</summary>
    public int Dir { get; set; } = 1;
    public string Unit { get; set; } = "usd";
    public bool? Good => Diff == 0 ? null : Diff * Dir > 0;
    /// <summary>%15 ve üzeri değişim (önceki dönem 0 ise her değişim önemli).</summary>
    public bool Big => Diff != 0 && (Pct is { } p ? Math.Abs(p) >= 15m : true);
}

public class RepSeries
{
    public string Name { get; set; } = "";
    /// <summary>Renk: "cat-1" … "cat-7" ya da "cat-other".</summary>
    public string Color { get; set; } = "cat-1";
    public List<decimal> Data { get; set; } = new();
}

// ---------------- 1) Özet ----------------

public class SummaryVm
{
    public CashRow Cash { get; set; } = new();
    public GoldRow Gold { get; set; } = new();
    /// <summary>Önceki döneme göre farklar; dönem başlamadıysa null.</summary>
    public PeriodRow? Profit { get; set; }
    public PeriodRow? Tahsilat { get; set; }
    public PeriodRow? GoldProfit { get; set; }
    public PeriodRow? Has { get; set; }
    public PeriodRow? Hurda { get; set; }
    public ReceivableVm Usd { get; set; } = new();
    public ReceivableVm Gr { get; set; } = new() { Unit = "gr" };
    public bool Empty { get; set; }
    /// <summary>Sürmekte olan dönemde bugünden sonraki tarihli kayıt var (karşılaştırmaya girmez).</summary>
    public bool HasFuture { get; set; }
    /// <summary>Kasa ve Bakiye Kontrolü'ndeki gerçek hata sayısı (ReconVm.Issues); 0 ise Özet'te hiçbir şey görünmez.</summary>
    public int Issues { get; set; }
}

// ---------------- 2) Nakit ----------------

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

/// <summary>Dönem Raporu maddesi: açıklama + kalın yazılan sonuç. Tone: "ok" (✓ yeşil), "bad" (✗ kırmızı), "warn" (dikkat), "" (işaretsiz).</summary>
public record PeriodNote(string Text, string Result = "", string Tone = "");

/// <summary>Önceki dönemle karşılaştırma, "Ciro farkını ne değiştirdi?" ve Dönem Raporu.</summary>
public class PeriodCompareVm
{
    public List<PeriodRow> Rows { get; set; } = new();
    public List<BridgeStep> Bridge { get; set; } = new();
    public bool BridgeMismatch { get; set; }
    public List<PeriodNote> Notes { get; set; } = new();
    public int MissingRate { get; set; }
}

public class ExpTag
{
    public string Name { get; set; } = "";
    public string Color { get; set; } = "cat-other";
    public decimal Usd { get; set; }
    public decimal Tl { get; set; }
    public int Count { get; set; }
}

public class ExpenseTypesVm
{
    /// <summary>Seçilen dönemdeki türler.</summary>
    public List<ExpTag> Tags { get; set; } = new();
    /// <summary>Yılın 12 ayı, seçilen birimde (en büyük 6 tür + Diğer).</summary>
    public List<RepSeries> Series { get; set; } = new();
}

public class CashVm
{
    public CashRow Total { get; set; } = new();
    public List<CashRow> Months { get; set; } = new();
    public CashRow YearTotal { get; set; } = new();
    public List<CashCustRow> Customers { get; set; } = new();
    public ReceivableVm Receivable { get; set; } = new();
    /// <summary>İşlem türüne göre (süzgeç "Tümü" iken).</summary>
    public List<CashRow> Kinds { get; set; } = new();
    public ExpenseTypesVm Exp { get; set; } = new();
    /// <summary>Dönem henüz başlamadıysa null.</summary>
    public PeriodCompareVm? Compare { get; set; }
    public List<CashRow> Years { get; set; } = new();
    public bool Empty { get; set; }
}

// ---------------- 3) Altın ----------------

public class GoldVm
{
    public GoldRow Total { get; set; } = new();
    public List<GoldRow> Months { get; set; } = new();
    public GoldRow YearTotal { get; set; } = new();
    public List<GoldCustRow> Customers { get; set; } = new();
    public ReceivableVm Receivable { get; set; } = new();
    public List<GoldRow> Years { get; set; } = new();
}

// ---------------- 4) Kontrol ----------------

public class ReconCheck
{
    public string Title { get; set; } = "";
    public string Hint { get; set; } = "";
    /// <summary>Kayıt hatası (Özet'te uyarı çıkarır); değilse yalnız bilgi / takip maddesidir.</summary>
    public bool IsError { get; set; }
    public List<string> Items { get; set; } = new();
}

public class ReconVm
{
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
    public bool Balanced => Math.Abs(Unexplained) < 0.01m;
    public int DebtorCount { get; set; }
    public List<ReconCheck> Checks { get; set; } = new();
    /// <summary>Gerçek hatalar: açıklanamayan kasa farkı, mükerrer ödeme, boş tutar, eksik kur.</summary>
    public int Issues => Checks.Count(c => c.IsError && c.Items.Count > 0) + (Balanced ? 0 : 1);
}

public class InactiveRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public DateOnly LastOrder { get; set; }
    public int Days { get; set; }
    public int Orders { get; set; }
    public decimal Rest { get; set; }
}

public class ControlVm
{
    public ReconVm Recon { get; set; } = new();
    public int Days { get; set; } = 60;
    public List<InactiveRow> Inactive { get; set; } = new();
    /// <summary>Dolar ya da altın borcu olanlar, en uzun gecikme üstte.</summary>
    public List<BalanceRow> Debtors { get; set; } = new();
}

/// <summary>Raporlar sayfası: seçim ve yalnız açık sekmenin verisi.</summary>
public class ReportsPageVm
{
    public RepState S { get; init; } = null!;
    public SummaryVm? Summary { get; set; }
    public CashVm? Cash { get; set; }
    public GoldVm? Gold { get; set; }
    public ControlVm? Control { get; set; }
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
