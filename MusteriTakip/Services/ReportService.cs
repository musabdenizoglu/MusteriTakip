using System.Globalization;
using ClosedXML.Excel;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Models.ViewModels;

namespace MusteriTakip.Services;

/// <summary>Raporların ortak verisi: istek başına bir kez yüklenir (salt okunur, AsNoTracking).</summary>
public class ReportData
{
    public List<Customer> Customers { get; init; } = new();
    public List<Expense> Expenses { get; init; } = new();
    /// <summary>Tüm kayıtlar (siparişler ve eski borçlar).</summary>
    public List<(Customer C, OrderRecord R)> AllRecords { get; init; } = new();
    /// <summary>Yalnız siparişler: eski borç / açılış bakiyesi kayıtları ciroya, sipariş sayısına ve kâra girmez.</summary>
    public List<(Customer C, OrderRecord R)> Orders { get; init; } = new();
    public List<(Customer C, Payment P)> Pays { get; init; } = new();
    /// <summary>Kayıt olan yıllar (en yeni üstte; bu yıl her zaman var).</summary>
    public List<int> Years { get; init; } = new();
}

/// <summary>
/// Raporlar sayfasının bütün hesapları. Tek kaydın değeri her zaman LedgerService'ten gelir; burada yalnız toplanır:
/// Kâr = Ciro − Maliyet (LedgerService.RecordCost; çizim ücreti maliyet değildir, kârda kalır);
/// altın kârı (gr) dolar kârından ayrıdır ve dolara çevrilmez (LedgerService.GoldProfit — işçilik milyeminden doğar);
/// eski borç kayıtları ciroya, sipariş sayısına ve kâra girmez, kalan bakiyeye ve altın çıkışına girer;
/// tahsilat kasaya giren nakittir (PayCash), altın borcuna sayılan kısmı PayCash − PayUsd;
/// gider dolar karşılığıyla alınır (kuru girilmemiş gider 0 $ sayılır ve uyarı gösterilir).
/// Alacaklar her zaman bugünkü bakiyedir, seçilen dönemden etkilenmez.
/// Veri yalnız okunur. SQLite decimal toplamayı sunucuda yapamadığı ve maliyet C# kodunda hesaplandığı için
/// gruplama, tek seferde yüklenen veri üzerinde bellekte yapılır.
/// </summary>
public class ReportService
{
    private readonly LedgerService _ledger;
    private ReportData? _data;
    public ReportService(LedgerService ledger) { _ledger = ledger; }

    public async Task<ReportData> DataAsync()
    {
        if (_data != null) return _data;
        var cs = await _ledger.LoadCustomersAsync();
        var ex = await _ledger.LoadExpensesAsync();
        _data = Build(cs, ex);
        return _data;
    }

    public static ReportData Build(List<Customer> cs, List<Expense> ex)
    {
        var all = cs.SelectMany(c => c.Records.Select(r => (c, r))).ToList();
        var pays = cs.SelectMany(c => c.Payments.Select(p => (c, p))).ToList();
        var dates = all.Select(x => x.r.Date).Concat(pays.Select(x => x.p.Date)).Concat(ex.Select(e => e.Date));
        return new ReportData
        {
            Customers = cs,
            Expenses = ex,
            AllRecords = all,
            Orders = all.Where(x => !x.r.IsDebt).ToList(),
            Pays = pays,
            Years = dates.Select(d => d.Year).Append(Dates.Today.Year).Distinct().OrderByDescending(y => y).ToList()
        };
    }

    // ---------------- Ortak hesaplar ----------------

    static readonly StringComparer ByName = StringComparer.Create(Fmt.Tr, false);

    static decimal Cost(OrderRecord r) => LedgerService.RecordCost(r) ?? 0m;
    static decimal Gider(Expense e) => LedgerService.ExpenseUsd(e) ?? 0m;
    static int Days(DateOnly d) => Math.Max(0, Dates.Today.DayNumber - d.DayNumber);

    public static string Pct(decimal? v) => v is not { } x ? "—" : (x > 0 ? "+" : x < 0 ? "−" : "") + Math.Abs(x).ToString("#,##0.0", Fmt.Tr) + "%";
    public static string Money(decimal v, string unit) => unit == "gr" ? Fmt.Gr(v) : unit == "tl" ? Fmt.Tl(v) : Fmt.Usd(v);
    public static string Signed(decimal v, string unit = "usd") => (v > 0 ? "+" : v < 0 ? "−" : "") + Money(Math.Abs(v), unit);

    static bool KindOk(OrderRecord r, string kind) => kind == "" || r.Kind == (kind == "altin" ? IslemTuru.Altin : IslemTuru.Kalip);

