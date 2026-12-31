using System.Text.RegularExpressions;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Models.ViewModels;

namespace MusteriTakip.Services;

/// <summary>Ekstrede neler yazılabilir? Yöneticide hepsi açıktır; müşteri girişinde Müşteri Yönetimi yetkilerinden gelir.
/// Gizleme burada, sunucuda yapılır: kapalı bilgi PDF'e de JPG'ye de hiç yazılmaz.</summary>
public record StatementShow(bool Gold = true, bool Prices = true, bool Balance = true, bool OrderCode = true, bool OrderModel = true)
{
    public static readonly StatementShow All = new();

    public static StatementShow Portal(Customer c) =>
        new(c.PortalGold, c.PortalPrices, c.PortalBalance, OrderCode: c.PortalOrders, OrderModel: c.PortalRecords);
}

/// <summary>
/// Hesap ekstresinin içeriği: dolar ve altın (has gram) hesabı ayrı iki liste. Hesap kuralları LedgerService'tedir
/// (dolar: Price ve PayUsd, altın: RecGoldOut ve GoldPaid); burada yalnız satırlar, açıklamalar ve yürüyen bakiye hazırlanır.
/// Yönetici, Kasa, müşteri girişi ve müşteri önizlemesi aynı sınıfı kullanır.
/// </summary>
public static partial class StatementBuilder
{
    /// <summary>?sel=price:1,payment:2 → seçilen kayıtlar; boşsa null (seçim yok).</summary>
    public static HashSet<string>? ParseSel(string? sel) =>
        string.IsNullOrWhiteSpace(sel) ? null : sel.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();

    /// <summary>Tek müşterinin ekstresi. Tarih seçilmediyse ve yıl sonu devri yapıldıysa açık dönemden başlar
    /// (önceki yıllar "Devreden bakiye" satırında); all: "Tüm zamanlar", ilk hareketten başlar.</summary>
    public static StatementVm ForCustomer(Customer c, string? shopName, int? closedYear, string? from, string? to, string? sel = null, bool all = false, StatementShow? show = null)
    {
        var set = ParseSel(sel);
        var f = set == null && !all ? Dates.TryParse(from) : null;
        var t = set == null && !all ? Dates.TryParse(to) : null;
        if (f != null && t != null && f > t) (f, t) = (t, f);
        if (!all && set == null && f == null && t == null && closedYear is { } cy) f = new DateOnly(cy + 1, 1, 1);
        return Build(new[] { c }, c, shopName, f, t, set, show);
    }

    /// <param name="head">Başlıkta adı yazılan müşteri (Kasa'da birden çok müşteri seçiliyse "Seçili kayıtlar (3 müşteri)").</param>
    /// <param name="sel">Yalnız seçilen hareketler ("price:Id" / "payment:Id"); null ise hepsi.</param>
    public static StatementVm Build(IReadOnlyCollection<Customer> cs, Customer head, string? shopName, DateOnly? from, DateOnly? to, ISet<string>? sel, StatementShow? show = null)
    {
        show ??= StatementShow.All;
        var names = cs.Count > 1;   // birden çok müşteri: açıklamanın başına müşteri adı yazılır
        var usd = new List<Item>();
        var gold = new List<Item>();
        var picked = 0;
        foreach (var c in cs)
        {
            var cn = names ? c.Name + " · " : "";
            foreach (var r in c.Records.Where(r => sel == null || sel.Contains("price:" + r.Id)))
            {
                picked++;
                var g = LedgerService.RecGoldOut(r);
                var desc = cn + OrderDesc(r, show);
                // Fiyatı 0 yazılmış altın siparişi dolar tablosunda boş satır olmasın
                if (r.Price is { } price && (price != 0m || g == 0m)) usd.Add(new(r.Date, r.CreatedAt, desc, null, null, price, 0m, true));
                if (g != 0m) gold.Add(new(r.Date, r.CreatedAt, desc, GoldCalc(r), null, g, 0m, true));
            }
            foreach (var p in c.Payments.Where(p => sel == null || sel.Contains("payment:" + p.Id)))
            {
                picked++;
                var d = Describe(p, show.Gold);
                var u = LedgerService.PayUsd(p);
                var g = LedgerService.GoldPaid(p);
                if (u != 0m) usd.Add(new(p.Date, p.CreatedAt, cn + d.Usd, d.UsdSplit, d.Extra, 0m, u, false));
                if (g != 0m) gold.Add(new(p.Date, p.CreatedAt, cn + d.Gold, d.GoldSplit, d.Extra, 0m, g, false));
            }
        }

        var vm = new StatementVm
        {
            Customer = head,
            ShopName = string.IsNullOrWhiteSpace(shopName) ? "Müşteri Takip" : shopName!,
            From = from, To = to,
            Selected = sel == null ? null : picked,
            Usd = Account(usd, from, to, show.Balance),
            Gold = show.Gold ? Account(gold, from, to, show.Balance) : new StatementAccount { ShowBalance = show.Balance },
            GoldHidden = !show.Gold
        };
        if (!show.Prices) vm.Usd = PaymentsOnly(usd, from, to, show.Balance);
        return vm;
    }

