using System.Text.RegularExpressions;

namespace MusteriTakip.Services;

/// <summary>
/// Tarayıcıda sıkıştırılıp (gerekirse filigranlanıp) data URL olarak gelen resimleri
/// wwwroot/uploads altına dosya olarak kaydeder; veritabanında yalnızca yol tutulur.
/// </summary>
public class ImageService
{
    private readonly IWebHostEnvironment _env;
    static readonly Regex DataUrlRe = new(@"^data:image/(png|jpe?g|webp|gif|bmp);base64,(.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    public ImageService(IWebHostEnvironment env) { _env = env; }

    public async Task<string?> SaveDataUrlAsync(string? dataUrl, string folder)
    {
        if (Decode(dataUrl) is not { } d) return null;
        var (bytes, ext) = d;
        var dir = Path.Combine(_env.WebRootPath, "uploads", folder);
        Directory.CreateDirectory(dir);
        var name = $"{DateTime.UtcNow:yyyyMMddHHmmssfff}_{Guid.NewGuid():N}"[..30] + "." + ext;
        await File.WriteAllBytesAsync(Path.Combine(dir, name), bytes);
        return $"/uploads/{folder}/{name}";
    }

    /// <summary>Data URL'deki resmi çözer; desteklenmeyen biçimde ya da bozuksa null.</summary>
    public static (byte[] bytes, string ext)? Decode(string? dataUrl)
    {
        if (string.IsNullOrWhiteSpace(dataUrl)) return null;
        var m = DataUrlRe.Match(dataUrl.Trim());
        if (!m.Success) return null;
        try { return (Convert.FromBase64String(m.Groups[2].Value), m.Groups[1].Value.ToLowerInvariant() is "jpeg" or "jpg" ? "jpg" : m.Groups[1].Value.ToLowerInvariant()); }
        catch (FormatException) { return null; }
    }

    /// <summary>/uploads/ adresinin diskteki yeri; başka bir adresse null.</summary>
    public string? FullPath(string? path) =>
        string.IsNullOrWhiteSpace(path) || !path.StartsWith("/uploads/") ? null
            : Path.Combine(_env.WebRootPath, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));

    public void Delete(string? path)
    {
        if (FullPath(path) is not { } full) return;
        try { if (File.Exists(full)) File.Delete(full); } catch { /* yoksay */ }
    }

    /// <summary>Kayıtlı resmi data URL olarak okur (yedek dosyası için).</summary>
    public async Task<string?> ReadAsDataUrlAsync(string? path)
    {
        return FullPath(path) is { } full && File.Exists(full) ? await ToDataUrlAsync(full) : null;
    }

    public static async Task<string> ToDataUrlAsync(string full)
    {
        var ext = Path.GetExtension(full).TrimStart('.').ToLowerInvariant();
        var mime = ext == "jpg" ? "jpeg" : ext;
        return $"data:image/{mime};base64,{Convert.ToBase64String(await File.ReadAllBytesAsync(full))}";
    }
}