    /// <summary>Verilen kayıtların nakit toplamları. Sipariş türü süzgeci yalnız sipariş kaynaklı değerleri etkiler.</summary>
    static T Cash<T>(T row, IEnumerable<OrderRecord> recs, IEnumerable<Payment> pays, IEnumerable<Expense> exps, Func<DateOnly, bool> inPer, string kind = "") where T : CashRow
    {
        foreach (var r in recs)
        {
            if (r.IsDebt || !inPer(r.Date) || !KindOk(r, kind)) continue;
            row.Orders++; row.Ciro += r.Price ?? 0m; row.Cost += Cost(r);
        }
        foreach (var p in pays)
        {
            if (!inPer(p.Date)) continue;
            var cash = LedgerService.PayCash(p);
            row.Tahsilat += cash; row.ToGold += cash - LedgerService.PayUsd(p);
        }
        foreach (var e in exps)
        {
            if (!inPer(e.Date)) continue;
            row.Gider += Gider(e);
            if (!(e.Rate > 0)) row.MissingRate++;
        }
        return row;
    }

    static T Gold<T>(T row, IEnumerable<OrderRecord> recs, IEnumerable<Payment> pays, Func<DateOnly, bool> inPer) where T : GoldRow
    {
        foreach (var r in recs)
        {
            if (!inPer(r.Date)) continue;
            var g = LedgerService.RecGoldOut(r);
            row.Out += g;
            if (r.IsDebt) row.OutDebt += g;
            row.Profit += LedgerService.GoldProfit(r);
        }
        foreach (var p in pays)
        {
            if (!inPer(p.Date)) continue;
            var g = LedgerService.GoldPaid(p);
            if (p.PayType != OdemeTuru.Gram) row.CashEq += g;
            else if (Ui.IsHurda(p)) row.Hurda += g;
            else row.Has += g;
        }
        return row;
    }

    internal static CashRow CashOf(ReportData d, string label, Func<DateOnly, bool> inPer, string kind = "") =>
        Cash(new CashRow { Label = label }, d.AllRecords.Select(x => x.R), d.Pays.Select(x => x.P), d.Expenses, inPer, kind);

    internal static GoldRow GoldOf(ReportData d, string label, Func<DateOnly, bool> inPer) =>
        Gold(new GoldRow { Label = label }, d.AllRecords.Select(x => x.R), d.Pays.Select(x => x.P), inPer);

    static Func<DateOnly, bool> MonthOf(int y, int m) => d => d.Year == y && d.Month == m;

    /// <summary>Bugünkü bakiye ve son ödeme bilgisi (tüm kayıtlardan).</summary>
    static BalanceRow Balance(Customer c)
    {
        var t = LedgerService.CustomerTotals(c);
        DateOnly? lastPay = c.Payments.Count > 0 ? c.Payments.Max(p => p.Date) : null;
        var since = lastPay ?? (c.Records.Count > 0 ? c.Records.Min(r => r.Date) : Dates.Today);
        return new BalanceRow { Id = c.Id, Name = c.Name, Rest = Math.Round(t.Rest, 2), GoldRest = Math.Round(t.GoldRest, 3), LastPay = lastPay, Days = Days(since) };
    }

    static ReceivableVm Receivable(IEnumerable<BalanceRow> all, bool gold)
    {
        var rows = all.Select(b => (b.Id, b.Name, Value: gold ? b.GoldRest : b.Rest, Debt: gold ? b.GoldDebtor : b.UsdDebtor, Credit: gold ? b.GoldCreditor : b.UsdCreditor)).ToList();
        var debt = rows.Where(x => x.Debt).OrderByDescending(x => x.Value).ThenBy(x => x.Name, ByName).ToList();
        var cred = rows.Where(x => x.Credit).ToList();
        return new ReceivableVm
        {
            Unit = gold ? "gr" : "usd",
            Total = debt.Sum(x => x.Value), Count = debt.Count,
            Credit = -cred.Sum(x => x.Value), CreditCount = cred.Count,
            Top = debt.Take(5).Select(x => (x.Id, x.Name, x.Value)).ToList()
        };
    }

    // ---------------- Seçim ----------------

    /// <summary>Adresteki seçimi çözer; hiçbir şey seçilmediyse bu ay.</summary>
    public async Task<RepState> StateAsync(RepQuery q)
    {
        var d = await DataAsync();
        var today = Dates.Today;
        var year = q.Year is >= 2000 and <= 2100 ? q.Year.Value : today.Year;
        var month = q.Month == "all" ? 0
            : int.TryParse(q.Month, NumberStyles.None, CultureInfo.InvariantCulture, out var m) && m is >= 1 and <= 12 ? m
            : q.Year != null && string.IsNullOrEmpty(q.Month) ? 0 : today.Month;
        return new RepState
        {
            Per = RepPeriod.Create(year, month, today),
            Years = d.Years.Append(year).Distinct().OrderByDescending(y => y).ToList(),
            Tab = RepState.Tabs.Any(t => t.Key == q.Tab) ? q.Tab! : "ozet",
            Kind = q.Kind is "altin" or "kalip" ? q.Kind : "",
            Unit = q.Unit == "tl" ? "tl" : "usd",
            Days = q.Days is 30 or 90 ? q.Days.Value : 60
        };
    }