    record Item(DateOnly Date, DateTime At, string Text, string? Split, string? Extra, decimal Debt, decimal Pay, bool IsOrder);

    /// <summary>Devreden bakiye + dönem hareketleri + yürüyen bakiye.</summary>
    static StatementAccount Account(List<Item> items, DateOnly? from, DateOnly? to, bool balance)
    {
        var l = items.OrderBy(x => x.Date).ThenBy(x => x.At).ToList();
        var a = new StatementAccount { ShowBalance = balance, Open = from == null ? 0m : l.Where(x => x.Date < from).Sum(x => x.Debt - x.Pay) };
        var bal = a.Open;
        if (from != null && a.Open != 0m && balance)
            a.Rows.Add(new StatementRow { Date = from.Value, Description = "Devreden bakiye", Balance = bal, IsCarry = true });
        foreach (var x in l.Where(x => InRange(x, from, to)))
        {
            bal += x.Debt - x.Pay;
            a.Debt += x.Debt; a.Pay += x.Pay;
            a.Rows.Add(Row(x, bal));
        }
        return a;
    }

    /// <summary>Müşterinin "sipariş fiyatlarını görsün" yetkisi kapalı: borç satırı, borç toplamı ve yürüyen bakiye yazılmaz
    /// (dönemi daraltınca bunlardan tek siparişin fiyatı bulunabilirdi). Kutuda, müşterinin sayfasında da gördüğü bugünkü bakiye durur.</summary>
    static StatementAccount PaymentsOnly(List<Item> items, DateOnly? from, DateOnly? to, bool balance)
    {
        var a = new StatementAccount { ShowDebt = false, ShowBalance = balance, Today = items.Sum(x => x.Debt - x.Pay) };
        foreach (var x in items.Where(x => !x.IsOrder && InRange(x, from, to)).OrderBy(x => x.Date).ThenBy(x => x.At))
        {
            a.Pay += x.Pay;
            a.Rows.Add(Row(x, 0m));
        }
        return a;
    }

    static bool InRange(Item x, DateOnly? from, DateOnly? to) => (from == null || x.Date >= from) && (to == null || x.Date <= to);

    static StatementRow Row(Item x, decimal bal) => new()
    {
        Date = x.Date, Description = x.Text, Debt = x.Debt, Pay = x.Pay, Balance = bal,
        Subs = new[] { x.Split, x.Extra }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToList()
    };

    // ---------------- açıklamalar ----------------

    static string OrderDesc(OrderRecord r, StatementShow show)
    {
        var code = show.OrderCode && !string.IsNullOrWhiteSpace(r.Code) ? r.Code : null;
        var model = show.OrderModel && !string.IsNullOrWhiteSpace(r.Model) ? r.Model : null;
        var parts = new[] { r.IsDebt ? "Eski borç" : null, code, model }.Where(s => s != null).ToList();
        return parts.Count > 0 ? string.Join(" · ", parts) : "Sipariş";
    }

    /// <summary>"(10,00 gr × 750)" — yalnız satış milyemiyle. Altın çıkış elle girilmiş ve gram × milyem sonucuna uymuyorsa yazılmaz.
    /// Satış milyemi girilmemişse de yazılmaz: LedgerService.SaleMilyem o zaman gerçek milyeme düşer, gerçek milyem ekstrede görünmemeli.</summary>
    static string? GoldCalc(OrderRecord r) =>
        r.AltinGram is > 0 and var g && r.AltinSatisMilyem is > 0 and var m && LedgerService.CalcHas(g, m) == LedgerService.RecGoldOut(r)
            ? $"({Fmt.Gr2(g)} × {Mil(m)})" : null;

    static string Mil(decimal m) => m.ToString("0", Fmt.Tr);

    /// <summary>Ödemenin iki hesaptaki açıklaması. Split: ödeme ikiye bölündüyse diğer hesaba giden kısmı söyleyen satır; Extra: kur ve not.</summary>
    record PayText(string Usd, string? UsdSplit, string Gold, string? GoldSplit, string? Extra);

