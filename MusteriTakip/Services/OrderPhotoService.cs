using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Models;

namespace MusteriTakip.Services;

/// <summary>Bir siparişin diskteki fotoğrafları: programda görünen (filigranlı) ve orijinal.</summary>
public record PhotoRef(string? ImagePath, string? Shown, string? Original)
{
    public static PhotoRef Of(OrderRecord r) => new(r.ImagePath, r.PhotoFile, r.PhotoOriginal);
}

/// <summary>
/// Sipariş fotoğrafları: App_Data/SiparisFotograflari/{müşteri kodu}-{müşteri adı}/ altında iki dosya:
/// "KOD-27013.jpg" yüklenen orijinal (hiç değiştirilmez), "KOD-27013_F.jpg" programda görünen filigranlı kopya.
/// Klasör wwwroot dışındadır: dosya adları tahmin edilebildiği için adresle doğrudan açılamaz. Filigranlı kopya
/// /foto/{rastgele anahtar} adresinden (PhotoController), orijinal yalnız yönetici girişiyle verilir.
/// Listelerde gösterilen küçük resimler App_Data/SiparisKucukResimler/{aynı anahtar}.jpg olarak durur (/foto/{anahtar}?k=1).
/// Bu düzenden önceki fotoğraflar wwwroot/uploads/orders altında kalır (PhotoFile boştur).
/// </summary>
public class OrderPhotoService
{
    public const string UrlPrefix = "/foto/";
    /// <summary>Filigranlı fotoğraf formda metin olarak gelir; hazır sınır olan 4 MB 5 megapiksellik fotoğrafa yetmeyebilir.</summary>
    public const int MaxFormValue = 20 * 1024 * 1024;
    /// <summary>Filigranlı kopyanın adına eklenen son ek.</summary>
    const string Mark = "_F";