    public async Task<ReportsPageVm> PageAsync(RepQuery q)
    {
        var s = await StateAsync(q);
        var d = await DataAsync();
        var vm = new ReportsPageVm { S = s };
        switch (s.Tab)
        {
            case "nakit": vm.Cash = CashTab(d, s); break;
            case "altin": vm.Gold = GoldTab(d, s); break;
            case "kontrol": vm.Control = ControlTab(d, s.Days); break;
            default: vm.Summary = SummaryTab(d, s); break;
        }
        return vm;
    }

    // ---------------- 1) Özet ----------------

    static SummaryVm SummaryTab(ReportData d, RepState s)
    {
        var per = s.Per;
        var bal = d.Customers.Select(Balance).ToList();
        var vm = new SummaryVm
        {
            Cash = CashOf(d, per.Label, per.Contains),
            Gold = GoldOf(d, per.Label, per.Contains),
            Usd = Receivable(bal, false),
            Gr = Receivable(bal, true),
            Issues = Recon(d).Issues,
            Empty = !AnyIn(d, per.Contains),
            HasFuture = per.Partial && AnyIn(d, x => x > per.CmpTo && x <= per.To)
        };
        if (per.NotStarted) return vm;
        bool InCur(DateOnly x) => x >= per.From && x <= per.CmpTo;
        bool InPrev(DateOnly x) => x >= per.PrevFrom && x <= per.PrevTo;
        var c = CashOf(d, "", InCur); var cp = CashOf(d, "", InPrev);
        var g = GoldOf(d, "", InCur); var gp = GoldOf(d, "", InPrev);
        vm.Profit = new PeriodRow { Label = "Kâr", Cur = c.Profit, Prev = cp.Profit };
        vm.Tahsilat = new PeriodRow { Label = "Tahsilat", Cur = c.Tahsilat, Prev = cp.Tahsilat };
        vm.GoldProfit = new PeriodRow { Label = "Altın kârı", Cur = g.Profit, Prev = gp.Profit, Unit = "gr" };
        vm.Has = new PeriodRow { Label = "Gelen has", Cur = g.Has, Prev = gp.Has, Unit = "gr" };
        vm.Hurda = new PeriodRow { Label = "Gelen hurda", Cur = g.Hurda, Prev = gp.Hurda, Unit = "gr" };
        return vm;
    }

    internal static bool AnyIn(ReportData d, Func<DateOnly, bool> inPer) =>
        d.AllRecords.Any(x => inPer(x.R.Date)) || d.Pays.Any(x => inPer(x.P.Date)) || d.Expenses.Any(e => inPer(e.Date));

    // ---------------- 2) Nakit ----------------

    static CashVm CashTab(ReportData d, RepState s)
    {
        var per = s.Per; var y = per.Year;
        var rows = d.Customers.Select(c =>
            Cash(new CashCustRow { Id = c.Id, Label = c.Name, Bal = Balance(c) }, c.Records, c.Payments, Array.Empty<Expense>(), per.Contains, s.Kind)).ToList();
        return new CashVm
        {
            Total = CashOf(d, per.Label, per.Contains, s.Kind),
            Months = Enumerable.Range(1, 12).Select(m => CashOf(d, Fmt.Month(y, m), MonthOf(y, m), s.Kind)).ToList(),
            YearTotal = CashOf(d, "Toplam", x => x.Year == y, s.Kind),
            // Dönemde hareketi olmayan ama bugün borcu (ya da fazla ödemesi) olan müşteri de listede kalır
            Customers = rows.Where(r => r.Orders > 0 || r.Tahsilat != 0 || r.Bal.UsdDebtor || r.Bal.UsdCreditor)
                .OrderByDescending(r => r.Ciro).ThenByDescending(r => r.Bal.Rest).ThenBy(r => r.Label, ByName).ToList(),
            Receivable = Receivable(rows.Select(r => r.Bal), false),
            Kinds = s.Kind != "" ? new() : d.Orders.Where(x => per.Contains(x.R.Date)).GroupBy(x => x.R.Kind)
                .Select(g => Cash(new CashRow { Label = Fmt.KindText(g.Key) is { Length: > 0 } t ? t : "Diğer" }, g.Select(x => x.R), Array.Empty<Payment>(), Array.Empty<Expense>(), _ => true))
                .OrderByDescending(r => r.Ciro).ToList(),
            Exp = ExpenseTypes(d, per, s.Unit),
            Compare = per.NotStarted ? null : Compare(d, per, s.Kind),
            Years = d.Years.OrderBy(v => v).Select(v => CashOf(d, v.ToString(), x => x.Year == v, s.Kind)).Where(r => r.Orders > 0).ToList(),
            Empty = !d.Orders.Any(x => per.Contains(x.R.Date)) && !d.Pays.Any(x => per.Contains(x.P.Date) && LedgerService.PayCash(x.P) != 0) && !d.Expenses.Any(e => per.Contains(e.Date))
        };
    }

