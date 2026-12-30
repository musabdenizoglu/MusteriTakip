using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;
using MusteriTakip.Models;

namespace MusteriTakip.Services;

public enum MovementType { Order, Debt, Payment, Expense }

/// <summary>Genel Kasa / zaman çizgisi / ekstre satırı.</summary>
public class Movement
{
    public MovementType Type { get; set; }
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>Eklenme anı (UTC).</summary>
    public DateTime CreatedAt { get; set; }
    /// <summary>"En üste taşı" ile onaylanan düzenleme anı (yoksa null).</summary>
    public DateTime? BumpedAt { get; set; }
    /// <summary>Son değiştirilme anı (tarih sütununda ✎ ile gösterilir).</summary>
    public DateTime? EditedAt { get; set; }

    /// <summary>Kasa sırası (HTML: recordCreatedAt): eklenme anı; "en üste taşı" seçildiyse daha yeni olan o an.</summary>
    public DateTime KasaSortAt => BumpedAt is { } b && b > CreatedAt ? b : CreatedAt;

    /// <summary>
    /// Hesap hareketleri sırası: kayıt tarihi + eklenme saati; "en üste taşı" seçildiyse o an daha yeniyse o an.
    /// </summary>
    public DateTime HistSortAt
    {
        get
        {
            var created = CreatedAt.Kind == DateTimeKind.Local ? CreatedAt : DateTime.SpecifyKind(CreatedAt, DateTimeKind.Utc).ToLocalTime();
            var normal = Date.ToDateTime(TimeOnly.FromDateTime(created));
            if (BumpedAt is not { } b) return normal;
            var bl = DateTime.SpecifyKind(b, DateTimeKind.Utc).ToLocalTime();
            return bl > normal ? bl : normal;
        }
    }
    public int? CustomerId { get; set; }
    public string CustomerName { get; set; } = "";
    public string? Code { get; set; }
    public string Description { get; set; } = "";
    public string? SubText { get; set; }
    public IslemTuru? Kind { get; set; }
    /// <summary>Sipariş/borç: fiyat ($). Ödeme: tutar ($). Gider: dolar karşılığı.</summary>
    public decimal AmountUsd { get; set; }
    /// <summary>Ödemenin dolar (işçilik) hesabından düşen kısmı.</summary>
    public decimal PayUsd { get; set; }
    /// <summary>Kasaya giren nakit ($).</summary>
    public decimal CashUsd { get; set; }
    public decimal? AmountTl { get; set; }
    /// <summary>Altın hesabı: sipariş çıkışı (+) ya da ödeme (−) gram.</summary>
    public decimal Gold { get; set; }
    public string? ImagePath { get; set; }
    public bool MissingRate { get; set; }

    /// <summary>Hesaplanan devir satırı (kayıt değil): düzenlenemez, silinemez, seçilemez.</summary>
    public bool IsCarry { get; set; }
    /// <summary>Devir satırının tutarı ve birimi ("usd" ya da "gr"); Description devrin adıdır.</summary>
    public decimal CarryAmount { get; set; }
    public string CarryUnit { get; set; } = "usd";
    /// <summary>Devir satırı alacak (müşteri fazla ödemiş) ya da kasa devri mi (yeşil gösterilir)?</summary>
    public bool CarryCredit { get; set; }

    // Kaynak kayıtlar (ekranda HTML'deki gibi rozet/kod/etiket çizmek için)
    public Customer? Cust { get; set; }
    public OrderRecord? Rec { get; set; }
    public Payment? Pay { get; set; }
    public Expense? Exp { get; set; }

    public string TypeText => Type switch
    {
        MovementType.Order => "Sipariş",
        MovementType.Debt => "Borç",
        MovementType.Payment => "Ödeme",
        _ => "Gider"
    };
}

public class Totals
{
    public decimal Ciro { get; set; }
    public decimal Paid { get; set; }
    public decimal Rest => Ciro - Paid;
    public decimal GoldTotal { get; set; }
    public decimal GoldPaid { get; set; }
    public decimal GoldRest => GoldTotal - GoldPaid;
}