    static PayText Describe(Payment p, bool goldVisible)
    {
        var note = string.IsNullOrWhiteSpace(p.Note) ? null : p.Note.Trim();
        if (p.PayType == OdemeTuru.Gram)
        {
            var hurda = p.Method == "Hurda altın";
            var text = !hurda ? "Altın ödemesi"
                : "Hurda altın ödemesi" + (p.HurdaGr > 0 && p.HurdaMil > 0 ? $" · {Fmt.Gr2(p.HurdaGr)} × {Mil(p.HurdaMil.Value)}" : "");
            return new("", null, text, null, note);
        }

        // Ödenen para kendi türüyle yazılır; o türde tutar kayıtlı değilse dolar
        var (total, money, rate) = p switch
        {
            { PayType: OdemeTuru.Tl, Tl: > 0 } => (p.Tl.Value, (Func<decimal, string>)(v => Fmt.Tl(v)), p.Rate > 0 ? "Kur: " + Fmt.Rate(p.Rate) : null),
            { PayType: OdemeTuru.Eur, Eur: > 0 } => (p.Eur.Value, v => Fmt.Eur(v), p.EurRate > 0 ? $"Parite: {p.EurRate.Value.ToString("0.####", Fmt.Tr)} $/€" : null),
            _ => (p.Amount, v => Fmt.Usd(v), (string?)null)
        };
        var cash = string.IsNullOrWhiteSpace(p.Method) || p.Method.Trim() == "Nakit";
        var usdHead = cash ? "Nakit ödeme" : p.Method.Trim() + " ile ödeme";
        var goldHead = cash ? "Nakitle altın borcu ödemesi" : p.Method.Trim() + " ile altın borcu ödemesi";
        var toGold = LedgerService.GoldPaid(p) != 0m;
        var toUsd = LedgerService.PayUsd(p);

        // Altın bilgisi kapalı müşteride, altına da sayılan ya da altından söz eden ödemenin notu yazılmaz
        if (!goldVisible) note = NoteWithoutGold(p);
        var extra = string.Join(" · ", new[] { rate, note }.Where(s => s != null));

        if (!toGold || toUsd == 0m) return new($"{usdHead} · {money(total)}", null, $"{goldHead} · {money(total)}", null, extra);
        // Gram var ama altın fiyatı kayıtlı değil: paranın ne kadarının altına gittiği bilinmiyor, tutar uydurulmaz
        if (!(p.GoldEqPrice > 0)) return new($"{usdHead} · {money(total)}", null, goldHead, null, extra);

        // Bölünen ödeme: dolar borcuna giden kısım hesaplanır, altına giden kısım toplamdan çıkarılır (toplam kuruşu kuruşuna tutsun)
        var usdPart = UsdPart(p, total);
        var goldPart = total - usdPart;
        return new(
            $"{usdHead} · {money(usdPart)}", goldVisible ? $"(toplam ödeme {money(total)}, {money(goldPart)} altın borcuna)" : null,
            $"{goldHead} · {money(goldPart)}", $"(toplam ödeme {money(total)}, {money(usdPart)} dolar borcuna)", extra);
    }

    /// <summary>Ödenen paranın (kendi türüyle) dolar borcuna giden kısmı.</summary>
    static decimal UsdPart(Payment p, decimal total) =>
        p.Amount == 0m ? 0m : Math.Round(total * LedgerService.PayUsd(p) / p.Amount, 2, MidpointRounding.AwayFromZero);

    static string? NoteWithoutGold(Payment p) =>
        string.IsNullOrWhiteSpace(p.Note) || LedgerService.GoldPaid(p) != 0m || GoldWords().IsMatch(p.Note.ToLower(Fmt.Tr)) ? null : p.Note.Trim();

    /// <summary>Altın bilgisi kapalı müşteriye gösterilecek ödeme: yalnız dolar borcuna giden kısım, altından söz etmeden.
    /// Yeni nesnedir, veritabanındaki kayıt değişmez.</summary>
    public static Payment WithoutGold(Payment p) => new()
    {
        Id = p.Id, CustomerId = p.CustomerId, Date = p.Date, CreatedAt = p.CreatedAt, PayType = p.PayType, Method = p.Method,
        Kind = p.Kind == IslemTuru.Kalip ? p.Kind : null,
        Amount = LedgerService.PayUsd(p),
        Tl = p.Tl is { } tl ? UsdPart(p, tl) : null, Rate = p.Rate,
        Eur = p.Eur is { } eur ? UsdPart(p, eur) : null, EurRate = p.EurRate,
        Note = NoteWithoutGold(p)
    };

    [GeneratedRegex(@"altın|altin|hurda|milyem|ayar|\bhas\b|gram|\bgr\b")]
    private static partial Regex GoldWords();
}