    static ExpenseTypesVm ExpenseTypes(ReportData d, RepPeriod per, string unit)
    {
        var tl = unit == "tl";
        decimal V(Expense e) => tl ? e.Amount : Gider(e);
        // Grafik ve renkler yılın tamamına göre: 7'den fazla tür varsa en büyük 6 tür + Diğer
        var year = d.Expenses.Where(e => e.Date.Year == per.Year).ToList();
        var names = year.GroupBy(LedgerService.ExpenseLabel).OrderByDescending(g => g.Sum(V)).Select(g => g.Key).ToList();
        var shown = names.Count > 7 ? names.Take(6).ToList() : names;
        RepSeries Series(string n, string color, Func<Expense, bool> f) =>
            new() { Name = n, Color = color, Data = Enumerable.Range(1, 12).Select(m => year.Where(e => e.Date.Month == m && f(e)).Sum(V)).ToList() };
        var series = shown.Select((n, i) => Series(n, "cat-" + (i + 1), e => LedgerService.ExpenseLabel(e) == n)).ToList();
        if (names.Count > shown.Count) series.Add(Series("Diğer türler", "cat-other", e => !shown.Contains(LedgerService.ExpenseLabel(e))));
        return new ExpenseTypesVm
        {
            Series = series,
            Tags = year.Where(e => per.Contains(e.Date)).GroupBy(LedgerService.ExpenseLabel)
                .Select(g => new ExpTag { Name = g.Key, Usd = g.Sum(Gider), Tl = g.Sum(e => e.Amount), Count = g.Count(), Color = shown.IndexOf(g.Key) is >= 0 and var i ? "cat-" + (i + 1) : "cat-other" })
                .OrderByDescending(t => tl ? t.Tl : t.Usd).ThenBy(t => t.Name, ByName).ToList()
        };
    }

    static PeriodCompareVm Compare(ReportData d, RepPeriod per, string kind)
    {
        bool InCur(DateOnly x) => x >= per.From && x <= per.CmpTo;
        bool InPrev(DateOnly x) => x >= per.PrevFrom && x <= per.PrevTo;
        var C = CashOf(d, per.CmpLabel, InCur, kind); var P = CashOf(d, per.PrevLabel, InPrev, kind);
        var vm = new PeriodCompareVm
        {
            MissingRate = C.MissingRate + P.MissingRate,
            Rows = new()
            {
                new PeriodRow { Label = "Ciro", Prev = P.Ciro, Cur = C.Ciro },
                new PeriodRow { Label = "Tahsilat", Prev = P.Tahsilat, Cur = C.Tahsilat },
                new PeriodRow { Label = "Gider", Prev = P.Gider, Cur = C.Gider, Dir = -1 },
                new PeriodRow { Label = "Net (Tahsilat − Gider)", Prev = P.Net, Cur = C.Net }
            }
        };
        foreach (var r in vm.Rows.Where(r => r.Big))
        {
            // Gider artışı "dikkat gerektiriyor"; ciro, tahsilat ya da net düşüşü "olumsuz"
            var (result, tone) = r.Good == true ? ("olumlu", "ok") : r.Dir < 0 ? ("dikkat gerektiriyor", "warn") : ("olumsuz", "bad");
            vm.Notes.Add(new($"{r.Label} {per.PrevLabel} dönemine göre {Fmt.Usd(Math.Abs(r.Diff))} {(r.Diff > 0 ? "arttı" : "azaldı")} ({(r.Pct != null ? Pct(r.Pct) : "önceki dönem 0")})", result, tone));
        }

        // Köprü: önceki dönem cirosu → farka en çok etki eden 5 müşteri → Diğer müşteriler → seçilen dönem cirosu
        var deltas = d.Orders.Where(x => KindOk(x.R, kind) && (InCur(x.R.Date) || InPrev(x.R.Date))).GroupBy(x => x.C.Id)
            .Select(g => (id: g.Key, n: g.First().C.Name, dv: g.Sum(x => InCur(x.R.Date) ? x.R.Price ?? 0m : -(x.R.Price ?? 0m))))
            .Where(x => Math.Abs(x.dv) > 0.004m)
            .OrderByDescending(x => Math.Abs(x.dv)).ToList();
        if (deltas.Count > 0)
        {
            var run = P.Ciro;
            vm.Bridge.Add(new BridgeStep { Name = per.PrevLabel + " cirosu", From = 0, To = P.Ciro, Value = P.Ciro });
            void Step(string n, decimal dv, int? id)
            {
                var a = run; run += dv;
                vm.Bridge.Add(new BridgeStep { Name = n, From = Math.Min(a, run), To = Math.Max(a, run), Value = dv, Kind = dv >= 0 ? "up" : "down", CustomerId = id });
            }
            foreach (var x in deltas.Take(5)) Step(x.n, x.dv, x.id);
            if (deltas.Count > 5) Step("Diğer müşteriler", deltas.Skip(5).Sum(x => x.dv), null);
            vm.Bridge.Add(new BridgeStep { Name = per.CmpLabel + " cirosu", From = 0, To = C.Ciro, Value = C.Ciro });
            vm.BridgeMismatch = Math.Abs(run - C.Ciro) > 0.01m;
            var ix = 0;
            foreach (var x in deltas.Take(3)) vm.Notes.Add(new("Ciro farkı", $"{++ix}. etki: {x.n}, {Signed(x.dv)}", x.dv > 0 ? "ok" : "bad"));
        }
        if (vm.Notes.Count == 0) vm.Notes.Add(new($"{per.CmpLabel} ile {per.PrevLabel} arasında önemli bir fark yok."));
        return vm;
    }