public class KasaTotals
{
    public decimal Ciro { get; set; }
    public decimal Tahsilat { get; set; }
    public decimal GiderUsd { get; set; }
    public decimal GiderTl { get; set; }
    public int MissingRate { get; set; }
    /// <summary>Önceki yıllardan devreden kasa (nakit: tahsilat − gider). Dönem seçilmediyse 0.</summary>
    public decimal CarryCash { get; set; }
    /// <summary>Önceki yıllardan devreden müşteri altın alacağı (gr). Dönem seçilmediyse 0.</summary>
    public decimal CarryGold { get; set; }
    /// <summary>Önceki yıllardan devreden müşteri dolar alacağı ($) — yalnız bilgi, kasaya eklenmez.</summary>
    public decimal CarryRest { get; set; }
    /// <summary>Kasadaki nakit: devir + tahsilat − gider.</summary>
    public decimal Bakiye => CarryCash + Tahsilat - GiderUsd;
    /// <summary>Ödemelerin dolar (işçilik) hesabından düşen kısmı; altın karşılığı ayrılmış hali (PayUsd).</summary>
    public decimal TahsilatUsd { get; set; }
    /// <summary>Müşterilerden kalan dolar alacağı: devir + ciro − tahsilat (altın tarafındaki "Kalan Altın" ile aynı mantık).</summary>
    public decimal Rest => CarryRest + Ciro - TahsilatUsd;
    public decimal GoldTotal { get; set; }
    public decimal GoldPaid { get; set; }
    public decimal GoldRest => CarryGold + GoldTotal - GoldPaid;
}

public class StatementRow
{
    public DateOnly Date { get; set; }
    public string Description { get; set; } = "";
    public decimal Debt { get; set; }
    public decimal Pay { get; set; }
    public decimal Balance { get; set; }
    public bool IsCarry { get; set; }
}

/// <summary>
/// HTML sürümündeki hesap kuralları (iki ayrı hesap: dolar/işçilik ve altın gram).
/// SQLite decimal toplamayı sunucuda desteklemediği için hesaplar bellekte yapılır.
/// </summary>
public class LedgerService
{
    private readonly AppDbContext _db;
    public LedgerService(AppDbContext db) { _db = db; }

    // ---------------- Tek kayıt hesapları ----------------

    /// <summary>Satış milyemi: müşteriye yazılan milyem; girilmemişse gerçek milyem.
    /// Müşteriye görünen her yerde yalnız bu milyem gösterilir (gerçek milyem işletmenin iç bilgisidir).</summary>
    public static decimal? SaleMilyem(OrderRecord r) => r.AltinSatisMilyem ?? r.AltinMilyem;

    /// <summary>Altın çıkış (gr): girilmişse o, yoksa gr × satış milyemi / 1000 (aşağı yuvarlanır).</summary>
    public static decimal RecGoldOut(OrderRecord r)
    {
        if (r.AltinCikis.HasValue) return r.AltinCikis.Value;
        if (r.AltinGram > 0 && SaleMilyem(r) > 0) return CalcHas(r.AltinGram.Value, SaleMilyem(r)!.Value);
        return 0m;
    }

    /// <summary>gr × milyem / 1000, binde bire aşağı yuvarlanır.</summary>
    public static decimal CalcHas(decimal gram, decimal milyem) => Math.Floor(gram * milyem) / 1000m;

    /// <summary>
    /// Kullanılan has (gr) = ⌊ altın gr × (satış milyemi − işçilik payı) ⌋ ÷ 1000.
    /// Satış milyemi otomatikse (satış − işçilik) = gerçek milyem + fire payı: fire dökümde kaybolan altındır, kâr sayılmaz.
    /// Fire o günkü Ayarlar'dan değil siparişin kendi milyemlerinden çıkar; Ayarlar sonradan değişse de eski kayıt değişmez.
    /// Altın gr ya da milyem yoksa 0.
    /// </summary>
    public static decimal UsedHas(OrderRecord r)
    {
        if (!(r.AltinGram > 0) || SaleMilyem(r) is not { } sale) return 0m;
        var used = sale - (r.AltinIscilikMilyem ?? 0m);
        return used > 0 ? CalcHas(r.AltinGram.Value, used) : 0m;
    }

