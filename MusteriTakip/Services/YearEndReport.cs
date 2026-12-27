using System.Text.Json;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Models.ViewModels;

namespace MusteriTakip.Services;

/// <summary>
/// Yıl Sonu Raporu'nun hesapları. Kurallar Raporlar sayfasıyla aynıdır (ReportService); farkları:
/// net kâr = ciro − maliyet − gider, bakiyeler bugünün değil 31 Aralık'ın bakiyesidir.
/// Devreden tutar, sene sonu devrinin yazdığı devir satırıyla aynı formülle hesaplanır (LedgerService.PeriodView).
/// </summary>
public static class YearEndReport
{
    public static YearEndVm Build(ReportData d, int year, DateOnly today)
    {
        var per = RepPeriod.Create(year, 0, today);
        var cash = ReportService.CashOf(d, "", per.Contains);
        var gold = ReportService.GoldOf(d, "", per.Contains);

        // Karşılaştırma: yıl bitmediyse iki yılın aynı günleri
        bool InCur(DateOnly x) => x >= per.From && x <= per.CmpTo;
        bool InPrev(DateOnly x) => x >= per.PrevFrom && x <= per.PrevTo;
        var hasPrev = ReportService.AnyIn(d, InPrev);
        decimal Net(CashRow r) => r.Profit - r.Gider;

        var vm = new YearEndVm
        {
            Year = year,
            CreatedAt = DateTime.UtcNow,
            Partial = per.Partial,
            CmpLabel = per.CmpLabel,
            PrevLabel = per.PrevLabel,
            Orders = cash.Orders, Ciro = cash.Ciro, Cost = cash.Cost, Gider = cash.Gider, MissingRate = cash.MissingRate,
            Tahsilat = cash.Tahsilat, GoldProfit = gold.Profit, Has = gold.Has, Hurda = gold.Hurda,
            NetCmp = new YearCmp { HasPrev = hasPrev, Cur = Net(ReportService.CashOf(d, "", InCur)), Prev = Net(ReportService.CashOf(d, "", InPrev)) },
            GoldCmp = new YearCmp { HasPrev = hasPrev, Cur = ReportService.GoldOf(d, "", InCur).Profit, Prev = ReportService.GoldOf(d, "", InPrev).Profit },
            Later = d.AllRecords.Count(x => x.R.Date > per.To) + d.Pays.Count(x => x.P.Date > per.To)
        };

        Months(vm, d, per);
        vm.TopCustomers = d.Orders.Where(x => per.Contains(x.R.Date)).GroupBy(x => x.C.Id)
            .Select(g => new YearItem { Id = g.Key, Name = g.First().C.Name, Value = g.Sum(x => (x.R.Price ?? 0m) - (LedgerService.RecordCost(x.R) ?? 0m)) })
            .Where(x => x.Value > 0).OrderByDescending(x => x.Value).Take(5).ToList();
        vm.TopExpenses = d.Expenses.Where(e => per.Contains(e.Date)).GroupBy(LedgerService.ExpenseLabel)
            .Select(g => new YearItem { Name = g.Key, Value = g.Sum(e => LedgerService.ExpenseUsd(e) ?? 0m) })
            .Where(x => x.Value > 0).OrderByDescending(x => x.Value).Take(3).ToList();
        vm.Balances = d.Customers.Select(c => Balance(c, per)).Where(b => b.Any)
            .OrderByDescending(b => b.UsdClose).ThenByDescending(b => b.GoldClose).ThenBy(b => b.Name, StringComparer.Create(Fmt.Tr, false)).ToList();
        vm.Checks = Checks(d, per);
        return vm;
    }

    /// <summary>En iyi ve en zayıf ay (net kâra göre). Yalnız sipariş olan aylar sayılır; en az iki ay yoksa gösterilmez.</summary>
    static void Months(YearEndVm vm, ReportData d, RepPeriod per)
    {
        var months = Enumerable.Range(1, 12)
            .Select(m => (Name: Fmt.Tr.DateTimeFormat.GetMonthName(m), Row: ReportService.CashOf(d, "", x => x.Year == per.Year && x.Month == m)))
            .Where(x => x.Row.Orders > 0)
            .Select(x => new YearItem { Name = x.Name, Value = x.Row.Profit - x.Row.Gider }).ToList();
        if (months.Count < 2) return;
        vm.BestMonth = months.MaxBy(m => m.Value);
        vm.WorstMonth = months.MinBy(m => m.Value);
    }