    // ---------------- 3) Altın ----------------

    static GoldVm GoldTab(ReportData d, RepState s)
    {
        var per = s.Per; var y = per.Year;
        var rows = d.Customers.Select(c => Gold(new GoldCustRow { Id = c.Id, Label = c.Name, Bal = Balance(c) }, c.Records, c.Payments, per.Contains)).ToList();
        return new GoldVm
        {
            Total = GoldOf(d, per.Label, per.Contains),
            Months = Enumerable.Range(1, 12).Select(m => GoldOf(d, Fmt.Month(y, m), MonthOf(y, m))).ToList(),
            YearTotal = GoldOf(d, "Toplam", x => x.Year == y),
            Customers = rows.Where(r => r.Any || r.Bal.GoldDebtor || r.Bal.GoldCreditor)
                .OrderByDescending(r => r.Out).ThenByDescending(r => r.Bal.GoldRest).ThenBy(r => r.Label, ByName).ToList(),
            Receivable = Receivable(rows.Select(r => r.Bal), true),
            Years = d.Years.OrderBy(v => v).Select(v => GoldOf(d, v.ToString(), x => x.Year == v)).Where(r => r.Any).ToList()
        };
    }

    // ---------------- 4) Kontrol ----------------

    static ControlVm ControlTab(ReportData d, int days) => new()
    {
        Recon = Recon(d),
        Days = days,
        Inactive = d.Orders.GroupBy(x => x.C.Id)
            .Select(g =>
            {
                var c = g.First().C;
                var last = g.Max(x => x.R.Date);
                return new InactiveRow { Id = c.Id, Name = c.Name, LastOrder = last, Days = Days(last), Orders = g.Count(), Rest = LedgerService.CustomerTotals(c).Rest };
            })
            .Where(r => r.Days > days)
            .OrderByDescending(r => r.Days).ThenBy(r => r.Name, ByName).ToList(),
        Debtors = d.Customers.Select(Balance).Where(b => b.UsdDebtor || b.GoldDebtor)
            .OrderByDescending(b => b.Days).ThenByDescending(b => b.Rest).ThenBy(b => b.Name, ByName).ToList()
    };