    static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".heic", ".heif", ".tif", ".tiff", ".avif" };

    // Boş ad seçip dosyayı yazma / taşıma tek sıradan yürür: iki kayıt aynı adı almasın
    static readonly SemaphoreSlim Gate = new(1, 1);

    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _env;
    private readonly ImageService _img;
    private readonly ILogger<OrderPhotoService> _log;

    public OrderPhotoService(AppDbContext db, IWebHostEnvironment env, ImageService img, ILogger<OrderPhotoService> log)
    {
        _db = db; _env = env; _img = img; _log = log;
    }

    public string RootDir => Path.Combine(_env.ContentRootPath, "App_Data", "SiparisFotograflari");

    public string ThumbDir => Path.Combine(_env.ContentRootPath, "App_Data", "SiparisKucukResimler");

    // ---------------- küçük resim ----------------

    /// <summary>Küçük resmin diskteki yeri. Adı fotoğrafın adresindeki anahtardır: müşteri / kod değişince taşınması gerekmez,
    /// fotoğraf yenilenince anahtarla birlikte değişir. Eski düzendeki fotoğraflarda null.</summary>
    string? ThumbPath(string? imagePath) =>
        Regex.Match(imagePath ?? "", @"^/foto/([0-9a-f]{32})\.[a-z]+$") is { Success: true } m ? Path.Combine(ThumbDir, m.Groups[1].Value + ".jpg") : null;

    public bool HasThumb(string? imagePath) => ThumbPath(imagePath) is { } p && File.Exists(p);

    /// <summary>Küçük resmi yazar. Yazılamazsa kayıt durmaz: listede fotoğrafın büyüğü gösterilir.</summary>
    public async Task<bool> SaveThumbAsync(string? imagePath, string? dataUrl)
    {
        if (ThumbPath(imagePath) is not { } p || ImageService.Decode(dataUrl) is not { ext: "jpg" } d) return false;
        try
        {
            Directory.CreateDirectory(ThumbDir);
            await File.WriteAllBytesAsync(p, d.bytes);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Küçük resim yazılamadı: {File}", p);
            return false;
        }
    }

    void DeleteThumb(string? imagePath)
    {
        if (ThumbPath(imagePath) is not { } p) return;
        try { File.Delete(p); }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) { _log.LogWarning(ex, "Küçük resim silinemedi: {File}", p); }
    }

    public FileStream? OpenThumb(OrderRecord r) =>
        HasThumb(r.ImagePath) ? new FileStream(ThumbPath(r.ImagePath)!, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, useAsync: true) : null;

    /// <summary>Küçük resmi yedek dosyası için data URL olarak okur.</summary>
    public async Task<string?> ReadThumbAsDataUrlAsync(OrderRecord r) =>
        HasThumb(r.ImagePath) ? await ImageService.ToDataUrlAsync(ThumbPath(r.ImagePath)!) : null;

    // ---------------- adlar ----------------

    public static bool IsAllowed(string? fileName) => Allowed.Contains(Path.GetExtension(fileName ?? ""));

    static string NormExt(string? fileName)
    {
        var e = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        return e == ".jpeg" ? ".jpg" : e;
    }

    /// <summary>Windows'ta dosya / klasör adı olamayacak karakterler "_" olur (sunucu Linux olsa da aynı kural).</summary>
    internal static string Clean(string s, int max)
    {
        s = Regex.Replace(s, @"[<>:""/\\|?*\x00-\x1f]", "_").Trim();
        if (s.Length > max) s = s[..max];
        return s.TrimEnd('.', ' ');
    }

    internal static string DirName(Customer c)
    {
        var n = Clean(string.IsNullOrEmpty(c.Code) ? c.Name : c.Code + "-" + c.Name, 130);
        return n == "" ? "Müşteri" : n;
    }

    /// <summary>Model kodu; kodu olmayan siparişte model adı.</summary>
    internal static string BaseName(OrderRecord r)
    {
        var n = Clean(string.IsNullOrWhiteSpace(r.Code) ? r.Model : r.Code, 80);
        return n == "" ? "Sipariş" : n;
    }

    /// <summary>Veritabanındaki göreli yolun diskteki yeri; fotoğraf klasörünün dışını gösteriyorsa null.</summary>
    string? Full(string? rel)
    {
        if (string.IsNullOrWhiteSpace(rel)) return null;
        var root = Path.GetFullPath(RootDir) + Path.DirectorySeparatorChar;
        var p = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
        return p.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? p : null;
    }

    /// <summary>Klasörde bu adla (orijinal ya da _F) başka bir dosya yok mu? "own": siparişin kendi dosyaları, engel sayılmaz.</summary>
    bool IsFree(string dir, string name, params string?[] own)
    {
        var d = Path.Combine(RootDir, dir);
        if (!Directory.Exists(d)) return true;
        var mine = own.Select(Full).Where(x => x != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return !Directory.EnumerateFiles(d).Any(f =>
        {
            var n = Path.GetFileNameWithoutExtension(f);
            return (n.Equals(name, StringComparison.OrdinalIgnoreCase) || n.Equals(name + Mark, StringComparison.OrdinalIgnoreCase))
                && !mine.Contains(Path.GetFullPath(f));
        });
    }

    string FreeName(string dir, string name, params string?[] own)
    {
        if (IsFree(dir, name, own)) return name;
        for (var i = 2; ; i++)
            if (IsFree(dir, $"{name} ({i})", own)) return $"{name} ({i})";
    }

    // ---------------- kaydetme ----------------

    /// <summary>Filigranlı kopyayı ve (varsa) orijinali yazar, siparişin yollarını doldurur; veritabanına kaydetmek çağıranın işidir.
    /// Eski fotoğrafı silmez: kayıt tamamlanınca <see cref="Delete"/>, ardından <see cref="SyncCustomerAsync"/> çağrılır.</summary>
    /// <param name="linkOriginal">Orijinal zaten klasördeyse (yedekten dönüş) göreli yolu; kopyalanmadan siparişe bağlanır.</param>
    public async Task<bool> SaveAsync(OrderRecord r, Customer c, string? shownDataUrl, Stream? original = null, string? originalName = null, string? linkOriginal = null, string? thumbDataUrl = null)
    {
        if (ImageService.Decode(shownDataUrl) is not { } shown) return false;
        await Gate.WaitAsync();
        try
        {
            var dir = DirName(c);
            var name = FreeName(dir, BaseName(r), linkOriginal);
            Directory.CreateDirectory(Path.Combine(RootDir, dir));
            string? orig = linkOriginal;
            if (original != null)
            {
                orig = $"{dir}/{name}{NormExt(originalName)}";
                try
                {
                    await using var fs = new FileStream(Full(orig)!, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                    await original.CopyToAsync(fs);
                }
                catch { TryDelete(orig); throw; }
            }
            var file = $"{dir}/{name}{Mark}.{shown.ext}";
            await File.WriteAllBytesAsync(Full(file)!, shown.bytes);
            r.PhotoFile = file;
            r.PhotoOriginal = orig;
            r.ImagePath = NewUrl(shown.ext);
            await SaveThumbAsync(r.ImagePath, thumbDataUrl);
            return true;
        }
        finally { Gate.Release(); }
    }

    static string NewUrl(string ext) => UrlPrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + "." + ext;

    /// <summary>Yalnız filigranlı kopyanın içeriğini değiştirir (Ayarlar → Fotoğrafları küçült). Orijinale dokunulmaz.</summary>
    public async Task<bool> ReplaceShownAsync(OrderRecord r, string? dataUrl, string? thumbDataUrl)
    {
        if (ImageService.Decode(dataUrl) is not { } d || Full(r.PhotoFile) is not { } old) return false;
        await Gate.WaitAsync();
        try
        {
            var rel = Path.ChangeExtension(r.PhotoFile!, d.ext);
            await File.WriteAllBytesAsync(Full(rel)!, d.bytes);
            if (rel != r.PhotoFile) File.Delete(old);
            r.PhotoFile = rel;
            DeleteThumb(r.ImagePath);
            r.ImagePath = NewUrl(d.ext);   // adres değişir: tarayıcı eski kopyayı göstermesin
            await SaveThumbAsync(r.ImagePath, thumbDataUrl);
            return true;
        }
        finally { Gate.Release(); }
    }

    // ---------------- silme ----------------

    /// <summary>Siparişin fotoğraf dosyalarını (eski düzendekiler dahil) siler; boşalan müşteri klasörünü de kaldırır.</summary>
    public void Delete(PhotoRef p, bool keepOriginal = false)
    {
        _img.Delete(p.ImagePath);   // eski düzen: /uploads/orders/...
        DeleteThumb(p.ImagePath);
        TryDelete(p.Shown);
        if (!keepOriginal) TryDelete(p.Original);
    }

    void TryDelete(string? rel)
    {
        if (Full(rel) is not { } p) return;
        try { if (File.Exists(p)) File.Delete(p); } catch (Exception ex) { _log.LogWarning(ex, "Fotoğraf silinemedi: {File}", rel); }
        RemoveIfEmpty(Path.GetDirectoryName(p)!);
    }

    static void RemoveIfEmpty(string dir)
    {
        try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { /* klasör açık olabilir */ }
    }

    // ---------------- klasör / dosya adlarını güncel tutma ----------------

    /// <summary>Müşterinin fotoğraflarını olması gereken klasöre ve ada taşır: müşteri adı / kodu ya da siparişin kodu değişince,
    /// müşteri birleştirilince ve fotoğraf yenilenince çağrılır. Taşınamayan (kullanımda olan) dosya yerinde kalır ve
    /// çalışmaya devam eder; sonraki çağrıda yeniden denenir.</summary>
    public async Task SyncCustomerAsync(int customerId)
    {
        var c = await _db.Customers.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId);
        if (c == null) return;
        var recs = await _db.OrderRecords.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.CustomerId == customerId && x.PhotoFile != null).OrderBy(x => x.Id).ToListAsync();
        if (recs.Count == 0) return;
        var dir = DirName(c);
        await Gate.WaitAsync();
        try
        {
            foreach (var r in recs)
            {
                var want = BaseName(r);
                string? shown = r.PhotoFile, orig = r.PhotoOriginal;
                var cur = Path.GetFileNameWithoutExtension(shown!);
                if (cur.EndsWith(Mark)) cur = cur[..^Mark.Length];
                // Asıl ad başka bir siparişteyse "KOD (2)" adıyla kalır
                var name = IsFree(dir, want, shown, orig) ? want
                    : Regex.IsMatch(cur, "^" + Regex.Escape(want) + @" \(\d+\)$") && IsFree(dir, cur, shown, orig) ? cur
                    : FreeName(dir, want, shown, orig);
                var shown2 = Move(shown, $"{dir}/{name}{Mark}{Path.GetExtension(shown)}");
                var orig2 = Move(orig, $"{dir}/{name}{Path.GetExtension(orig)}");
                if (shown2 == shown && orig2 == orig) continue;
                // Doğrudan güncellenir: hareket kayıtlarına ayrıca "sipariş düzenlendi" yazılmasın
                await _db.OrderRecords.IgnoreQueryFilters().Where(x => x.Id == r.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.PhotoFile, shown2).SetProperty(x => x.PhotoOriginal, orig2));
            }
        }
        finally { Gate.Release(); }
    }

    /// <summary>Dosyayı taşır ve geçerli yolunu döndürür (taşınamazsa eskisini).</summary>
    string? Move(string? from, string to)
    {
        if (from == null || from == to || Full(from) is not { } src || Full(to) is not { } dst || !File.Exists(src)) return from;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Move(src, dst);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Fotoğraf taşınamadı: {From} → {To}", from, to);
            return from;
        }
        RemoveIfEmpty(Path.GetDirectoryName(src)!);
        return to;
    }

    // ---------------- okuma ----------------

    public FileStream? OpenShown(OrderRecord r) => Open(r.PhotoFile);
    public FileStream? OpenOriginal(OrderRecord r) => Open(r.PhotoOriginal);

    FileStream? Open(string? rel)
    {
        if (Full(rel) is not { } p || !File.Exists(p)) return null;
        // Delete paylaşımı: fotoğraf o sırada gösteriliyor olsa da taşınabilsin / silinebilsin
        return new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, useAsync: true);
    }

    public bool OriginalExists(string? rel) => Full(rel) is { } p && File.Exists(p);

    /// <summary>Yedekten dönüşte orijinalin kopyası için (aynı orijinal başka bir siparişte de duruyorsa).</summary>
    public FileStream? OpenOriginal(string? rel) => Open(rel);

    /// <summary>Programda görünen fotoğrafın diskteki yolu (yeni ve eski düzen); yoksa null.</summary>
    public string? ShownPath(PhotoRef p)
    {
        var f = p.Shown != null ? Full(p.Shown) : _img.FullPath(p.ImagePath);
        return f != null && File.Exists(f) ? f : null;
    }

    public long OriginalSize(PhotoRef p) => Full(p.Original) is { } f && File.Exists(f) ? new FileInfo(f).Length : 0;

    /// <summary>Programda görünen fotoğrafı yedek dosyası için data URL olarak okur.</summary>
    public async Task<string?> ReadAsDataUrlAsync(OrderRecord r) =>
        ShownPath(PhotoRef.Of(r)) is { } f ? await ImageService.ToDataUrlAsync(f) : null;
}
