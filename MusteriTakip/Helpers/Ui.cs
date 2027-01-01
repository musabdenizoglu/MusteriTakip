using MusteriTakip.Models;
using MusteriTakip.Services;

namespace MusteriTakip.Helpers;

/// <summary>
/// Referans HTML (musteritakip.html) ile birebir aynı görünüm için küçük yardımcılar:
/// müşteri kodu, ödeme kodu/rozeti, avatar rengi vb. HTML'deki JS fonksiyonlarının C# karşılıkları.
/// </summary>
public static class Ui
{
    // HTML: AV_COLORS + avColor() — beyaz harfler okunacak koyulukta; aynı liste site.js genel aramasında da var (AV)
    static readonly string[] AvColors = { "#2E6F5E", "#96661A", "#3A6EA5", "#9B4F96", "#B54E34", "#437833", "#6250D6", "#B23B6B", "#237582", "#7F6334" };

    public static string AvColor(string? name)
    {
        uint h = 0;
        foreach (var ch in name ?? "") h = unchecked(h * 31 + ch);
        return AvColors[h % (uint)AvColors.Length];
    }

    /// <summary>Listelerde gösterilecek küçük resmin adresi (PhotoController). Eski düzendeki fotoğraflarda küçük resim yoktur, adres aynı kalır.
    /// Büyütülebilen resimlerde asıl adres data-full'a yazılır.</summary>
    public static string? Thumb(string? imagePath) =>
        imagePath != null && imagePath.StartsWith(Services.OrderPhotoService.UrlPrefix) ? imagePath + "?k=1" : imagePath;