    /// <summary>Kasa ve Bakiye Kontrolü: tüm kayıtlar, dönemden bağımsız.</summary>
    internal static ReconVm Recon(ReportData d)
    {
        var vm = new ReconVm();
        // Kasa ile müşteri bakiyeleri karşılaştırılırken eski borçlar da sayılır (bakiyenin parçasıdır)
        vm.CiroAll = d.AllRecords.Sum(x => x.R.Price ?? 0m);
        vm.TahsilatCash = d.Pays.Sum(x => LedgerService.PayCash(x.P));
        vm.GoldEqCash = d.Pays.Sum(x => LedgerService.PayCash(x.P) - LedgerService.PayUsd(x.P));
        var credits = new List<string>(); var stale = new List<string>(); var dups = new List<string>(); var zero = new List<string>(); var noRec = new List<string>();
        foreach (var c in d.Customers)
        {
            var rest = LedgerService.CustomerTotals(c).Rest;
            if (rest > 0.005m)
            {
                vm.Debt += rest; vm.DebtorCount++;
                var last = c.Records.Select(r => r.Date).Concat(c.Payments.Select(p => p.Date)).DefaultIfEmpty(Dates.Today).Max();
                if (Days(last) > 45) stale.Add($"{c.Name} {Fmt.Usd(rest)}");
            }
            else if (rest < -0.005m) { vm.Credit += -rest; credits.Add($"{c.Name} {Fmt.Usd(-rest)}"); }
            foreach (var p in c.Payments)
                if (p.PayType == OdemeTuru.Gram ? !((p.Gram ?? 0m) > 0) : !(p.Amount > 0)) zero.Add($"{c.Name} ({Fmt.Date(p.Date)})");
            foreach (var g in c.Payments.Where(p => p.Amount > 0 || p.Gram > 0).GroupBy(p => (p.Date, p.Amount, p.PayType, p.Gram)).Where(g => g.Count() > 1))
                dups.Add($"{c.Name} {(g.Key.PayType == OdemeTuru.Gram ? Fmt.Gr(g.Key.Gram) : Fmt.Usd(g.Key.Amount))} ({Fmt.Date(g.Key.Date)}, {g.Count()} kez)");
            if (c.Records.Count == 0 && c.Payments.Count > 0) noRec.Add(c.Name);
        }
        var noRate = d.Expenses.Where(e => !(e.Rate > 0)).OrderByDescending(e => e.Date).Select(e => $"{LedgerService.ExpenseLabel(e)} ({Fmt.Date(e.Date)})").ToList();
        vm.Checks = new()
        {
            new() { Title = "Alacaklı müşteri (fazla ödeme)", Items = credits, Hint = "Ödemesi borcundan fazla; iade ya da yeni siparişe mahsup edilebilir." },
            new() { Title = "45 günden uzun süredir hareketi olmayan borçlu", Items = stale, Hint = "Hatırlatma mesajı göndermeyi düşünün." },
            new() { IsError = true, Title = "Olası mükerrer ödeme (aynı gün, aynı tutar)", Items = dups, Hint = "İki kez girilmiş olabilir; kontrol edin." },
            new() { IsError = true, Title = "Tutarı 0 ya da boş ödeme", Items = zero, Hint = "Eksik girilmiş kayıt olabilir." },
            new() { Title = "Siparişi olmayıp sadece ödemesi olan müşteri", Items = noRec, Hint = "Önceki dönemden devir ya da hatalı müşteri seçimi olabilir." },
            new() { IsError = true, Title = "Dolar karşılığı eksik gider", Items = noRate, Hint = "Raporlarda bu giderler 0 $ sayılıyor; Giderler sayfasından kuru girin." }
        };
        return vm;
    }

    // ---------------- Müşteri özeti (müşteri sayfası) ----------------

    /// <summary>Müşteri Özeti: tüm yılların kayıtlarıyla müşteri verilmelidir.</summary>
    public static CustInsightVm Insight(Customer full)
    {
        var all = LedgerService.CustomerTotals(full);
        int? D(DateOnly? x) => x is { } v ? Days(v) : null;
        // Sipariş kutuları: eski borç kayıtları sayılmaz
        var orders = full.Records.Where(r => !r.IsDebt && r.Price != null).ToList();
        int? dr = D(orders.Count > 0 ? orders.Max(r => r.Date) : null);
        int? dp = D(full.Payments.Count > 0 ? full.Payments.Max(p => p.Date) : null);
        decimal Sum(int from, int to) => orders.Where(r => Days(r.Date) >= from && Days(r.Date) < to).Sum(r => r.Price ?? 0m);
        var r90 = Sum(0, 90); var p90 = Sum(90, 180);
        var vm = new CustInsightVm
        {
            HasAny = full.Records.Count > 0 || full.Payments.Count > 0,
            Ratio = all.Ciro > 0 ? Math.Min(100m, Math.Max(0m, all.Paid / all.Ciro * 100m)) : 0m,
            DaysOrder = dr,
            DaysPay = dp,
            Avg = orders.Count > 0 ? orders.Sum(r => r.Price ?? 0m) / orders.Count : 0m,
            Last90 = r90,
            Trend = p90 != 0 ? (r90 - p90) / p90 * 100m : null
        };
        if (all.Rest <= 0.005m) { vm.PillCls = "ok"; vm.PillTxt = "Hesap temiz"; vm.Text = all.Rest < -0.005m ? "Ödemesi borcundan fazla; alacaklı görünüyor." : "Tüm siparişlerin ödemesi tamamlanmış."; }
        else if (dp == null) { vm.PillCls = "bad"; vm.PillTxt = "Takip önerilir"; vm.Text = "Henüz ödeme alınmamış, kalan " + Fmt.Usd(all.Rest) + "."; }
        else if (dp >= 45) { vm.PillCls = "bad"; vm.PillTxt = "Takip önerilir"; vm.Text = dp + " gündür ödeme gelmedi, kalan " + Fmt.Usd(all.Rest) + "."; }
        else if (dp >= 20) { vm.PillCls = "warn"; vm.PillTxt = "Yakında hatırlat"; vm.Text = "Son ödeme " + CustInsightVm.Ago(dp) + ", kalan " + Fmt.Usd(all.Rest) + "."; }
        else { vm.PillCls = "info"; vm.PillTxt = "Düzenli"; vm.Text = "Son ödeme " + CustInsightVm.Ago(dp) + ", kalan " + Fmt.Usd(all.Rest) + "."; }
        return vm;
    }