    /// <summary>
    /// Altın kârı (gr) = altın çıkış − kullanılan has: yalnız işçilik payından (milyem) doğar; işçilik payı girilmemişse 0.
    /// Yalnız siparişlerde (eski borç / devir kayıtlarında 0). Dolar kârından ayrı tutulur, dolara çevrilmez.
    /// Hurda alımları ve nakitle altın borcu kapatma bu hesaba girmez. Müşteriye ASLA gösterilmez.
    /// </summary>
    public static decimal GoldProfit(OrderRecord r) =>
        r.IsDebt || r.Kind != IslemTuru.Altin || !(r.AltinIscilikMilyem > 0) || UsedHas(r) == 0m ? 0m : RecGoldOut(r) - UsedHas(r);

    /// <summary>Ödemenin altın hesabından düşen gramı.</summary>
    public static decimal GoldPaid(Payment p) => p.PayType == OdemeTuru.Gram ? (p.Gram ?? 0m) : (p.GoldEq ?? 0m);

    /// <summary>Ödemenin dolar (işçilik) hesabından düşen kısmı. Has/hurda ödeme 0.</summary>
    public static decimal PayUsd(Payment p)
    {
        if (p.PayType == OdemeTuru.Gram) return 0m;
        var a = p.Amount;
        if (p.GoldEq > 0 && p.GoldEqPrice > 0)
        {
            var left = a - p.GoldEq.Value * p.GoldEqPrice.Value;
            return left < p.GoldEqPrice.Value * 0.001m ? 0m : Math.Round(left, 2);
        }
        return a;
    }

    /// <summary>Kasaya gerçekten giren nakit ($). Has/hurda ödeme 0.</summary>
    public static decimal PayCash(Payment p) => p.PayType == OdemeTuru.Gram ? 0m : p.Amount;

    public static decimal ExpenseTotal(OrderRecord r) => r.Expenses.Sum(e => e.Amount);

    /// <summary>
    /// Sipariş maliyeti ($):
    ///   Altın: mum $ + gümüş $ + altın $ + masraflar
    ///   Kalıp: mum $ + gümüş $ + masraflar
    /// Çizim ücreti maliyet değildir (çizimi işletme sahibi yapar, para kasada kalır): fiyat otomatik kalırsa kâr = çizim $,
    /// fiyat elle artırıldıysa fark da kâra eklenir. Hiçbir parça ve masraf yoksa null. Eski borç / açılış kayıtları maliyetsizdir (null).
    /// </summary>
    public static decimal? RecordCost(OrderRecord r)
    {
        if (r.IsDebt) return null;
        var ex = ExpenseTotal(r);
        var parts = r.Kind == IslemTuru.Kalip
            ? new[] { r.MumIscilik, r.GumusUsd }
            : new[] { r.MumIscilik, r.GumusUsd, r.AltinIscilik };
        if (parts.All(x => x == null)) return ex > 0 ? ex : null;
        return parts.Sum(x => x ?? 0m) + ex;
    }

    public static decimal? RecordProfit(OrderRecord r)
    {
        var cost = RecordCost(r);
        if (cost == null || r.Price == null) return null;
        return r.Price.Value - cost.Value;
    }

    public static decimal? ExpenseUsd(Expense e) => e.Rate > 0 ? Math.Round(e.Amount / e.Rate.Value, 2) : null;

    public static string ExpenseLabel(Expense e) => !string.IsNullOrWhiteSpace(e.TagName) ? e.TagName! : (!string.IsNullOrWhiteSpace(e.Name) ? e.Name! : "Gider");

    public static string RecDesc(OrderRecord r)
    {
        if (r.IsDebt) return "Eski borç · " + r.Model;
        var k = Fmt.KindText(r.Kind);
        return (k != "" ? k + " · " : "") + r.Model;
    }