    static YearBalance Balance(Customer c, RepPeriod per)
    {
        var oldR = c.Records.Where(r => r.Date < per.From).ToList(); var oldP = c.Payments.Where(p => p.Date < per.From).ToList();
        var curR = c.Records.Where(r => per.Contains(r.Date)).ToList(); var curP = c.Payments.Where(p => per.Contains(p.Date)).ToList();
        var usdOpen = oldR.Sum(r => r.Price ?? 0m) - oldP.Sum(LedgerService.PayUsd);
        var goldOpen = oldR.Sum(LedgerService.RecGoldOut) - oldP.Sum(LedgerService.GoldPaid);
        var b = new YearBalance
        {
            Id = c.Id, Name = c.Name,
            UsdOpen = Math.Round(usdOpen, 2), UsdDebt = curR.Sum(r => r.Price ?? 0m), UsdPaid = curP.Sum(LedgerService.PayUsd),
            GoldOpen = Math.Round(goldOpen, 3), GoldDebt = curR.Sum(LedgerService.RecGoldOut), GoldPaid = curP.Sum(LedgerService.GoldPaid)
        };
        b.UsdClose = Math.Round(usdOpen + b.UsdDebt - b.UsdPaid, 2);
        b.GoldClose = Math.Round(goldOpen + b.GoldDebt - b.GoldPaid, 3);
        return b;
    }

    /// <summary>Yılın kayıtlarındaki hatalar (Raporlar → Kontrol'deki hata maddeleri). Müşteri müşteri çalıştırılır ki düzeltme bağlantısı verilebilsin.</summary>
    static List<YearCheck> Checks(ReportData d, RepPeriod per)
    {
        var list = new List<YearCheck>();
        void Add(ReconVm r, int? customerId)
        {
            foreach (var c in r.Checks.Where(c => c.IsError && c.Items.Count > 0))
            {
                var x = list.FirstOrDefault(y => y.Title == c.Title);
                if (x == null) list.Add(x = new YearCheck { Title = c.Title });
                x.Items.AddRange(c.Items.Select(t => new YearItem { Id = customerId, Name = t }));
            }
        }
        var cs = d.Customers.Select(c =>
        {
            var v = c.ShallowCopy();
            v.Records = c.Records.Where(r => per.Contains(r.Date)).ToList();
            v.Payments = c.Payments.Where(p => per.Contains(p.Date)).ToList();
            return v;
        }).ToList();
        var ex = d.Expenses.Where(e => per.Contains(e.Date)).ToList();
        foreach (var c in cs) Add(ReportService.Recon(ReportService.Build(new() { c }, new())), c.Id);
        Add(ReportService.Recon(ReportService.Build(new(), ex)), null);
        var all = ReportService.Recon(ReportService.Build(cs, ex));
        if (!all.Balanced)
            list.Add(new YearCheck { Title = "Kasa ile müşteri bakiyeleri tutmuyor", Items = { new YearItem { Name = $"Açıklanamayan fark {Fmt.Usd(all.Unexplained)}" } } });
        return list;
    }

    public static string ToJson(YearEndVm vm) => JsonSerializer.Serialize(vm);

    public static YearEndVm? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<YearEndVm>(json); }
        catch (JsonException) { return null; }
    }

    /// <summary>Saklanan rapordan sonra yılın rakamları değişti mi? (Karşılaştırma aralığı, müşteri adı ve numarası
    /// sayılmaz: ad düzeltilebilir, yedekten yüklemede numaralar yeniden verilir.)</summary>
    public static bool Differs(YearEndVm a, YearEndVm b)
    {
        static string Key(YearEndVm v) => string.Join("|",
            new[] { v.Orders, v.Ciro, v.Cost, v.Gider, v.Tahsilat, v.GoldProfit, v.Has, v.Hurda }.Select(x => Fmt.Num(x, 3))
            .Concat(v.Balances.Where(x => x.UsdOwes || x.UsdCredit || x.GoldOwes || x.GoldCredit).OrderBy(x => x.UsdClose).ThenBy(x => x.GoldClose)
                .Select(x => $"{Fmt.Num(x.UsdClose, 3)}:{Fmt.Num(x.GoldClose, 3)}")));
        return Key(a) != Key(b);
    }
}