    // ---------------- Excel'e aktar ----------------

    /// <summary>Nakit ya da Altın sekmesi: seçili dönemin rakamları, aylık tablo ve müşteri tablosu ayrı sayfalarda (ekrandaki verinin aynısı).</summary>
    public async Task<(byte[] bytes, string file)?> ExcelAsync(RepQuery q)
    {
        var s = await StateAsync(q);
        var d = await DataAsync();
        if (s.Tab is not ("nakit" or "altin")) return null;
        using var wb = new XLWorkbook();
        if (s.Tab == "nakit") CashExcel(wb, CashTab(d, s), s); else GoldExcel(wb, GoldTab(d, s), s);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        var per = s.Per.Month == 0 ? s.Per.Year.ToString() : $"{s.Per.Year}-{s.Per.Month:00}";
        var kind = s.Tab == "nakit" && s.Kind != "" ? "-" + s.Kind : "";
        return (ms.ToArray(), $"{(s.Tab == "nakit" ? "Nakit" : "Altin")}-Raporu-{per}{kind}.xlsx");
    }

    const string XUsd = "#,##0.00", XGr = "#,##0.000", XInt = "0", XPct = "0.0", XDate = "dd.MM.yyyy";

    static void CashExcel(XLWorkbook wb, CashVm vm, RepState s)
    {
        var t = vm.Total;
        var kind = s.Kind == "" ? "" : $" — yalnız {s.KindLabel} siparişleri";
        var facts = new List<(string, object?, string)>
        {
            ("Dönem", s.Per.Label, ""),
            ("Sipariş türü (Sipariş, Ciro, Maliyet, Kâr)", s.Kind == "" ? "Tümü" : s.KindLabel, ""),
            ("Sipariş" + kind, t.Orders, XInt), ("Ciro ($)" + kind, t.Ciro, XUsd), ("Maliyet ($)" + kind, t.Cost, XUsd), ("Kâr ($, giderler düşülmemiştir)" + kind, t.Profit, XUsd),
            ("Tahsilat ($)", t.Tahsilat, XUsd), ("Gider ($)", t.Gider, XUsd), ("Tahsilat − Gider ($)", t.Net, XUsd),
            ("Tahsilatın altın borcuna sayılan kısmı ($)", t.ToGold, XUsd),
            ($"Toplam dolar alacağı ($, bugün {Fmt.Date(Dates.Today)})", vm.Receivable.Total, XUsd),
            ("Müşterilerin fazla ödemesi ($, alacaktan düşülmedi)", vm.Receivable.Credit, XUsd)
        };
        if (t.MissingRate > 0) facts.Add(("Uyarı", $"{t.MissingRate} giderde kur girilmemiş; dolar karşılığı 0 sayıldı.", ""));
        Facts(wb.AddWorksheet("Rakamlar"), facts);

        Table(wb.AddWorksheet($"Aylık {s.Per.Year}"),
            new[] { "Ay", "Sipariş", "Ciro ($)", "Maliyet ($)", "Kâr ($)", "Tahsilat ($)", "Altın borcuna sayılan ($)", "Gider ($)", "Tahsilat − Gider ($)" },
            new[] { "", XInt, XUsd, XUsd, XUsd, XUsd, XUsd, XUsd, XUsd },
            vm.Months.Append(vm.YearTotal).Select(m => new object?[] { m.Label, m.Orders, m.Ciro, m.Cost, m.Profit, m.Tahsilat, m.ToGold, m.Gider, m.Net }));

        Table(wb.AddWorksheet("Müşteriler"),
            new[] { "Müşteri", "Sipariş", "Ciro ($)", "Maliyet ($)", "Kâr ($)", "Kâr oranı (%)", "Tahsilat ($)", "Kalan ($, bugün)", "Son ödeme", "Gecikme grubu" },
            new[] { "", XInt, XUsd, XUsd, XUsd, XPct, XUsd, XUsd, XDate, "" },
            vm.Customers.Select(r => new object?[] { r.Label, r.Orders, r.Ciro, r.Cost, r.Profit, r.Ratio, r.Tahsilat, r.Bal.Rest, LastPay(r.Bal), r.Bal.UsdDebtor ? r.Bal.Group : null })
                .Append(new object?[] { "Toplam (Kalan: yalnız borçlular)", t.Orders, t.Ciro, t.Cost, t.Profit, t.Ciro != 0 ? t.Profit / t.Ciro * 100m : null, t.Tahsilat, vm.Receivable.Total, null, null }));

        Table(wb.AddWorksheet("Gider türleri"),
            new[] { "Gider türü", "Adet", "Dolar karşılığı ($)", "Tutar (₺)" }, new[] { "", XInt, XUsd, XUsd },
            vm.Exp.Tags.Select(x => new object?[] { x.Name, x.Count, x.Usd, x.Tl })
                .Append(new object?[] { "Toplam", vm.Exp.Tags.Sum(x => x.Count), vm.Exp.Tags.Sum(x => x.Usd), vm.Exp.Tags.Sum(x => x.Tl) }));
    }

