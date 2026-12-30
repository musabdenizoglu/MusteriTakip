using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Models;

namespace MusteriTakip.Services;

/// <summary>Harici linkteki dosyanın tarayıcıya verilen adresi (viewer3d.js okur).</summary>
/// <param name="Kind">"drive" ya da "dropbox"</param>
/// <param name="Name">Dosya adı; Drive linkinde ad yoktur, tarayıcı Drive'dan öğrenir.</param>
/// <param name="ResourceKey">Eski Drive linklerindeki ek anahtar (resourcekey).</param>
public record LinkPreview(string Kind, string Url, string? Name, string? ResourceKey);

/// <summary>
/// Harici linkin 3B önizlemesi: Google Drive ve Dropbox paylaşım linkini doğrudan dosya adresine çevirir.
/// Dosya bu sunucudan geçmez; önizleyen kişinin tarayıcısı onu Drive / Dropbox'tan geçici belleğe alır.
/// Drive için GoogleDrive:ApiKey ayarı gerekir; appsettings.json GitHub'a gittiği için oraya YAZILMAZ: bilgisayarda User Secrets,
/// sunucuda GoogleDrive__ApiKey ortam değişkeni (Google Drive API açık, site adresiyle sınırlanmış anahtar);
/// anahtar yoksa Drive linkleri önizlenmez. Anahtar tarayıcıya gider, gizli değildir.
/// </summary>
public class LinkPreviewService
{
    static readonly Regex DrivePath = new(@"^/file/(?:u/\d+/)?d/([A-Za-z0-9_-]{10,})(?:/|$)");
    static readonly Regex DriveId = new(@"^[A-Za-z0-9_-]{10,}$");
    static readonly Regex DropPath = new(@"^/(?:scl/fi|s)/[^/]+/([^/]+)$");

    private readonly IConfiguration _cfg;
    public LinkPreviewService(IConfiguration cfg) => _cfg = cfg;

    string? ApiKey => _cfg["GoogleDrive:ApiKey"]?.Trim() is { Length: > 0 } k ? k : null;

    /// <summary>Harici link önizlenebiliyorsa dosyanın adresi, değilse null.</summary>
    public LinkPreview? Get(OrderLink? l) => Get(l?.Url, l?.Name);