    /// <summary>Ödemenin açıklaması (ör. "Has 3,744 gr × 105,00 $/gr", "4.250,00 ₺ ÷ 42,5").</summary>
    public static string PayDesc(Payment p)
    {
        var bits = new List<string>();
        if (p.PayType == OdemeTuru.Gram)
        {
            if (p.Method == "Hurda altın" && p.HurdaGr > 0)
                bits.Add($"Hurda {Fmt.Num(p.HurdaGr)} gr × {Fmt.Num(p.HurdaMil, 0)} → {Fmt.Gr(p.Gram)} has");
            else
                bits.Add($"Has {Fmt.Gr(p.Gram)}");
            if (p.GoldPrice > 0) bits.Add($"{Fmt.Usd(p.GoldPrice)}/gr");
        }
        else if (p.PayType == OdemeTuru.Tl)
        {
            bits.Add($"{Fmt.Tl(p.Tl)} ÷ {Fmt.Rate(p.Rate)}");
        }
        else if (p.PayType == OdemeTuru.Eur)
        {
            bits.Add($"{Fmt.Eur(p.Eur)} × {(p.EurRate ?? 0).ToString("0.####", Fmt.Tr)} $/€");
        }
        else if (p.PayType == OdemeTuru.Usd)
        {
            bits.Add("Dolar");
        }
        if (p.Method != "Hurda altın" && !string.IsNullOrEmpty(p.Method)) bits.Add(p.Method);
        if (p.GoldEq > 0) bits.Add($"{Fmt.Gr(p.GoldEq)} altın borcuna");
        var head = "Ödeme" + (p.Kind == IslemTuru.Kalip ? " (Kalıp)" : "");
        var text = head + " – " + string.Join(" · ", bits);
        if (!string.IsNullOrWhiteSpace(p.Note)) text += " · " + p.Note;
        return text;
    }

    // ---------------- Toplamlar ----------------

    public static Totals CustomerTotals(Customer c, IslemTuru? kind = null)
    {
        var recs = c.Records.Where(r => kind == null || r.Kind == kind || (r.IsDebt && kind == null));
        var pays = c.Payments.Where(p => kind == null || p.Kind == kind);
        return new Totals
        {
            Ciro = recs.Sum(r => r.Price ?? 0m),
            Paid = pays.Sum(PayUsd),
            GoldTotal = recs.Sum(RecGoldOut),
            GoldPaid = pays.Sum(GoldPaid)
        };
    }

    /// <summary>Müşteri bakiye limitine ulaştı mı? (kalan $ ≥ dolar limiti ya da kalan altın ≥ altın limiti)
    /// Ulaştıysa müşteri girişinde dosya indirme ve link gönderme kapanır. Kayıtlar ve ödemeler yüklü olmalı.</summary>
    public static bool DownloadLocked(Customer c)
    {
        if (c.PortalLimitUsd == null && c.PortalLimitGold == null) return false;
        var t = CustomerTotals(c);
        return (c.PortalLimitUsd is { } u && t.Rest >= u) || (c.PortalLimitGold is { } g && t.GoldRest >= g);
    }

    public static decimal GoldRemaining(Customer c, int? exceptPaymentId = null)
    {
        var outG = c.Records.Sum(RecGoldOut);
        var paid = c.Payments.Where(p => p.Id != exceptPaymentId).Sum(GoldPaid);
        return Math.Round(outG - paid, 3);
    }

    public static KasaTotals Kasa(IEnumerable<Customer> customers, IEnumerable<Expense> expenses) => Kasa(customers, expenses, PeriodSel.None);

    /// <summary>Kasa toplamları: Ciro / Tahsilat / Gider dönemin kendisi; Kasa Bakiye ve Kalan Altın devirle birlikte.</summary>
    public static KasaTotals Kasa(IEnumerable<Customer> customers, IEnumerable<Expense> expenses, PeriodSel per)
    {
        var recs = customers.SelectMany(c => c.Records).ToList();
        var pays = customers.SelectMany(c => c.Payments).ToList();
        var exAll = expenses.ToList();
        var ex = exAll.Where(e => per.Contains(e.Date)).ToList();
        var t = new KasaTotals
        {
            Ciro = recs.Where(r => per.Contains(r.Date)).Sum(r => r.Price ?? 0m),
            Tahsilat = pays.Where(p => per.Contains(p.Date)).Sum(PayCash),
            TahsilatUsd = pays.Where(p => per.Contains(p.Date)).Sum(PayUsd),
            GiderUsd = ex.Sum(e => ExpenseUsd(e) ?? 0m),
            GiderTl = ex.Sum(e => e.Amount),
            MissingRate = ex.Count(e => !(e.Rate > 0)),
            GoldTotal = recs.Where(r => per.Contains(r.Date)).Sum(RecGoldOut),
            GoldPaid = pays.Where(p => per.Contains(p.Date)).Sum(GoldPaid)
        };
        if (per.From is { } from)
        {
            t.CarryCash = Math.Round(pays.Where(p => p.Date < from).Sum(PayCash) - exAll.Where(e => e.Date < from).Sum(e => ExpenseUsd(e) ?? 0m), 2);
            t.CarryGold = Math.Round(recs.Where(r => r.Date < from).Sum(RecGoldOut) - pays.Where(p => p.Date < from).Sum(GoldPaid), 3);
            t.CarryRest = Math.Round(recs.Where(r => r.Date < from).Sum(r => r.Price ?? 0m) - pays.Where(p => p.Date < from).Sum(PayUsd), 2);
        }
        return t;
    }

    // ---------------- Dönem (yıl sonu devri) ----------------

    /// <summary>Devir satırlarının kimlikleri (eksi: veritabanında yok, düzenlenemez).</summary>
    public const int CarryUsdId = -1, CarryGoldId = -2, CarryCashId = -3, CarryRestId = -4, CarryRestGoldId = -5;

    static DateTime CarryAt(DateOnly d) => DateTime.SpecifyKind(d.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);

    /// <summary>
    /// Müşterinin seçilen dönemdeki görünümü: yalnız o dönemin kayıtları ve ödemeleri, en başta önceki yıllardan kalan bakiye
    /// (dolar ve altın ayrı ayrı; borçsa borç kaydı, alacaksa ödeme olarak). Kopya döner, kaydedilmez.
    /// Böylece toplamlar (Ciro, Tahsilat, Kalan) devir dahil doğru çıkar; Kalan, dönem sonundaki gerçek bakiyedir.
    /// </summary>
    public static Customer PeriodView(Customer c, PeriodSel per)
    {
        if (!per.Active) return c;
        var v = c.ShallowCopy();
        v.Records = c.Records.Where(r => per.Contains(r.Date)).ToList();
        v.Payments = c.Payments.Where(p => per.Contains(p.Date)).ToList();
        if (per.From is not { } from) return v;
        var y = per.CarryYear!.Value;
        var cd = per.CarryDate!.Value;
        var oldR = c.Records.Where(r => r.Date < from).ToList();
        var oldP = c.Payments.Where(p => p.Date < from).ToList();
        var usd = Math.Round(oldR.Sum(r => r.Price ?? 0m) - oldP.Sum(PayUsd), 2);
        var gold = Math.Round(oldR.Sum(RecGoldOut) - oldP.Sum(GoldPaid), 3);
        if (usd > 0.004m)
            v.Records.Add(new OrderRecord { Id = CarryUsdId, CustomerId = c.Id, Customer = v, IsDebt = true, Date = cd, CreatedAt = CarryAt(cd), Price = usd, Model = $"{y} yılı Dolar ($) borcu devri" });
        else if (usd < -0.004m)
            v.Payments.Add(new Payment { Id = CarryUsdId, CustomerId = c.Id, Customer = v, Date = cd, CreatedAt = CarryAt(cd), Kind = null, PayType = OdemeTuru.Usd, Amount = -usd, Note = $"{Fmt.YearFrom(y)} devreden fazla ödeme — Dolar ($)" });
        if (gold > 0.0004m)
            v.Records.Add(new OrderRecord { Id = CarryGoldId, CustomerId = c.Id, Customer = v, IsDebt = true, Date = cd, CreatedAt = CarryAt(cd), AltinCikis = gold, Model = $"{y} yılı Altın (gr) borcu devri" });
        else if (gold < -0.0004m)
            v.Payments.Add(new Payment { Id = CarryGoldId, CustomerId = c.Id, Customer = v, Date = cd, CreatedAt = CarryAt(cd), Kind = null, PayType = OdemeTuru.Gram, Gram = -gold, Amount = 0m, Note = $"{Fmt.YearFrom(y)} devreden fazla ödeme — Altın (gr)" });
        return v;
    }

    /// <summary>Kasa tablosunun devir satırları: kasa (nakit) devri ve bilgi için müşteri alacakları devri ($ ve gr).</summary>
    public static List<Movement> KasaCarryRows(KasaTotals t, PeriodSel per)
    {
        var list = new List<Movement>();
        if (per.From is not { } from) return list;
        var y = per.CarryYear!.Value;
        var cd = per.CarryDate!.Value;
        Movement Row(int id, string desc, decimal amt, string unit, bool credit) => new()
        {
            Type = MovementType.Payment, Id = id, Date = cd, CreatedAt = CarryAt(cd), IsCarry = true,
            CustomerName = "Devir", Description = desc, CarryAmount = amt, CarryUnit = unit, CarryCredit = credit
        };
        list.Add(Row(CarryCashId, $"{y} yılı kasa devri (nakit)", t.CarryCash, "usd", t.CarryCash >= 0));
        // Net toplam: borçlu müşterilerin borcundan alacaklıların fazla ödemesi düşülmüştür; eksiyse fazla ödemeler ağır basar
        string Debts(decimal v) => v >= 0 ? $"{Fmt.YearFrom(y)} devreden müşteri borçları (tahsil edilecek)" : $"{Fmt.YearFrom(y)} devreden müşteri fazla ödemeleri (net)";
        if (Math.Abs(t.CarryRest) > 0.004m)
            list.Add(Row(CarryRestId, $"{Debts(t.CarryRest)} — Dolar ($) · bilgi, kasaya eklenmez", t.CarryRest, "usd", false));
        if (Math.Abs(t.CarryGold) > 0.0004m)
            list.Add(Row(CarryRestGoldId, $"{Debts(t.CarryGold)} — Altın (gr)", t.CarryGold, "gr", false));
        return list;
    }

    // ---------------- Veri yükleme ----------------

    public Task<List<Customer>> LoadCustomersAsync() =>
        _db.Customers
            .Include(c => c.Records).ThenInclude(r => r.Expenses)
            .Include(c => c.Payments)
            .AsSplitQuery()
            .AsNoTracking()
            .ToListAsync();

    public Task<List<Expense>> LoadExpensesAsync() => _db.Expenses.AsNoTracking().ToListAsync();

    public Task<Customer?> LoadCustomerAsync(int id) =>
        _db.Customers
            .Include(c => c.Records).ThenInclude(r => r.Expenses)
            .Include(c => c.Records).ThenInclude(r => r.Files)
            .Include(c => c.Records).ThenInclude(r => r.Links)
            .Include(c => c.Payments)
            .AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == id);

