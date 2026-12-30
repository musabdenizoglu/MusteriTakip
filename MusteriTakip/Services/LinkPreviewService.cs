using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;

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

    /// <summary>Link önizlenebiliyorsa dosyanın adresi, değilse null.</summary>
    public LinkPreview? Get(string? link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return null;
        if (DriveFile(u) is { } d)
            return ApiKey is { } key
                ? new("drive", $"https://www.googleapis.com/drive/v3/files/{d.id}?supportsAllDrives=true&key={Uri.EscapeDataString(key)}", null, d.resourceKey)
                : null;
        return Dropbox(u);
    }

    /// <summary>Drive dosya linki ama API anahtarı girilmemiş (yöneticiye not gösterilir).</summary>
    public bool NeedsKey(string? link) =>
        ApiKey == null && Uri.TryCreate(link, UriKind.Absolute, out var u) && DriveFile(u) != null;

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
        if (u.Host is not ("dropbox.com" or "www.dropbox.com" or "dl.dropboxusercontent.com")) return null;
        var m = DropPath.Match(u.AbsolutePath);
        if (!m.Success) return null;
        var name = Uri.UnescapeDataString(m.Groups[1].Value);
        if (!OrderFileService.CanPreview(name)) return null;
        var q = QueryHelpers.ParseQuery(u.Query).Where(x => x.Key is not ("dl" or "raw"))
            .Select(x => new KeyValuePair<string, string?>(x.Key, x.Value.ToString()));
        return new("dropbox", QueryHelpers.AddQueryString("https://dl.dropboxusercontent.com" + u.AbsolutePath, q), name, null);
    }
}
