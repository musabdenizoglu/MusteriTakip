using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.ViewEngines;

namespace MusteriTakip.Helpers;

/// <summary>Telefon için ayrı sayfa sürümü (X.Mobile.cshtml).
/// Karar sırası: "mt_view" çerezi (kullanıcının "Mobil sürüme geç / Masaüstü sürümüne geç" tercihi) → tarayıcı kimliği.
/// Kendiliğinden yalnız telefonlar mobil sürümü görür; tabletler masaüstü sürümle açılır, bağlantıyla mobil sürüme geçebilir.</summary>
public static class MobileView
{
    public const string Cookie = "mt_view";
    public const string Mobile = "m";
    public const string Desktop = "d";
    private const string ItemKey = "__mt_mobile";

    // Tabletler önce ayıklanır: iPad'in tarayıcı kimliğinde de "Mobile" geçer
    private static readonly Regex TabletRx = new(@"iPad|Tablet|Kindle|Silk|PlayBook|Nexus (7|9|10)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PhoneRx = new(@"Mobi|iPhone|iPod|Windows Phone|BlackBerry|BB10|Opera Mini|IEMobile", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // Android: "Mobile" yoksa tablettir
    private static readonly Regex AndroidRx = new(@"Android", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string Ua(HttpRequest r) => r.Headers.UserAgent.ToString();

    public static bool IsPhone(HttpRequest r)
    {
        var ua = Ua(r);
        return ua.Length > 0 && !TabletRx.IsMatch(ua) && PhoneRx.IsMatch(ua);
    }

    public static bool IsTablet(HttpRequest r)
    {
        var ua = Ua(r);
        return ua.Length > 0 && (TabletRx.IsMatch(ua) || (AndroidRx.IsMatch(ua) && !PhoneRx.IsMatch(ua)));
    }

    /// <summary>Kullanıcının seçtiği sürüm ("m" / "d"); seçmediyse null.</summary>
    public static string? Pref(HttpRequest r) => r.Cookies[Cookie] is Mobile or Desktop ? r.Cookies[Cookie] : null;

    /// <summary>Bu istekte mobil sürüm mü gösterilecek? (istek boyunca bir kez hesaplanır)</summary>
    public static bool UseMobile(HttpContext ctx)
    {
        if (ctx.Items.TryGetValue(ItemKey, out var v) && v is bool b) return b;
        var pref = Pref(ctx.Request);
        var on = pref == Mobile || (pref == null && IsPhone(ctx.Request));
        ctx.Items[ItemKey] = on;
        return on;
    }

    /// <summary>Masaüstü sürümde "Mobil sürüme geç" bağlantısı kime gösterilir: telefon, tablet ya da sürüm seçmiş olan.
    /// (Masaüstü bilgisayarda hiç görünmez: masaüstü görünüm değişmez.)</summary>
    public static bool OfferSwitch(HttpContext ctx) => Pref(ctx.Request) != null || IsPhone(ctx.Request) || IsTablet(ctx.Request);

    /// <summary>Açık sayfanın (ör. /Views/Home/Index.cshtml) mobil sürümü var mı?</summary>
    public static bool HasMobileVersion(ICompositeViewEngine engine, string? viewPath)
    {
        if (string.IsNullOrEmpty(viewPath) || !viewPath.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase)) return false;
        if (viewPath.EndsWith(".Mobile.cshtml", StringComparison.OrdinalIgnoreCase)) return true;
        var mp = viewPath[..^".cshtml".Length] + ".Mobile.cshtml";
        return engine.GetView(executingFilePath: null, viewPath: mp, isMainPage: true).Success;
    }

    /// <summary>Tam yolla açılan sayfalar (ör. View("~/Views/Portal/Index.cshtml")) görünüm arama kuralından geçmez:
    /// mobil sürüm gösterilecekse ve varsa onun yolunu döndürür.</summary>
    public static string Pick(HttpContext ctx, ICompositeViewEngine engine, string viewPath)
    {
        if (!UseMobile(ctx)) return viewPath;
        var mp = viewPath[..^".cshtml".Length] + ".Mobile.cshtml";
        return engine.GetView(null, mp, true).Success ? mp : viewPath;
    }
}

/// <summary>Mobil sürüm gösterilecekse görünüm önce "Ad.Mobile.cshtml" olarak aranır, yoksa normal sayfa açılır.
/// (Yalnız adla aranan görünümler için geçerlidir; mobil sayfalar kendi iskeletlerini — _MobileLayout — açıkça seçer.)</summary>
public class MobileViewLocationExpander : IViewLocationExpander
{
    private const string Key = "mt_view";

    public void PopulateValues(ViewLocationExpanderContext context)
        => context.Values[Key] = MobileView.UseMobile(context.ActionContext.HttpContext) ? MobileView.Mobile : MobileView.Desktop;

    public IEnumerable<string> ExpandViewLocations(ViewLocationExpanderContext context, IEnumerable<string> viewLocations)
    {
        if (!context.Values.TryGetValue(Key, out var v) || v != MobileView.Mobile) return viewLocations;
        return Expand(viewLocations);
    }

    private static IEnumerable<string> Expand(IEnumerable<string> locations)
    {
        var list = locations.ToList();
        foreach (var l in list) yield return l.Replace("{0}", "{0}.Mobile");
        foreach (var l in list) yield return l;
    }
}
