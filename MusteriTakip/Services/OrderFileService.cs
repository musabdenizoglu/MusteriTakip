using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using MusteriTakip.Models;

namespace MusteriTakip.Services;

/// <summary>
/// Sipariş dosyaları (📎 kartı): diske yazma / silme / okuma, dosya türü kuralları, siparişe özel link anahtarı
/// ve e-postadaki süreli indirme linkleri. Dosyalar wwwroot dışında (App_Data/SiparisDosyalari/{siparişId}/)
/// durur: adresle doğrudan açılamaz, her indirme yetki denetleyen bir uçtan geçer.
/// </summary>
public class OrderFileService
{
    /// <summary>Dosya başına en büyük boyut.</summary>
    public const long MaxSize = 200L * 1024 * 1024;

    /// <summary>E-postadaki indirme linklerinin geçerlilik süresi.</summary>
    public static readonly TimeSpan MailLinkLife = TimeSpan.FromDays(7);

    static readonly Regex Ext3D = new(@"\.(stl|obj|3mf|step|stp|ply|glb|gltf|3dm|fbx|iges|igs|dae|blend|amf|x3d|wrl|skp)$", RegexOptions.IgnoreCase);
    static readonly Regex ExtPreview = new(@"\.(stl|obj)$", RegexOptions.IgnoreCase);
    static readonly HashSet<string> Blocked = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".bat", ".cmd", ".com", ".js", ".msi", ".ps1", ".vbs", ".scr", ".html", ".htm", ".svg", ".hta" };

    private readonly IWebHostEnvironment _env;
    private readonly ITimeLimitedDataProtector _mail;

    public OrderFileService(IWebHostEnvironment env, IDataProtectionProvider dp)
    {
        _env = env;
        _mail = dp.CreateProtector("MusteriTakip.OrderFile.MailLink").ToTimeLimitedDataProtector();
    }

    public string RootDir => Path.Combine(_env.ContentRootPath, "App_Data", "SiparisDosyalari");
    string Dir(int recordId) => Path.Combine(RootDir, recordId.ToString());

    public static bool Is3D(string name) => Ext3D.IsMatch(name ?? "");
    public static bool CanPreview(string name) => ExtPreview.IsMatch(name ?? "");

    /// <summary>3B önizlemede gösterilen başlık: "KOD · Model". Model adını görme izni yoksa (hideModel) yalnız kod;
    /// ikisi de yoksa null (başlıkta dosya adı kalır).</summary>
    public static string? PreviewTitle(OrderRecord r, bool hideModel)
    {
        var t = string.Join(" · ", new[] { r.Code, hideModel ? null : r.Model }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return t == "" ? null : t;
    }

    /// <summary>Yüklenemeyecek dosyada nedenini, uygunsa null döndürür.</summary>
    public static string? RejectReason(string name, long size)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Dosya adı boş.";
        if (size <= 0) return $"{name}: dosya boş.";
        if (size > MaxSize) return $"{name}: dosya çok büyük (en fazla {FmtSize(MaxSize)}).";
        if (Blocked.Contains(Path.GetExtension(name))) return $"{name}: bu dosya türü yüklenemez.";
        return null;
    }

    /// <summary>Yüklenen dosyayı diske yazar ve kaydını döndürür (veritabanına eklemek / kaydetmek çağıranın işi).</summary>
    public async Task<OrderFile> SaveAsync(OrderRecord r, IFormFile f)
    {
        var name = CleanName(f.FileName);
        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (ext.Length > 12 || !Regex.IsMatch(ext, @"^\.[a-z0-9]*$")) ext = "";
        var stored = Guid.NewGuid().ToString("N") + ext;
        var dir = Dir(r.Id);
        Directory.CreateDirectory(dir);
        await using (var fs = new FileStream(Path.Combine(dir, stored), FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            await f.CopyToAsync(fs);
        return new OrderFile
        {
            OrderRecordId = r.Id,
            FileName = name,
            StoredName = stored,
            Size = f.Length,
            Is3D = Is3D(name),
            CreatedAt = DateTime.UtcNow
        };
    }

    /// <summary>Tarayıcının gönderdiği adı yalnız dosya adına indirir, yasak karakterleri atar.</summary>
    static string CleanName(string? raw)
    {
        var n = Path.GetFileName((raw ?? "").Replace('\\', '/').Split('/').Last()).Trim();
        foreach (var ch in Path.GetInvalidFileNameChars()) n = n.Replace(ch, '_');
        if (n == "") n = "dosya";
        if (n.Length > 200) { var e = Path.GetExtension(n); n = n[..(200 - Math.Min(e.Length, 20))] + (e.Length <= 20 ? e : ""); }
        return n;
    }

    public string FullPath(OrderFile f) => Path.Combine(Dir(f.OrderRecordId), Path.GetFileName(f.StoredName));
    public bool Exists(OrderFile f) => File.Exists(FullPath(f));

    public void Delete(OrderFile f)
    {
        try { var p = FullPath(f); if (File.Exists(p)) File.Delete(p); } catch { /* yoksay */ }
    }

    public void DeleteFolder(int recordId)
    {
        try { var d = Dir(recordId); if (Directory.Exists(d)) Directory.Delete(d, true); } catch { /* yoksay */ }
    }

    /// <summary>"Verileri Sıfırla" sipariş dosyalarını da silsin mi? Yalnız sunucuda: F5 ile (Development) ya da localhost
    /// adresiyle açıldıysa program kullanıcının kendi bilgisayarındadır, dosyalara dokunulmaz.</summary>
    public bool ResetDeletesFiles(HttpRequest req)
    {
        if (_env.IsDevelopment()) return false;
        var host = req.Host.Host.Trim('[', ']');
        if (host == "" || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return false;
        return !(System.Net.IPAddress.TryParse(host, out var ip) && System.Net.IPAddress.IsLoopback(ip));
    }

    /// <summary>Tüm sipariş dosyalarını (STL ve diğerleri) klasörleriyle siler; silinemeyen klasör sayısını döndürür.</summary>
    public int DeleteAll()
    {
        if (!Directory.Exists(RootDir)) return 0;
        var failed = 0;
        foreach (var d in Directory.GetDirectories(RootDir))
            try { Directory.Delete(d, true); } catch { failed++; }
        return failed;
    }

    /// <summary>Yedekten geri yüklemede: eski sipariş klasöründeki dosyayı yeni siparişin klasörüne kopyalar.
    /// Kaynak yoksa false (kayıt yine eklenir, listede "dosya bulunamadı" görünür).</summary>
    public bool CopyFrom(int srcRecordId, string storedName, int dstRecordId)
    {
        storedName = Path.GetFileName(storedName);
        var src = Path.Combine(Dir(srcRecordId), storedName);
        var dst = Path.Combine(Dir(dstRecordId), storedName);
        try
        {
            if (!File.Exists(src)) return File.Exists(dst);
            if (string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) return true;
            Directory.CreateDirectory(Dir(dstRecordId));
            if (!File.Exists(dst)) File.Copy(src, dst);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Dosyayı yanıt olarak açar; diskte yoksa null. İndirme her zaman "attachment"; önizleme verisi
    /// (attachment = false) yine octet-stream: tarayıcı içeriği sayfa olarak yorumlamaz.</summary>
    public FileStreamResult? Open(OrderFile f, bool attachment)
    {
        var p = FullPath(f);
        if (!File.Exists(p)) return null;
        var s = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var res = new FileStreamResult(s, "application/octet-stream") { EnableRangeProcessing = true };
        if (attachment) res.FileDownloadName = f.FileName;
        return res;
    }

    /// <summary>Siparişe özel link için seçilebilen süreler (gün); bunların dışında "Süresiz" vardır.</summary>
    public static readonly int[] ShareDayOptions = { 1, 3, 7, 30 };

    /// <summary>Siparişe özel link anahtarı: 16 rastgele bayt, base64url (22 karakter).</summary>
    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>E-postaya konan, <see cref="MailLinkLife"/> süreyle geçerli kişisel indirme linki.</summary>
    public string MailLink(HttpRequest req, OrderFile f) =>
        $"{req.Scheme}://{req.Host}{req.PathBase}/s/m/{_mail.Protect(f.Id.ToString(), MailLinkLife)}";

    /// <summary>E-posta linkindeki anahtarı çözer: geçerliyse dosya kimliği, süresi dolmuş / bozuksa null.</summary>
    public int? VerifyMail(string token)
    {
        try { return int.TryParse(_mail.Unprotect(token), out var id) ? id : null; }
        catch { return null; }
    }

    /// <summary>"22,9 MB" biçimi.</summary>
    public static string FmtSize(long b)
    {
        var tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        if (b < 1024) return b + " B";
        if (b < 1024 * 1024) return (b / 1024d).ToString("0.#", tr) + " KB";
        if (b < 1024L * 1024 * 1024) return (b / 1024d / 1024).ToString("0.#", tr) + " MB";
        return (b / 1024d / 1024 / 1024).ToString("0.##", tr) + " GB";
    }

    /// <summary>Diskteki toplam dosya sayısı ve boyutu (Ayarlar → Yedekleme bilgisi).</summary>
    public (int count, long bytes) Stats()
    {
        if (!Directory.Exists(RootDir)) return (0, 0);
        var files = new DirectoryInfo(RootDir).GetFiles("*", SearchOption.AllDirectories);
        return (files.Length, files.Sum(f => f.Length));
    }
}