    /// <param name="name">Biliniyorsa Drive dosyasının adı: STL / OBJ değilse önizleme verilmez.</param>
    public LinkPreview? Get(string? link, string? name = null)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return null;
        if (DriveFile(u) is { } d)
            return (name == null || OrderFileService.CanPreview(name)) && ApiKey is { } key
                ? new("drive", $"https://www.googleapis.com/drive/v3/files/{d.id}?supportsAllDrives=true&key={Uri.EscapeDataString(key)}", name, d.resourceKey)
                : null;
        return Dropbox(u);
    }

    /// <summary>Drive dosya linki ama API anahtarı girilmemiş (yöneticiye not gösterilir).</summary>
    public bool NeedsKey(string? link) =>
        ApiKey == null && Uri.TryCreate(link, UriKind.Absolute, out var u) && DriveFile(u) != null;

    /// <summary>Drive / Dropbox dosya linkinin, sitenin sayfasını açmadan doğrudan indiren adresi (her dosya türü; anahtar gerekmez).
    /// Klasör linki ya da başka bir siteyse null: link olduğu gibi açılır. Kayıtlı link değişmez, önizleme etkilenmez.</summary>
    public static string? DirectUrl(string? link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return null;
        if (DriveFile(u) is { } d)   // confirm=t: büyük dosyalardaki "virüs taraması yapılamadı" sayfası atlanır
            return $"https://drive.usercontent.google.com/download?id={d.id}&export=download&confirm=t" + (d.resourceKey == null ? "" : "&resourcekey=" + d.resourceKey);
        if (!IsDropbox(u) || !DropPath.IsMatch(u.AbsolutePath)) return null;
        return QueryHelpers.AddQueryString("https://www.dropbox.com" + u.AbsolutePath, DropQuery(u).Append(new("dl", "1")));
    }

    /// <summary>Düğmenin adresi: doğrudan indirme adresi, yoksa linkin kendisi (http / https değilse "#").</summary>
    public static string Href(OrderLink l) => DirectUrl(l.Url)
        ?? (Uri.TryCreate(l.Url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) ? u.ToString() : "#");

    /// <summary>Harici linkin ekranda görünen adı: dosyanın adı; ad bilinmiyorsa linkin ne olduğu ("Google Drive klasörü", "WeTransfer linki", site adı).</summary>
    public static string Label(OrderLink l)
    {
        if (!string.IsNullOrWhiteSpace(l.Name)) return l.Name;
        if (!Uri.TryCreate(l.Url, UriKind.Absolute, out var u)) return "Harici link";
        var last = Uri.UnescapeDataString(u.AbsolutePath.TrimEnd('/').Split('/').Last());
        if (FileLike.IsMatch(last) && !PageLike.IsMatch(last)) return last;
        var host = u.Host.StartsWith("www.") ? u.Host[4..] : u.Host;
        if (host == "drive.google.com") return u.AbsolutePath.Contains("/folders/") ? "Google Drive klasörü" : "Google Drive dosyası";
        if (IsDropbox(u)) return u.AbsolutePath.StartsWith("/scl/fo/") || u.AbsolutePath.StartsWith("/sh/") ? "Dropbox klasörü" : "Dropbox dosyası";
        if (host is "we.tl" or "wetransfer.com" || host.EndsWith(".wetransfer.com")) return "WeTransfer linki";
        return host;
    }

    static readonly Regex FileLike = new(@"^.+\.[A-Za-z0-9]{2,5}$");
    static readonly Regex PageLike = new(@"\.(html?|php|aspx?|jsp)$", RegexOptions.IgnoreCase);

    static readonly HttpClient Http = new(new SocketsHttpHandler { ResponseHeaderEncodingSelector = (_, _) => System.Text.Encoding.UTF8 }) { Timeout = TimeSpan.FromSeconds(6) };

    /// <summary>Adı linkte yazmayan Drive dosyası mı?</summary>
    public static bool HasRemoteName(string? link) => Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && DriveFile(u) != null;

    /// <summary>Drive dosyasının adını Google'dan öğrenir (dosya indirilmez, yalnız yanıt başlığı okunur). Paylaşılmamışsa / ulaşılamazsa null.</summary>
    public static async Task<string?> FetchNameAsync(string? link)
    {
        if (!HasRemoteName(link)) return null;
        try
        {
            using var res = await Http.GetAsync(DirectUrl(link), HttpCompletionOption.ResponseHeadersRead);
            var cd = res.IsSuccessStatusCode ? res.Content.Headers.ContentDisposition : null;
            var name = (cd?.FileNameStar ?? cd?.FileName)?.Trim().Trim('"').Trim();
            return string.IsNullOrEmpty(name) ? null : name.Length > 260 ? name[..260] : name;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return null; }
    }

    static bool IsDropbox(Uri u) => u.Host is "dropbox.com" or "www.dropbox.com" or "dl.dropboxusercontent.com";
    static IEnumerable<KeyValuePair<string, string?>> DropQuery(Uri u) =>
        QueryHelpers.ParseQuery(u.Query).Where(x => x.Key is not ("dl" or "raw")).Select(x => new KeyValuePair<string, string?>(x.Key, x.Value.ToString()));

    static (string id, string? resourceKey)? DriveFile(Uri u)
    {
        if (u.Host is not ("drive.google.com" or "drive.usercontent.google.com")) return null;
        var q = QueryHelpers.ParseQuery(u.Query);
        var m = DrivePath.Match(u.AbsolutePath);
        var id = m.Success ? m.Groups[1].Value
            : u.AbsolutePath is "/open" or "/uc" or "/download" ? q.GetValueOrDefault("id").ToString() : "";
        if (!DriveId.IsMatch(id)) return null;
        var rk = q.GetValueOrDefault("resourcekey").ToString();
        return (id, DriveId.IsMatch(rk) ? rk : null);
    }

    static LinkPreview? Dropbox(Uri u)
    {
        if (!IsDropbox(u)) return null;
        var m = DropPath.Match(u.AbsolutePath);
        if (!m.Success) return null;
        var name = Uri.UnescapeDataString(m.Groups[1].Value);
        if (!OrderFileService.CanPreview(name)) return null;
        return new("dropbox", QueryHelpers.AddQueryString("https://dl.dropboxusercontent.com" + u.AbsolutePath, DropQuery(u)), name, null);
    }
}

/// <summary>Program açılınca bir kez: adı henüz öğrenilmemiş Drive linklerinin dosya adlarını tamamlar (eski siparişler, eski yedekler).</summary>
public class LinkNameWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<LinkNameWorker> _log;
    public LinkNameWorker(IServiceScopeFactory scopes, ILogger<LinkNameWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), stop);
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await db.OrderLinks.Where(r => r.Name == null && r.Url.Contains("google.com"))
                .Select(r => new { r.Id, r.Url }).ToListAsync(stop);
            foreach (var r in rows.Where(r => LinkPreviewService.HasRemoteName(r.Url)))
            {
                if (await LinkPreviewService.FetchNameAsync(r.Url) is { } name)
                    await db.OrderLinks.Where(x => x.Id == r.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Name, name), stop);
                await Task.Delay(300, stop);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _log.LogWarning(ex, "Harici linklerin dosya adları tamamlanamadı"); }
    }
}