    // ---------------- Hareket listeleri ----------------

    public static List<Movement> Movements(IEnumerable<Customer> customers, IEnumerable<Expense>? expenses)
    {
        var list = new List<Movement>();
        foreach (var c in customers)
        {
            foreach (var r in c.Records)
            {
                var g = RecGoldOut(r);
                if (r.Id < 0)
                {
                    // Devir satırı (PeriodView): borç
                    list.Add(new Movement
                    {
                        Type = MovementType.Debt, Id = r.Id, Date = r.Date, CreatedAt = r.CreatedAt, CustomerId = c.Id, CustomerName = c.Name,
                        Description = r.Model, AmountUsd = r.Price ?? 0m, Gold = g, Cust = c, Rec = r, IsCarry = true,
                        CarryAmount = r.Price ?? g, CarryUnit = r.Price != null ? "usd" : "gr"
                    });
                    continue;
                }
                list.Add(new Movement
                {
                    Type = r.IsDebt ? MovementType.Debt : MovementType.Order,
                    Id = r.Id,
                    Date = r.Date,
                    CreatedAt = r.CreatedAt, BumpedAt = r.UpdatedAt, EditedAt = r.EditedAt,
                    CustomerId = c.Id,
                    CustomerName = c.Name,
                    Code = r.Code,
                    Kind = r.Kind,
                    Description = RecDesc(r),
                    // Satış milyemi (müşteriye yazılan) gösterilir; gerçek milyem burada yer almaz
                    SubText = g > 0 ? $"{Fmt.Num(r.AltinGram)} gr × {Fmt.Num(SaleMilyem(r), 0)} = {Fmt.Gr(g)}" : null,
                    AmountUsd = r.Price ?? 0m,
                    Gold = g,
                    ImagePath = r.ImagePath,
                    Cust = c, Rec = r
                });
            }
            foreach (var p in c.Payments)
            {
                if (p.Id < 0)
                {
                    // Devir satırı (PeriodView): alacak
                    list.Add(new Movement
                    {
                        Type = MovementType.Payment, Id = p.Id, Date = p.Date, CreatedAt = p.CreatedAt, CustomerId = c.Id, CustomerName = c.Name,
                        Description = p.Note ?? "Devir", AmountUsd = p.Amount, PayUsd = PayUsd(p), Gold = -GoldPaid(p), Cust = c, Pay = p, IsCarry = true,
                        CarryAmount = p.PayType == OdemeTuru.Gram ? (p.Gram ?? 0m) : p.Amount, CarryUnit = p.PayType == OdemeTuru.Gram ? "gr" : "usd", CarryCredit = true
                    });
                    continue;
                }
                list.Add(new Movement
                {
                    Type = MovementType.Payment,
                    Id = p.Id,
                    Date = p.Date,
                    CreatedAt = p.CreatedAt,
                    CustomerId = c.Id,
                    CustomerName = c.Name,
                    Kind = p.Kind,
                    Description = PayDesc(p),
                    SubText = p.PayType == OdemeTuru.Gram ? "altın hesabına" : (p.GoldEq > 0 ? $"{Fmt.Gr(p.GoldEq)} altın hesabına" : null),
                    AmountUsd = p.Amount,
                    PayUsd = PayUsd(p),
                    CashUsd = PayCash(p),
                    AmountTl = p.Tl,
                    Gold = -GoldPaid(p),
                    Cust = c, Pay = p
                });
            }
        }
        if (expenses != null)
        {
            foreach (var e in expenses)
            {
                var usd = ExpenseUsd(e);
                list.Add(new Movement
                {
                    Type = MovementType.Expense,
                    Id = e.Id,
                    Date = e.Date,
                    CreatedAt = e.CreatedAt,
                    CustomerName = ExpenseLabel(e),
                    Description = string.IsNullOrWhiteSpace(e.Note) ? ExpenseLabel(e) : e.Note!,
                    SubText = e.Rate > 0 ? $"{Fmt.Tl(e.Amount)} ÷ {Fmt.Rate(e.Rate)}" : "kur girilmemiş",
                    AmountUsd = usd ?? 0m,
                    AmountTl = e.Amount,
                    MissingRate = usd == null,
                    Exp = e
                });
            }
        }
        return list.OrderByDescending(m => m.HistSortAt).ThenByDescending(m => m.KasaSortAt).ToList();
    }

