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
    /// <summary>Kayıt olan aylar ("yyyy-MM", en yeni üstte).</summary>
    public List<string> MonthKeys { get; init; } = new();
}

/// <summary>
/// Raporlar sayfasının bütün hesapları. Kurallar tek yerde:
/// Kâr = Ciro − Maliyet (maliyet: LedgerService.RecordCost — Altın: mum + gümüş + altın $ + sipariş masrafları;
/// Kalıp: mum + gümüş + sipariş masrafları; çizim ücreti maliyet değildir, kârda kalır);
/// altın kârı (gr) dolar kârından ayrı gösterilir (LedgerService.GoldProfit — siparişteki satış/gerçek milyem farkı; dolara çevrilmez,
/// hurda alımları ve nakitle altın borcu kapatma dahil değildir);
/// eski borç kayıtları ciroya, sipariş sayısına ve kâra dahil edilmez; tahsilat kasaya giren nakittir (LedgerService.PayCash);
/// gider dolar karşılığıyla alınır (kuru girilmemiş gider 0 $ sayılır ve uyarı gösterilir).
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
        var dates = all.Select(x => x.r.Date).Concat(pays.Select(x => x.p.Date)).Concat(ex.Select(e => e.Date)).ToList();
        return new ReportData
        {
            Customers = cs,
            Expenses = ex,
            AllRecords = all,
            Orders = all.Where(x => !x.r.IsDebt).ToList(),
            Pays = pays,
            Years = dates.Select(d => d.Year).Append(Dates.Today.Year).Distinct().OrderByDescending(y => y).ToList(),
            MonthKeys = dates.Select(Key).Distinct().OrderByDescending(k => k, StringComparer.Ordinal).ToList()
        };
    }

    // ---------------- Ortak hesaplar ----------------

    public static decimal Cost(OrderRecord r) => LedgerService.RecordCost(r) ?? 0m;
    public static decimal Profit(OrderRecord r) => (r.Price ?? 0m) - Cost(r);
    /// <summary>Altın kârı (gr): eski borç kayıtlarında 0.</summary>
    public static decimal GoldProfit(OrderRecord r) => LedgerService.GoldProfit(r);
    public static decimal Gider(Expense e) => LedgerService.ExpenseUsd(e) ?? 0m;
    public static string Key(DateOnly d) => d.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static (int y, int m)? ParseKey(string? k) =>
        k is { Length: 7 } && int.TryParse(k[..4], out var y) && int.TryParse(k[5..], out var m) && m is >= 1 and <= 12 ? (y, m) : null;

    public static string KeyLabel(string k) => ParseKey(k) is { } p ? Fmt.Month(p.y, p.m) : k;

    public static string PrevKey(string k)
    {
        var p = ParseKey(k)!.Value;
        return Key(new DateOnly(p.y, p.m, 1).AddMonths(-1));
    }

    public static string Pct(decimal? v) => v is not { } x ? "—" : (x > 0 ? "+" : x < 0 ? "−" : "") + Math.Abs(x).ToString("#,##0.0", Fmt.Tr) + "%";
    public static string Signed(decimal v) => (v > 0 ? "+" : v < 0 ? "−" : "") + Fmt.Usd(Math.Abs(v));

    static int Days(DateOnly d) => Math.Max(0, Dates.Today.DayNumber - d.DayNumber);

    int YearOr(int? y, ReportData d) => y is { } v && d.Years.Contains(v) ? v : Dates.Today.Year;

    /// <summary>En büyük n kalem + "Diğer" (yalnız artı değerler); renkler sırayla cat-1…, Diğer gri.</summary>
    public static List<RepSlice> TopN(IEnumerable<RepSlice> items, int n)
    {
        var pos = items.Where(x => x.Value > 0.004m).OrderByDescending(x => x.Value).ToList();
        var total = pos.Sum(x => x.Value);
        var list = pos.Count > n + 1 ? pos.Take(n).ToList() : pos;
        if (pos.Count > n + 1)
            list.Add(new RepSlice { Name = "Diğer", Value = pos.Skip(n).Sum(x => x.Value), Count = pos.Skip(n).Sum(x => x.Count), Color = "cat-other" });
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Color != "cat-other") list[i].Color = "cat-" + (i % 7 + 1);
            list[i].Pct = total > 0 ? list[i].Value / total * 100m : 0m;
        }
        return list;
    }

    T Base<T>(T vm, ReportData d, int year) where T : RepCardVm
    {
        vm.Years = d.Years;
        vm.Year = year;
        return vm;
    }

    // ---------------- Yıl — aylık özet ----------------

    public async Task<MonthlyCardVm> MonthlyAsync(int? year)
    {
        var d = await DataAsync();
        var y = YearOr(year, d);
        var recs = d.AllRecords.Where(x => x.R.Date.Year == y).ToList();
        var pays = d.Pays.Where(x => x.P.Date.Year == y).Select(x => x.P).ToList();
        var exps = d.Expenses.Where(e => e.Date.Year == y).ToList();
        var months = Enumerable.Range(1, 12).Select(m =>
        {
            var ord = recs.Where(x => x.R.Date.Month == m && !x.R.IsDebt).Select(x => x.R).ToList();
            return new MonthRow
            {
                Month = m,
                Jobs = ord.Count,
                Ciro = ord.Sum(r => r.Price ?? 0m),
                Cost = ord.Sum(Cost),
                Tahsilat = pays.Where(p => p.Date.Month == m).Sum(LedgerService.PayCash),
                GiderUsd = exps.Where(e => e.Date.Month == m).Sum(Gider),
                GoldOut = recs.Where(x => x.R.Date.Month == m).Sum(x => LedgerService.RecGoldOut(x.R)),
                GoldIn = pays.Where(p => p.Date.Month == m).Sum(LedgerService.GoldPaid),
                GoldProfit = ord.Sum(GoldProfit)
            };
        }).ToList();
        var vm = Base(new MonthlyCardVm { Months = months }, d, y);
        vm.MissingRate = exps.Count(e => !(e.Rate > 0));
        return vm;
    }

    // ---------------- Kâr raporu ----------------

    public async Task<ProfitCardVm> ProfitAsync(int? year, string? kind)
    {
        var d = await DataAsync();
        var y = YearOr(year, d);
        var k = kind is "Altın" or "Kalıp" ? kind : "";
        var ord = d.Orders.Where(x => x.R.Date.Year == y && (k == "" || Fmt.KindText(x.R.Kind) == k)).Select(x => x.R).ToList();
        var months = Enumerable.Range(1, 12).Select(m =>
        {
            var o = ord.Where(r => r.Date.Month == m).ToList();
            return new MonthRow { Month = m, Jobs = o.Count, Ciro = o.Sum(r => r.Price ?? 0m), Cost = o.Sum(Cost), GoldProfit = o.Sum(GoldProfit) };
        }).ToList();
        var split = k != "" ? new List<NameValue>() : ord.GroupBy(r => r.Kind)
            .Select(g => new NameValue { Name = Fmt.KindText(g.Key) is { Length: > 0 } t ? t : "Diğer", Value = g.Sum(r => r.Price ?? 0m), Extra = g.Sum(Profit), GoldProfit = g.Sum(GoldProfit), Count = g.Count() })
            .OrderByDescending(x => x.Value).ToList();
        return Base(new ProfitCardVm { Kind = k, Months = months, KindSplit = split }, d, y);
    }

    // ---------------- Gider türleri ----------------

    public async Task<ExpenseTypesCardVm> ExpenseTypesAsync(int? year, string? unit)
    {
        var d = await DataAsync();
        var y = YearOr(year, d);
        var u = unit == "tl" ? "tl" : "usd";
        var exps = d.Expenses.Where(e => e.Date.Year == y).ToList();
        decimal V(Expense e) => u == "tl" ? e.Amount : Gider(e);
        var tags = exps.GroupBy(LedgerService.ExpenseLabel)
            .Select(g => new NameValue { Name = g.Key, Value = g.Sum(Gider), Extra = g.Sum(e => e.Amount), Count = g.Count() })
            .OrderByDescending(x => u == "tl" ? x.Extra : x.Value).ToList();
        // Grafik: 7'den fazla tür varsa en büyük 6 tür + Diğer
        var names = tags.Select(t => t.Name).ToList();
        var shown = names.Count > 7 ? names.Take(6).ToList() : names;
        var series = shown.Select((n, i) => new RepSeries
        {
            Name = n,
            Color = "cat-" + (i % 7 + 1),
            Data = Enumerable.Range(1, 12).Select(m => exps.Where(e => e.Date.Month == m && LedgerService.ExpenseLabel(e) == n).Sum(V)).ToList()
        }).ToList();
        if (names.Count > 7)
        {
            var rest = names.Skip(6).ToHashSet();
            series.Add(new RepSeries
            {
                Name = "Diğer",
                Color = "cat-other",
                Data = Enumerable.Range(1, 12).Select(m => exps.Where(e => e.Date.Month == m && rest.Contains(LedgerService.ExpenseLabel(e))).Sum(V)).ToList()
            });
        }
        var vm = Base(new ExpenseTypesCardVm { Unit = u, Tags = tags, Series = series }, d, y);
        vm.MissingRate = exps.Count(e => !(e.Rate > 0));
        return vm;
    }

    // ---------------- En çok iş yapılan müşteriler ----------------

    public async Task<TopCustomersCardVm> TopAsync(int? year)
    {
        var d = await DataAsync();
        var y = YearOr(year, d);
        var items = d.Orders.Where(x => x.R.Date.Year == y).GroupBy(x => x.C.Id)
            .Select(g => new NameValue
            {
                Id = g.Key,
                Name = g.First().C.Name,
                Value = g.Sum(x => x.R.Price ?? 0m),
                Extra = g.Sum(x => Profit(x.R)),
                GoldProfit = g.Sum(x => GoldProfit(x.R)),
                Count = g.Count()
            })
            .OrderByDescending(x => x.Value).Take(10).ToList();
        return Base(new TopCustomersCardVm { Items = items }, d, y);
    }

    // ---------------- Müşteri bazlı kârlılık ----------------

    public async Task<CustProfitCardVm> CustProfitAsync(int? year)
    {
        var d = await DataAsync();
        var y = YearOr(year, d);
        var rows = d.Orders.Where(x => x.R.Date.Year == y).GroupBy(x => x.C.Id)
            .Select(g => new CustProfitRow
            {
                Id = g.Key,
                Name = g.First().C.Name,
                Orders = g.Count(),
                Ciro = g.Sum(x => x.R.Price ?? 0m),
                Cost = g.Sum(x => Cost(x.R)),
                GoldProfit = g.Sum(x => GoldProfit(x.R))
            })
            .OrderByDescending(r => r.Profit).ThenBy(r => r.Name, StringComparer.Create(Fmt.Tr, false)).ToList();
        return Base(new CustProfitCardVm { Rows = rows }, d, y);
    }

    // ---------------- Dağılım ----------------

    public async Task<DistributionCardVm> DistributionAsync(int? year)
    {
        var d = await DataAsync();
        var y = YearOr(year, d);
        var cust = d.Orders.Where(x => x.R.Date.Year == y).GroupBy(x => x.C.Id)
            .Select(g => new RepSlice { Name = g.First().C.Name, Value = g.Sum(x => x.R.Price ?? 0m), Count = g.Count(), CustomerId = g.Key }).ToList();
        var exps = d.Expenses.Where(e => e.Date.Year == y).ToList();
        var ex = exps.GroupBy(LedgerService.ExpenseLabel)
            .Select(g => new RepSlice { Name = g.Key, Value = g.Sum(Gider), Count = g.Count(), ExpYear = y }).ToList();
        var vm = Base(new DistributionCardVm
        {
            Customers = TopN(cust, 5),
            CustomersTotal = cust.Where(x => x.Value > 0).Sum(x => x.Value),
            Expenses = TopN(ex, 5),
            ExpensesTotal = ex.Where(x => x.Value > 0).Sum(x => x.Value)
        }, d, y);
        vm.MissingRate = exps.Count(e => !(e.Rate > 0));
        return vm;
    }

    // ---------------- Yıllara göre ciro ve kâr ----------------

    public async Task<YearsCardVm> YearsAsync()
    {
        var d = await DataAsync();
        var rows = d.Years.OrderBy(y => y).Select(y =>
        {
            var o = d.Orders.Where(x => x.R.Date.Year == y).Select(x => x.R).ToList();
            return new YearRow { Year = y, Orders = o.Count, Ciro = o.Sum(r => r.Price ?? 0m), Cost = o.Sum(Cost), GoldProfit = o.Sum(GoldProfit) };
        }).ToList();
        return Base(new YearsCardVm { Rows = rows }, d, Dates.Today.Year);
    }

    // ---------------- Açık bakiyeler ----------------

    public async Task<OpenBalancesCardVm> OpenBalancesAsync()
    {
        var d = await DataAsync();
        var rows = new List<OpenBalanceRow>();
        foreach (var c in d.Customers)
        {
            var t = LedgerService.CustomerTotals(c);
            var rest = Math.Round(t.Rest, 2);
            var gold = Math.Round(t.GoldRest, 3);
            if (rest <= 0.005m && gold <= 0.0005m) continue;
            DateOnly? lastPay = c.Payments.Count > 0 ? c.Payments.Max(p => p.Date) : null;
            var since = lastPay ?? (c.Records.Count > 0 ? c.Records.Min(r => r.Date) : Dates.Today);
            rows.Add(new OpenBalanceRow { Id = c.Id, Name = c.Name, Rest = rest, GoldRest = gold, LastPay = lastPay, Days = Days(since) });
        }
        rows = rows.OrderByDescending(r => r.Rest).ThenByDescending(r => r.GoldRest).ToList();
        return Base(new OpenBalancesCardVm { Rows = rows }, d, Dates.Today.Year);
    }

    // ---------------- Uzun süredir sipariş vermeyenler ----------------

    public async Task<InactiveCardVm> InactiveAsync(int? days)
    {
        var d = await DataAsync();
        var lim = days is 30 or 90 ? days.Value : 60;
        var rows = d.Orders.GroupBy(x => x.C.Id)
            .Select(g =>
            {
                var c = g.First().C;
                var last = g.Max(x => x.R.Date);
                return new InactiveRow { Id = c.Id, Name = c.Name, LastOrder = last, Days = Days(last), Orders = g.Count(), Rest = LedgerService.CustomerTotals(c).Rest };
            })
            .Where(r => r.Days > lim)
            .OrderByDescending(r => r.Days).ThenBy(r => r.Name, StringComparer.Create(Fmt.Tr, false)).ToList();
        return Base(new InactiveCardVm { Days = lim, Rows = rows }, d, Dates.Today.Year);
    }

    // ---------------- Dönem karşılaştırması ----------------

    public async Task<PeriodCardVm> PeriodAsync(string? month)
    {
        var d = await DataAsync();
        var vm = Base(new PeriodCardVm { Keys = d.MonthKeys }, d, Dates.Today.Year);
        if (d.MonthKeys.Count == 0) return vm;
        var cur = month != null && d.MonthKeys.Contains(month) ? month : d.MonthKeys[0];
        var prev = PrevKey(cur);
        vm.Cur = cur; vm.Prev = prev; vm.CurLabel = KeyLabel(cur); vm.PrevLabel = KeyLabel(prev);

        (decimal ciro, decimal tah, decimal gider, Dictionary<int, (string n, decimal v)> cust) Agg(string k)
        {
            var o = d.Orders.Where(x => Key(x.R.Date) == k).ToList();
            var cust = o.GroupBy(x => x.C.Id).ToDictionary(g => g.Key, g => (g.First().C.Name, g.Sum(x => x.R.Price ?? 0m)));
            return (o.Sum(x => x.R.Price ?? 0m),
                d.Pays.Where(x => Key(x.P.Date) == k).Sum(x => LedgerService.PayCash(x.P)),
                d.Expenses.Where(e => Key(e.Date) == k).Sum(Gider),
                cust);
        }
        var C = Agg(cur); var P = Agg(prev);
        vm.MissingRate = d.Expenses.Count(e => (Key(e.Date) == cur || Key(e.Date) == prev) && !(e.Rate > 0));
        vm.Rows = new()
        {
            new PeriodRow { Label = "Ciro", Prev = P.ciro, Cur = C.ciro },
            new PeriodRow { Label = "Tahsilat", Prev = P.tah, Cur = C.tah },
            new PeriodRow { Label = "Gider", Prev = P.gider, Cur = C.gider, Dir = -1 },
            new PeriodRow { Label = "Net (Tahsilat − Gider)", Prev = P.tah - P.gider, Cur = C.tah - C.gider }
        };
        foreach (var r in vm.Rows.Where(r => r.Big))
            vm.Notes.Add($"{r.Label} {vm.PrevLabel} dönemine göre {Fmt.Usd(Math.Abs(r.Diff))} {(r.Diff > 0 ? "arttı" : "azaldı")} ({(r.Pct != null ? Pct(r.Pct) : "önceki ay 0")}) — {(r.Good == true ? "olumlu" : "dikkat gerektiriyor")}.");

        // Köprü: önceki ay cirosu → farka en çok etki eden 5 müşteri → Diğer müşteriler → seçilen ay cirosu
        var deltas = C.cust.Keys.Union(P.cust.Keys)
            .Select(id => (id, n: C.cust.TryGetValue(id, out var a) ? a.n : P.cust[id].n, dv: (C.cust.TryGetValue(id, out var c1) ? c1.v : 0m) - (P.cust.TryGetValue(id, out var p1) ? p1.v : 0m)))
            .Where(x => Math.Abs(x.dv) > 0.004m)
            .OrderByDescending(x => Math.Abs(x.dv)).ToList();
        if (deltas.Count > 0)
        {
            var run = P.ciro;
            vm.Bridge.Add(new BridgeStep { Name = vm.PrevLabel + " cirosu", From = 0, To = P.ciro, Value = P.ciro });
            void Step(string n, decimal dv, int? id)
            {
                var a = run; run += dv;
                vm.Bridge.Add(new BridgeStep { Name = n, From = Math.Min(a, run), To = Math.Max(a, run), Value = dv, Kind = dv >= 0 ? "up" : "down", CustomerId = id });
            }
            foreach (var x in deltas.Take(5)) Step(x.n, x.dv, x.id);
            if (deltas.Count > 5) Step("Diğer müşteriler", deltas.Skip(5).Sum(x => x.dv), null);
            vm.Bridge.Add(new BridgeStep { Name = vm.CurLabel + " cirosu", From = 0, To = C.ciro, Value = C.ciro });
            vm.BridgeMismatch = Math.Abs(run - C.ciro) > 0.01m;
            var ix = 0;
            foreach (var x in deltas.Take(3)) vm.Notes.Add($"Ciro farkı — {++ix}. etki: {x.n}, {Signed(x.dv)}.");
        }
        if (vm.Notes.Count == 0) vm.Notes.Add($"{vm.CurLabel} ile {vm.PrevLabel} arasında önemli bir fark yok.");
        return vm;
    }

    // ---------------- Kasa ve bakiye kontrolü ----------------

    public async Task<ReconCardVm> ReconAsync()
    {
        var d = await DataAsync();
        var vm = Base(new ReconCardVm(), d, Dates.Today.Year);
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
        vm.MissingRate = noRate.Count;
        vm.Checks = new()
        {
            new() { Title = "Alacaklı müşteri (fazla ödeme)", Items = credits, Hint = "Ödemesi borcundan fazla; iade ya da yeni siparişe mahsup edilebilir." },
            new() { Title = "45 günden uzun süredir hareketi olmayan borçlu", Items = stale, Hint = "Hatırlatma mesajı göndermeyi düşünün." },
            new() { Title = "Olası mükerrer ödeme (aynı gün, aynı tutar)", Items = dups, Hint = "İki kez girilmiş olabilir; kontrol edin." },
            new() { Title = "Tutarı 0 ya da boş ödeme", Items = zero, Hint = "Eksik girilmiş kayıt olabilir." },
            new() { Title = "Siparişi olmayıp sadece ödemesi olan müşteri", Items = noRec, Hint = "Önceki dönemden devir ya da hatalı müşteri seçimi olabilir." },
            new() { Title = "Dolar karşılığı eksik gider", Items = noRate, Hint = "Raporlarda bu giderler 0 $ sayılıyor; Giderler sayfasından kuru girin." }
        };
        return vm;
    }

    // ---------------- Aylık / yıllık rapor ----------------

    public async Task<BreakdownCardVm> BreakdownAsync(string name, int? year, string? month, string? value)
    {
        var d = await DataAsync();
        var vm = new BreakdownCardVm(name == "monthrep" ? "monthrep" : "yearrep");
        vm.Value = BreakdownCardVm.Values.Any(v => v.Key == value) ? value! : "ciro";
        Func<DateOnly, bool> inPer;
        int expYear;
        if (vm.IsMonth)
        {
            vm.MonthKeys = d.MonthKeys;
            var today = Key(Dates.Today);
            vm.Month = month != null && ParseKey(month) != null ? month : (d.MonthKeys.Contains(today) || d.MonthKeys.Count == 0 ? today : d.MonthKeys[0]);
            if (!vm.MonthKeys.Contains(vm.Month)) vm.MonthKeys = vm.MonthKeys.Append(vm.Month).OrderByDescending(k => k, StringComparer.Ordinal).ToList();
            var m = vm.Month;
            inPer = dt => Key(dt) == m;
            vm.PeriodLabel = KeyLabel(m);
            expYear = ParseKey(m)!.Value.y;
            Base(vm, d, expYear);
        }
        else
        {
            var y = YearOr(year, d);
            inPer = dt => dt.Year == y;
            vm.PeriodLabel = y.ToString();
            expYear = y;
            Base(vm, d, y);
        }

        List<RepSlice> items;
        switch (vm.Value)
        {
            case "odeme":
                items = d.Pays.Where(x => inPer(x.P.Date)).GroupBy(x => x.C.Id)
                    .Select(g => new RepSlice { Name = g.First().C.Name, CustomerId = g.Key, Value = g.Sum(x => LedgerService.PayCash(x.P)), Extra = g.Sum(x => LedgerService.GoldPaid(x.P)), Count = g.Count() })
                    .Where(x => x.Value != 0 || x.Extra != 0).ToList();
                break;
            case "kar":
                items = d.Orders.Where(x => inPer(x.R.Date)).GroupBy(x => x.C.Id)
                    .Select(g => new RepSlice { Name = g.First().C.Name, CustomerId = g.Key, Value = g.Sum(x => Profit(x.R)), Extra = g.Sum(x => GoldProfit(x.R)), Count = g.Count() }).ToList();
                break;
            case "gider":
                var exps = d.Expenses.Where(e => inPer(e.Date)).ToList();
                vm.MissingRate = exps.Count(e => !(e.Rate > 0));
                items = exps.GroupBy(LedgerService.ExpenseLabel)
                    .Select(g => new RepSlice { Name = g.Key, ExpYear = expYear, Value = g.Sum(Gider), Extra = g.Sum(e => e.Amount), Count = g.Count() }).ToList();
                break;
            default:
                items = d.Orders.Where(x => inPer(x.R.Date)).GroupBy(x => x.C.Id)
                    .Select(g => new RepSlice { Name = g.First().C.Name, CustomerId = g.Key, Value = g.Sum(x => x.R.Price ?? 0m), Count = g.Count() }).ToList();
                break;
        }
        items = items.OrderByDescending(x => x.Value).ThenBy(x => x.Name, StringComparer.Create(Fmt.Tr, false)).ToList();
        vm.Total = items.Sum(x => x.Value);
        var posTotal = items.Where(x => x.Value > 0).Sum(x => x.Value);
        foreach (var x in items) x.Pct = posTotal > 0 && x.Value > 0 ? x.Value / posTotal * 100m : 0m;
        vm.Donut = TopN(items.Select(x => new RepSlice { Name = x.Name, Value = x.Value, Count = x.Count, CustomerId = x.CustomerId, ExpYear = x.ExpYear }), 5);
        // Listedeki renkler halkadakiyle aynı olsun
        foreach (var x in items)
            x.Color = vm.Donut.FirstOrDefault(s => s.Name == x.Name && s.Color != "cat-other")?.Color ?? "cat-other";
        vm.Items = items;
        return vm;
    }

    // ---------------- Tüm sayfa ----------------

    public async Task<ReportsPageVm> PageAsync(int? year)
    {
        await DataAsync();
        return new ReportsPageVm
        {
            Period = await PeriodAsync(null),
            Recon = await ReconAsync(),
            Open = await OpenBalancesAsync(),
            Inactive = await InactiveAsync(60),
            Top = await TopAsync(year),
            CustProfit = await CustProfitAsync(year),
            Profit = await ProfitAsync(year, null),
            ExpTypes = await ExpenseTypesAsync(year, null),
            Dist = await DistributionAsync(year),
            Monthly = await MonthlyAsync(year),
            YearsCard = await YearsAsync(),
            MonthRep = await BreakdownAsync("monthrep", null, null, null),
            YearRep = await BreakdownAsync("yearrep", year, null, null)
        };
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

    /// <summary>Kartın tablosunu Excel dosyası olarak verir (custprofit, open, monthly, exptypes). Bilinmeyen adda null.</summary>
    public async Task<(byte[] bytes, string file)?> ExcelAsync(string name, int? year)
    {
        using var wb = new XLWorkbook();
        string file;
        switch (name)
        {
            case "custprofit":
            {
                var vm = await CustProfitAsync(year);
                var ws = wb.AddWorksheet("Müşteri kârlılığı");
                Head(ws, "Müşteri", "Sipariş", "Ciro ($)", "Maliyet ($)", "Kâr ($)", "Kâr oranı (%)", "Altın kârı (gr)");
                var i = 2;
                foreach (var r in vm.Rows.Append(vm.Total))
                {
                    ws.Cell(i, 1).Value = r.Name; ws.Cell(i, 2).Value = r.Orders;
                    Usd(ws.Cell(i, 3), r.Ciro); Usd(ws.Cell(i, 4), r.Cost); Usd(ws.Cell(i, 5), r.Profit);
                    if (r.Ratio is { } q) { ws.Cell(i, 6).Value = Math.Round(q, 1); ws.Cell(i, 6).Style.NumberFormat.Format = "0.0"; }
                    Gr(ws.Cell(i, 7), r.GoldProfit);
                    i++;
                }
                Foot(ws, i - 1, 7);
                file = $"Musteri-Karliligi-{vm.Year}.xlsx";
                break;
            }
            case "open":
            {
                var vm = await OpenBalancesAsync();
                var ws = wb.AddWorksheet("Açık bakiyeler");
                Head(ws, "Müşteri", "Kalan ($)", "Kalan altın (gr)", "Son ödeme", "Gecikme grubu");
                var i = 2;
                foreach (var r in vm.Rows)
                {
                    ws.Cell(i, 1).Value = r.Name; Usd(ws.Cell(i, 2), r.Rest);
                    ws.Cell(i, 3).Value = r.GoldRest; ws.Cell(i, 3).Style.NumberFormat.Format = "#,##0.000";
                    if (r.LastPay is { } lp) { ws.Cell(i, 4).Value = lp.ToDateTime(TimeOnly.MinValue); ws.Cell(i, 4).Style.DateFormat.Format = "dd.MM.yyyy"; }
                    else ws.Cell(i, 4).Value = "Ödeme yok";
                    ws.Cell(i, 5).Value = r.Group;
                    i++;
                }
                ws.Cell(i, 1).Value = "Toplam"; Usd(ws.Cell(i, 2), vm.TotalRest);
                ws.Cell(i, 3).Value = vm.TotalGold; ws.Cell(i, 3).Style.NumberFormat.Format = "#,##0.000";
                Foot(ws, i, 5);
                file = $"Acik-Bakiyeler-{Dates.Today:yyyy-MM-dd}.xlsx";
                break;
            }
            case "monthly":
            {
                var vm = await MonthlyAsync(year);
                var ws = wb.AddWorksheet($"{vm.Year} aylık özet");
                Head(ws, "Ay", "Sipariş", "Ciro ($)", "Maliyet ($)", "Kâr ($)", "Tahsilat ($)", "Gider ($)", "Tahsilat − Gider ($)", "Altın çıkış (gr)", "Altın ödeme (gr)", "Altın kârı (gr)");
                var i = 2;
                foreach (var m in vm.Months)
                {
                    ws.Cell(i, 1).Value = Fmt.Month(vm.Year, m.Month); ws.Cell(i, 2).Value = m.Jobs;
                    Usd(ws.Cell(i, 3), m.Ciro); Usd(ws.Cell(i, 4), m.Cost); Usd(ws.Cell(i, 5), m.Profit);
                    Usd(ws.Cell(i, 6), m.Tahsilat); Usd(ws.Cell(i, 7), m.GiderUsd); Usd(ws.Cell(i, 8), m.Net);
                    Gr(ws.Cell(i, 9), m.GoldOut); Gr(ws.Cell(i, 10), m.GoldIn); Gr(ws.Cell(i, 11), m.GoldProfit);
                    i++;
                }
                ws.Cell(i, 1).Value = "Toplam";
                for (var col = 2; col <= 11; col++)
                {
                    ws.Cell(i, col).FormulaA1 = $"SUM({ws.Cell(2, col).Address}:{ws.Cell(i - 1, col).Address})";
                    ws.Cell(i, col).Style.NumberFormat.Format = col == 2 ? "0" : col >= 9 ? "#,##0.000" : "#,##0.00";
                }
                Foot(ws, i, 11);
                file = $"Aylik-Ozet-{vm.Year}.xlsx";
                break;
            }
            case "exptypes":
            {
                var vm = await ExpenseTypesAsync(year, null);
                var ws = wb.AddWorksheet($"{vm.Year} gider türleri");
                Head(ws, "Gider türü", "Adet", "Dolar karşılığı ($)", "Tutar (₺)");
                var i = 2;
                foreach (var t in vm.Tags)
                {
                    ws.Cell(i, 1).Value = t.Name; ws.Cell(i, 2).Value = t.Count; Usd(ws.Cell(i, 3), t.Value); Usd(ws.Cell(i, 4), t.Extra);
                    i++;
                }
                ws.Cell(i, 1).Value = "Toplam"; ws.Cell(i, 2).Value = vm.Tags.Sum(t => t.Count);
                Usd(ws.Cell(i, 3), vm.Tags.Sum(t => t.Value)); Usd(ws.Cell(i, 4), vm.Tags.Sum(t => t.Extra));
                Foot(ws, i, 4);
                if (vm.MissingRate > 0) ws.Cell(i + 2, 1).Value = $"Uyarı: {vm.MissingRate} giderde kur girilmemiş; dolar karşılığı 0 sayıldı.";
                file = $"Gider-Turleri-{vm.Year}.xlsx";
                break;
            }
            default:
                return null;
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return (ms.ToArray(), file);

        static void Head(IXLWorksheet ws, params string[] h)
        {
            for (var c = 0; c < h.Length; c++) ws.Cell(1, c + 1).Value = h[c];
            var r = ws.Range(1, 1, 1, h.Length);
            r.Style.Font.Bold = true;
            r.Style.Fill.BackgroundColor = XLColor.FromHtml("#E9EFF7");
            ws.SheetView.FreezeRows(1);
        }
        static void Usd(IXLCell c, decimal v) { c.Value = Math.Round(v, 2); c.Style.NumberFormat.Format = "#,##0.00"; }
        static void Gr(IXLCell c, decimal v) { c.Value = Math.Round(v, 3); c.Style.NumberFormat.Format = "#,##0.000"; }
        static void Foot(IXLWorksheet ws, int row, int cols)
        {
            var r = ws.Range(row, 1, row, cols);
            r.Style.Font.Bold = true;
            r.Style.Border.TopBorder = XLBorderStyleValues.Thin;
            ws.Columns(1, cols).AdjustToContents();
        }
    }
}