    /// <summary>HTML: initialsOf() — ilk kelimenin ve son kelimenin baş harfi.</summary>
    public static string Initials(string? name)
    {
        var p = (name ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var s = (p.Length > 0 ? p[0][..1] : "?") + (p.Length > 1 ? p[^1][..1] : "");
        return s.ToUpper(Fmt.Tr);
    }

    /// <summary>HTML: custCodeOf() — kayıtlı kodun harfleri (2-3), yoksa addan türetilen harfler.</summary>
    public static string CustCode(Customer c)
    {
        var l = CodeService.LettersOnly((c.Code ?? "").Split('-')[0]);
        if (l.Length >= 2) return l[..Math.Min(3, l.Length)];
        return CodeLetters(c.Name);
    }

    /// <summary>HTML: codeLetters() — addan 3 harf.</summary>
    public static string CodeLetters(string? name)
    {
        var w = Fmt.Upper(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(CodeService.LettersOnly).Where(x => x.Length > 0).ToList();
        if (w.Count == 0) return "MKT";
        var o = w.Count >= 3 ? string.Concat(w.Take(3).Select(x => x[0])) : string.Concat(w.Select(x => x[0]));
        if (o.Length < 3) o += w[0][1..] + (w.Count > 1 ? w[1][1..] : "");
        return (o + "XXX")[..3];
    }

    public static bool IsHurda(Payment p) => p.PayType == OdemeTuru.Gram && p.Method == "Hurda altın";

    /// <summary>HTML: payCodeOf() — MÜŞTERİKODU-Hurda / -Has / -₺ / -$</summary>
    public static string PayCode(Payment p, Customer c)
    {
        var cc = CustCode(c);
        if (cc == "") return "";
        var t = IsHurda(p) ? "Hurda" : p.PayType switch { OdemeTuru.Gram => "Has", OdemeTuru.Tl => "₺", OdemeTuru.Eur => "€", _ => "$" };
        return cc + "-" + t;
    }

    /// <summary>HTML: rzCode() — ödeme rozetindeki kısa yazı.</summary>
    public static string PayBadge(Payment p) => p.PayType switch
    {
        OdemeTuru.Tl => "₺",
        OdemeTuru.Eur => "€",
        OdemeTuru.Gram => "Au",
        _ => "$"
    };

    /// <summary>HTML: rzCls() — ödeme kodunun renk sınıfı.</summary>
    public static string PayCls(Payment p) => p.PayType switch
    {
        OdemeTuru.Tl => "k-purple",
        OdemeTuru.Eur => "k-eur",
        OdemeTuru.Gram => "k-orange",
        _ => "k-green"
    };

    /// <summary>HTML: payDescParts().main — ödemenin ana açıklaması.</summary>
    public static string PayMain(Payment p)
    {
        var note = (p.Note ?? "").Trim();
        if (p.Kind == IslemTuru.Kalip || p.PayType == OdemeTuru.Yok) return note != "" ? note : "ÖDEME";
        if (IsHurda(p)) return note != "" ? note : "HURDA ÖDEME";
        if (p.PayType == OdemeTuru.Gram) return note != "" ? note : "HAS ÖDEME";
        var cur = p.PayType == OdemeTuru.Tl && (p.Tl ?? 0) > 0 ? "TL" : (p.PayType == OdemeTuru.Eur && (p.Eur ?? 0) > 0 ? "€" : "$");
        if ((p.GoldEq ?? 0) > 0 && (p.GoldEqPrice ?? 0) > 0) return note != "" ? note : "ALTIN BORCU NAKİT ÖDEME " + cur;
        return note != "" ? note : "NAKİT ÖDEME " + cur;
    }

    /// <summary>HTML: payDescParts().sub — ödemenin ikinci satırı (hurda hesabı, altın borcu nakit ödeme).</summary>
    public static string? PaySub(Payment p)
    {
        if (p.Kind == IslemTuru.Kalip) return null;
        if (IsHurda(p))
            return (p.HurdaGr ?? 0) > 0 ? $"Hurda {(p.HurdaGr ?? 0).ToString("0.##", Fmt.Tr)} gr × {(p.HurdaMil ?? 0).ToString("0", Fmt.Tr)} → {(p.Gram ?? 0).ToString("0.###", Fmt.Tr)} gr has" : null;
        if (p.PayType is OdemeTuru.Usd or OdemeTuru.Tl or OdemeTuru.Eur && (p.GoldEq ?? 0) > 0 && (p.GoldEqPrice ?? 0) > 0)
        {
            var isTl = p.PayType == OdemeTuru.Tl && (p.Tl ?? 0) > 0;
            var rate = p.Rate ?? 0;
            var isEur = p.PayType == OdemeTuru.Eur && (p.Eur ?? 0) > 0;
            var er = p.EurRate ?? 0;
            var paid = isTl ? Fmt.Tl(p.Tl) : (isEur ? Fmt.Eur(p.Eur) : Fmt.Usd(p.Amount));
            var price = isTl && rate > 0 ? Fmt.Tl(p.GoldEqPrice * rate) : (isEur && er > 0 ? Fmt.Eur(p.GoldEqPrice / er) : Fmt.Usd(p.GoldEqPrice));
            var u = LedgerService.PayUsd(p);
            return $"{paid} / {price} → {Fmt.Gr(p.GoldEq)}" + (u > 0.005m ? " · artan " + (isTl && rate > 0 ? Fmt.Tl(u * rate) : (isEur && er > 0 ? Fmt.Eur(u / er) : Fmt.Usd(u))) + " nakit borcuna" : "");
        }
        return null;
    }

    /// <summary>Kalıp (ya da türsüz) ödemenin açıklaması: not, yoksa ödeme şekli.</summary>
    public static string PayPlainDesc(Payment p)
    {
        var note = (p.Note ?? "").Trim();
        if (note != "") return note;
        if (p.Method == "Hurda altın" && (p.HurdaGr ?? 0) > 0) return $"Hurda altın {(p.HurdaGr ?? 0).ToString("0.##", Fmt.Tr)} gr" + ((p.HurdaMil ?? 0) > 0 ? " · " + (p.HurdaMil ?? 0).ToString("0", Fmt.Tr) : "");
        return string.IsNullOrEmpty(p.Method) ? "Ödeme" : p.Method;
    }

    /// <summary>HTML: payAcctLine() — "altın hesabına" satırı.</summary>
    public static string? PayAcct(Payment p)
    {
        if (p.PayType == OdemeTuru.Gram) return "altın hesabına";
        if ((p.GoldEq ?? 0) > 0)
        {
            var u = LedgerService.PayUsd(p);
            return Fmt.Gr(p.GoldEq) + " altın hesabına" + (u > 0.005m ? " · " + Fmt.Usd(u) + " işçiliğe" : "");
        }
        return null;
    }

    /// <summary>HTML: goldCalcLine() — "4,20 gr × 750 = 3,150 gr". Satış milyemiyle (müşteri girişinde de görünür; gerçek milyem gösterilmez).</summary>
    public static string? GoldCalc(OrderRecord r)
    {
        var g = r.AltinGram ?? 0; var m = LedgerService.SaleMilyem(r) ?? 0;
        if (!(g > 0) || !(m > 0)) return null;
        return $"{g.ToString("N2", Fmt.Tr)} gr × {m.ToString("0", Fmt.Tr)} = {Fmt.Gr(LedgerService.RecGoldOut(r))}";
    }

    /// <summary>HTML: fmtRate() — kur, 2-4 ondalık.</summary>
    public static string Rate(decimal v) => v.ToString("#,##0.00##", Fmt.Tr);

    /// <summary>Ödeme satırındaki "kur 42,45" notu (has/hurda ödemede yok).</summary>
    public static decimal? PayRate(Payment p) => p.PayType == OdemeTuru.Eur ? ((p.EurRate ?? 0) > 0 ? p.EurRate : null) : (p.PayType != OdemeTuru.Gram && (p.Rate ?? 0) > 0 ? p.Rate : null);

    /// <summary>Sipariş/borç satırındaki tür etiketi (Altın, Kalıp, Eski borç).</summary>
    public static string RecKind(OrderRecord r) => r.IsDebt ? "Eski borç" : Fmt.KindText(r.Kind);

    public static string RecKindCls(OrderRecord r) => r.IsDebt ? " k-debt" : (r.Kind == IslemTuru.Kalip ? " k-kalip" : (r.Kind == IslemTuru.Altin ? " k-altin" : ""));

    public static string Time(DateTime utcOrLocal) =>
        (utcOrLocal.Kind == DateTimeKind.Utc ? utcOrLocal.ToLocalTime() : utcOrLocal).ToString("HH:mm", Fmt.Tr);

    /// <summary>Saate göre selam (HTML: helloTitle).</summary>
    public static string Greeting()
    {
        var h = DateTime.Now.Hour;
        return h < 5 ? "İyi geceler" : h < 12 ? "Günaydın" : h < 18 ? "İyi günler" : h < 23 ? "İyi akşamlar" : "İyi geceler";
    }

    /// <summary>"musab" → "Musab" (HTML: userName()).</summary>
    public static string Cap(string? s) => string.IsNullOrEmpty(s) ? "" : s[..1].ToUpper(Fmt.Tr) + s[1..];

    /// <summary>Çizgi ikonlar (24×24, yazı renginde ve yazı boyunda; site.css ".ico").</summary>
    static readonly Dictionary<string, string> Icons = new()
    {
        ["lock"] = "<rect x=\"5\" y=\"11\" width=\"14\" height=\"9\" rx=\"2\"/><path d=\"M8 11V8a4 4 0 0 1 8 0v3\"/>",
        ["key"] = "<path d=\"M2.6 17.4A2 2 0 0 0 2 18.8V21a1 1 0 0 0 1 1h3a1 1 0 0 0 1-1v-1a1 1 0 0 1 1-1h1a1 1 0 0 0 1-1v-1a1 1 0 0 1 1-1h.2a2 2 0 0 0 1.4-.6l.8-.8a6.5 6.5 0 1 0-4-4z\"/><circle cx=\"16.5\" cy=\"7.5\" r=\"1.1\" fill=\"currentColor\" stroke=\"none\"/>",
        ["phone"] = "<path d=\"M5 4h4l2 5-2.5 1.5a11 11 0 0 0 5 5L15 13l5 2v4a1 1 0 0 1-1 1A15 15 0 0 1 4 5a1 1 0 0 1 1-1z\"/>",
        ["mail"] = "<rect x=\"3\" y=\"5\" width=\"18\" height=\"14\" rx=\"2\"/><path d=\"M3.5 7l8.5 6 8.5-6\"/>",
        ["monitor"] = "<rect x=\"3\" y=\"4\" width=\"18\" height=\"12\" rx=\"2\"/><path d=\"M8 20h8M12 16v4\"/>",
        ["mobile"] = "<rect x=\"7\" y=\"3\" width=\"10\" height=\"18\" rx=\"2\"/><path d=\"M11 18h2\"/>",
        ["box"] = "<rect x=\"3\" y=\"4\" width=\"18\" height=\"4\" rx=\"1\"/><path d=\"M5 8v11a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V8M10 12h4\"/>",
        ["link"] = "<path d=\"M10 14a4 4 0 0 0 6 .4l3-3a4 4 0 0 0-5.7-5.7l-1.2 1.2\"/><path d=\"M14 10a4 4 0 0 0-6-.4l-3 3a4 4 0 0 0 5.7 5.7l1.2-1.2\"/>",
        ["exchange"] = "<path d=\"M4 8h15M15 4l4 4-4 4M20 16H5M9 12l-4 4 4 4\"/>",
        ["camera"] = "<path d=\"M4 8h3l2-3h6l2 3h3a1 1 0 0 1 1 1v9a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V9a1 1 0 0 1 1-1z\"/><circle cx=\"12\" cy=\"13\" r=\"3.5\"/>",
        ["shrink"] = "<path d=\"M10 4v6H4M14 20v-6h6M10 10L4 4M14 14l6 6\"/>",
        ["calendar"] = "<rect x=\"4\" y=\"5\" width=\"16\" height=\"15\" rx=\"2\"/><path d=\"M4 10h16M8 3v4M16 3v4\"/>",
        ["folder"] = "<path d=\"M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z\"/>",
        ["eye"] = "<path d=\"M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12z\"/><circle cx=\"12\" cy=\"12\" r=\"3\"/>",
        ["search"] = "<circle cx=\"11\" cy=\"11\" r=\"7\"/><path d=\"M20 20l-4-4\"/>",
        ["trash"] = "<path d=\"M4 7h16M10 11v6M14 11v6M6 7l1 12a2 2 0 0 0 2 2h6a2 2 0 0 0 2-2l1-12M9 7V4h6v3\"/>",
        ["download"] = "<path d=\"M12 4v11M7 11l5 5 5-5M5 20h14\"/>",
        ["upload"] = "<path d=\"M12 16V5M7 9l5-5 5 5M5 20h14\"/>",
        ["undo"] = "<path d=\"M9 14l-5-5 5-5\"/><path d=\"M4 9h10a6 6 0 0 1 0 12h-3\"/>",
        ["refresh"] = "<path d=\"M20 11a8 8 0 1 0-1.5 6\"/><path d=\"M20 4v7h-7\"/>",
        ["print"] = "<path d=\"M7 8V3h10v5M7 17H5a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-2\"/><rect x=\"7\" y=\"14\" width=\"10\" height=\"7\"/>",
        ["warn"] = "<path d=\"M12 3.5L2.5 20h19z\"/><path d=\"M12 10v4M12 17v.1\"/>",
        ["moon"] = "<path d=\"M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5z\"/>"
    };

    public static Microsoft.AspNetCore.Html.HtmlString Ico(string name) => new(
        "<svg class=\"ico\" viewBox=\"0 0 24 24\" width=\"16\" height=\"16\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\" aria-hidden=\"true\">" + Icons[name] + "</svg>");

    /// <summary>Halka (yüzük) yer tutucu ikon — HTML: phRing().</summary>
    public const string PhRing = "<span class=\"ph-ring\" aria-hidden=\"true\"><svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\"><path d=\"M9 2.5h6l2 3-5 4-5-4z\"/><circle cx=\"12\" cy=\"15.5\" r=\"6\"/><circle cx=\"12\" cy=\"15.5\" r=\"3.8\"/></svg></span>";
}