    static void GoldExcel(XLWorkbook wb, GoldVm vm, RepState s)
    {
        var t = vm.Total;
        Facts(wb.AddWorksheet("Rakamlar"), new()
        {
            ("Dönem", s.Per.Label, ""),
            ("Altın çıkış (gr)", t.Out, XGr), ("  bunun eski borç kayıtlarından gelen kısmı (gr)", t.OutDebt, XGr),
            ("Gelen has (gr)", t.Has, XGr), ("Gelen hurda (gr, has karşılığı)", t.Hurda, XGr), ("Fiilen gelen altın: has + hurda (gr)", t.In, XGr),
            ("Nakitle kapatılan (gr)", t.CashEq, XGr), ("Altın borcundan düşen toplam (gr)", t.Settled, XGr),
            ("Altın kârı (gr)", t.Profit, XGr),
            ($"Kalan altın alacağı (gr, bugün {Fmt.Date(Dates.Today)})", vm.Receivable.Total, XGr),
            ("Müşterilerin fazla ödemesi (gr, alacaktan düşülmedi)", vm.Receivable.Credit, XGr)
        });

        Table(wb.AddWorksheet($"Aylık {s.Per.Year}"),
            new[] { "Ay", "Altın çıkış (gr)", "Has (gr)", "Hurda (gr has)", "Gelen: has + hurda (gr)", "Nakitle kapatılan (gr)", "Altın kârı (gr)" },
            new[] { "", XGr, XGr, XGr, XGr, XGr, XGr },
            vm.Months.Append(vm.YearTotal).Select(m => new object?[] { m.Label, m.Out, m.Has, m.Hurda, m.In, m.CashEq, m.Profit }));

        Table(wb.AddWorksheet("Müşteriler"),
            new[] { "Müşteri", "Altın çıkış (gr)", "Has (gr)", "Hurda (gr has)", "Nakitle kapatılan (gr)", "Altın kârı (gr)", "Kalan (gr, bugün)", "Son ödeme", "Gecikme grubu" },
            new[] { "", XGr, XGr, XGr, XGr, XGr, XGr, XDate, "" },
            vm.Customers.Select(r => new object?[] { r.Label, r.Out, r.Has, r.Hurda, r.CashEq, r.Profit, r.Bal.GoldRest, LastPay(r.Bal), r.Bal.GoldDebtor ? r.Bal.Group : null })
                .Append(new object?[] { "Toplam (Kalan: yalnız borçlular)", t.Out, t.Has, t.Hurda, t.CashEq, t.Profit, vm.Receivable.Total, null, null }));
    }

    static object LastPay(BalanceRow b) => b.LastPay is { } d ? d.ToDateTime(TimeOnly.MinValue) : "Ödeme yok";

    static void Put(IXLCell c, object? v, string format)
    {
        c.Value = v switch
        {
            null => Blank.Value,
            string x => x,
            int x => x,
            decimal x => Math.Round(x, format == XGr ? 3 : format == XPct ? 1 : 2, MidpointRounding.AwayFromZero),
            DateTime x => x,
            _ => throw new ArgumentException("Beklenmeyen hücre türü")
        };
        if (format != "" && v is not (null or string)) c.Style.NumberFormat.Format = format;
    }

    static void Facts(IXLWorksheet ws, List<(string Label, object? Value, string Format)> rows)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            ws.Cell(i + 1, 1).Value = rows[i].Label;
            Put(ws.Cell(i + 1, 2), rows[i].Value, rows[i].Format);
            ws.Cell(i + 1, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        }
        ws.Column(1).Style.Font.Bold = true;
        ws.Columns(1, 2).AdjustToContents();
    }

    /// <summary>Başlık + satırlar; son satır toplamdır.</summary>
    static void Table(IXLWorksheet ws, string[] head, string[] formats, IEnumerable<object?[]> rows)
    {
        for (var c = 0; c < head.Length; c++) ws.Cell(1, c + 1).Value = head[c];
        var h = ws.Range(1, 1, 1, head.Length);
        h.Style.Font.Bold = true;
        h.Style.Fill.BackgroundColor = XLColor.FromHtml("#E9EFF7");
        ws.SheetView.FreezeRows(1);
        var i = 1;
        foreach (var r in rows)
        {
            i++;
            for (var c = 0; c < r.Length; c++) Put(ws.Cell(i, c + 1), r[c], formats[c]);
        }
        var foot = ws.Range(i, 1, i, head.Length);
        foot.Style.Font.Bold = true;
        foot.Style.Border.TopBorder = XLBorderStyleValues.Thin;
        ws.Columns(1, head.Length).AdjustToContents();
    }
}