    /// <summary>Dolar hesabı ekstresi: devreden bakiye + dönem hareketleri + yürüyen bakiye.</summary>
    /// <param name="sel">Yalnız seçilen hareketler ("price:Id" / "payment:Id"); null ise hepsi.</param>
    public static List<StatementRow> Statement(Customer c, DateOnly? from, DateOnly? to, ISet<string>? sel = null)
        => Statement(new[] { c }, from, to, sel, false);

    /// <param name="names">Birden çok müşteri: açıklamanın başına müşteri adı yazılır (HTML: _cn).</param>
    public static List<StatementRow> Statement(IEnumerable<Customer> cs, DateOnly? from, DateOnly? to, ISet<string>? sel, bool names)
    {
        var mv = new List<(DateOnly date, DateTime at, string desc, decimal debt, decimal pay)>();
        foreach (var c in cs)
        {
            var cn = names ? c.Name + " · " : "";
            foreach (var r in c.Records.Where(r => r.Price != null && (sel == null || sel.Contains("price:" + r.Id))))
                mv.Add((r.Date, r.CreatedAt, cn + (r.Code != null ? r.Code + " · " : "") + RecDesc(r), r.Price!.Value, 0m));
            foreach (var p in c.Payments.Where(p => sel == null || sel.Contains("payment:" + p.Id)))
                mv.Add((p.Date, p.CreatedAt, cn + PayDesc(p), 0m, PayUsd(p)));
        }
        mv = mv.OrderBy(x => x.date).ThenBy(x => x.at).ToList();

        var rows = new List<StatementRow>();
        decimal open = 0m;
        if (from != null) open = mv.Where(x => x.date < from).Sum(x => x.debt - x.pay);
        var inRange = mv.Where(x => (from == null || x.date >= from) && (to == null || x.date <= to)).ToList();
        decimal bal = open;
        if (from != null && Math.Abs(open) > 0.004m)
            rows.Add(new StatementRow { Date = from.Value, Description = "Devreden bakiye", Balance = open, IsCarry = true });
        foreach (var x in inRange)
        {
            bal += x.debt - x.pay;
            rows.Add(new StatementRow { Date = x.date, Description = x.desc, Debt = x.debt, Pay = x.pay, Balance = bal });
        }
        return rows;
    }
}
