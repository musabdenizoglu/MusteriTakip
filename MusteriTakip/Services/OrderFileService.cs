using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Models;

namespace MusteriTakip.Services;

/// <summary>
/// Sipariş dosyaları (📎 kartı): diske yazma / silme / okuma, dosya türü kuralları, siparişe özel link anahtarı
/// ve e-postadaki süreli indirme linkleri. Dosyalar wwwroot dışında (App_Data/SiparisDosyalari) durur: adresle
/// doğrudan açılamaz, her indirme yetki denetleyen bir uçtan geçer.
/// 3B dosyalar "{müşteri kodu}-{müşteri adı}_3B/{model kodu}_{dosya adı}" yolunda, diğerleri "{siparişId}/{guid}" yolundadır.
/// Harici linkler (OrderLink) başka sunucudadır; bu düzene girmez.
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
    private readonly AppDbContext _db;
    private readonly ILogger<OrderFileService> _log;

    // Boş ad seçip dosyayı taşıma tek sıradan yürür: iki dosya aynı adı almasın
    static readonly SemaphoreSlim Gate = new(1, 1);

    public OrderFileService(IWebHostEnvironment env, IDataProtectionProvider dp, AppDbContext db, ILogger<OrderFileService> log)
    {
        _env = env; _db = db; _log = log;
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
    public async Task<OrderFile> SaveAsync(OrderRecord r, Customer c, IFormFile f)
    {
        var name = CleanName(f.FileName);
        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (ext.Length > 12 || !Regex.IsMatch(ext, @"^\.[a-z0-9]*$")) ext = "";
        var stored = Guid.NewGuid().ToString("N") + ext;
        var dir = Dir(r.Id);
        Directory.CreateDirectory(dir);
        await using (var fs = new FileStream(Path.Combine(dir, stored), FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            await f.CopyToAsync(fs);
        var file = new OrderFile
        {
            OrderRecordId = r.Id,
            FileName = name,
            StoredName = stored,
            Size = f.Length,
            Is3D = Is3D(name),
            CreatedAt = DateTime.UtcNow
        };
        await Gate.WaitAsync();
        try { file.StoredName = await PlaceAsync(file, r, c); }
        finally { Gate.Release(); }
        return file;
    }

    // ---------------- 3B dosyaların müşteri klasörü ----------------

    /// <summary>3B dosyayı müşterinin "_3B" klasöründeki yerine taşır, geçerli StoredName'i döndürür. Aynı ad doluysa sonuna
    /// " (2)" eklenir. Taşınamayan (kullanımda olan) dosya yerinde kalır ve çalışmaya devam eder. Gate içinde çağrılır.</summary>
    async Task<string> PlaceAsync(OrderFile f, OrderRecord r, Customer c)
    {
        if (!f.Is3D || FullPath(f) is not { } src || !File.Exists(src)) return f.StoredName;
        var dir = OrderPhotoService.DirName(c) + "_3B";
        var ext = Path.GetExtension(f.FileName);
        var code = OrderPhotoService.BaseName(r);
        var stem = Path.GetFileNameWithoutExtension(f.FileName);
        // Dosya zaten model koduyla adlandırılmışsa kod ikinci kez yazılmaz
        if (!Regex.IsMatch(stem, "^" + Regex.Escape(code) + "([_ -]|$)", RegexOptions.IgnoreCase)) stem = code + "_" + stem;
        // Yol Windows'un 260 karakter sınırına ve veritabanı alanına sığsın
        stem = OrderPhotoService.Clean(stem, Math.Max(40, 184 - dir.Length - ext.Length));

        string? to = null;
        for (var i = 1; to == null; i++)
        {
            var rel = $"{dir}/{stem}{(i == 1 ? "" : $" ({i})")}{ext}";
            if (rel == f.StoredName) return rel;
            var p = Full(rel)!;
            if (!p.Equals(src, StringComparison.OrdinalIgnoreCase)
                && (File.Exists(p) || await _db.OrderFiles.AnyAsync(x => x.StoredName == rel && x.Id != f.Id))) continue;
            to = rel;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Full(to)!)!);
            File.Move(src, Full(to)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "3B dosya taşınamadı: {From} → {To}", f.StoredName, to);
            return f.StoredName;
        }
        RemoveIfEmpty(Path.GetDirectoryName(src)!);
        return to;
    }

    /// <summary>Müşterinin 3B dosyalarını olması gereken klasöre ve ada taşır: müşteri adı / kodu ya da siparişin kodu değişince,
    /// müşteri birleştirilince ve yedekten dönünce çağrılır.</summary>
    public async Task SyncCustomerAsync(int customerId)
    {
        var c = await _db.Customers.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId);
        if (c == null) return;
        var recs = await _db.OrderRecords.IgnoreQueryFilters().AsNoTracking().Include(x => x.Files)
            .Where(x => x.CustomerId == customerId && x.Files.Any(f => f.Is3D)).OrderBy(x => x.Id).ToListAsync();
        if (recs.Count == 0) return;
        await Gate.WaitAsync();
        try
        {
            foreach (var r in recs)
                foreach (var f in r.Files.Where(f => f.Is3D).OrderBy(f => f.Id))
                {
                    var stored = await PlaceAsync(f, r, c);
                    if (stored != f.StoredName)
                        await _db.OrderFiles.Where(x => x.Id == f.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.StoredName, stored));
                }
        }
        finally { Gate.Release(); }
    }

    /// <summary>Bu düzenden önce yüklenmiş ("{siparişId}/{guid}") 3B dosyaları müşteri klasörlerine taşır (program açılışında).</summary>
    public async Task MoveOldAsync()
    {
        var ids = await _db.OrderFiles.IgnoreQueryFilters().Where(f => f.Is3D && !f.StoredName.Contains("/"))
            .Select(f => f.OrderRecord!.CustomerId).Distinct().ToListAsync();
        foreach (var id in ids) await SyncCustomerAsync(id);
    }

    static void RemoveIfEmpty(string dir)
    {
        try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { /* klasör açık olabilir */ }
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

    /// <summary>Göreli yolun diskteki yeri; dosya klasörünün dışını gösteriyorsa null.</summary>
    string? Full(string rel)
    {
        var root = Path.GetFullPath(RootDir) + Path.DirectorySeparatorChar;
        var p = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
        return p.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? p : null;
    }

    /// <summary>StoredName'de klasör varsa ("MSB-AD_3B/...") müşteri klasöründe, yoksa siparişin kendi klasöründedir.</summary>
    string? FullPath(OrderFile f) => f.StoredName.Contains('/') ? Full(f.StoredName) : Path.Combine(Dir(f.OrderRecordId), Path.GetFileName(f.StoredName));
    public bool Exists(OrderFile f) => File.Exists(FullPath(f));

    public void Delete(OrderFile f)
    {
        if (FullPath(f) is not { } p) return;
        try { if (File.Exists(p)) File.Delete(p); } catch (Exception ex) { _log.LogWarning(ex, "Sipariş dosyası silinemedi: {File}", f.StoredName); }
        RemoveIfEmpty(Path.GetDirectoryName(p)!);
    }

    /// <summary>Kalıcı silinen siparişin bütün dosyalarını siler (müşteri klasöründeki 3B dosyalar dahil).</summary>
    public async Task DeleteForRecordAsync(int recordId)
    {
        foreach (var f in await _db.OrderFiles.AsNoTracking().Where(x => x.OrderRecordId == recordId).ToListAsync()) Delete(f);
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

    /// <summary>Yedekten geri yüklemede dosyayı yeni siparişe bağlar (f.StoredName yedekteki değerdir). Müşteri klasöründeki 3B dosya
    /// başka kayda ait değilse yerinde bağlanır, aitse kopyalanır; yedekten sonra adı değişmişse ad ve boyutla aranır.
    /// Bulunamazsa kayıt yine eklenir, listede "dosya bulunamadı" görünür.</summary>
    /// <param name="linked">Bu geri yüklemede bağlanmış yollar (kayıtları henüz veritabanında değildir).</param>
    public async Task RestoreAsync(OrderFile f, int srcRecordId, int dstRecordId, HashSet<string> linked)
    {
        var stored = f.StoredName;
        f.OrderRecordId = dstRecordId;
        f.StoredName = Path.GetFileName(stored);
        if (!stored.Contains('/') && CopyFrom(srcRecordId, f.StoredName, dstRecordId)) return;
        if (!f.Is3D) return;

        async Task<bool> Taken(string rel) => linked.Contains(rel) || await _db.OrderFiles.AnyAsync(x => x.StoredName == rel);
        string? hit = null;
        if (stored.Contains('/') && Full(stored) is { } p && File.Exists(p) && new FileInfo(p).Length == f.Size) hit = stored;
        else if (Directory.Exists(RootDir))
            foreach (var x in new DirectoryInfo(RootDir).EnumerateDirectories("*_3B").SelectMany(d => d.EnumerateFiles()))
            {
                var stem = Regex.Replace(Path.GetFileNameWithoutExtension(x.Name), @" \(\d+\)$", "") + x.Extension;
                if (x.Length != f.Size || !(stem.Equals(f.FileName, StringComparison.OrdinalIgnoreCase) || stem.EndsWith("_" + f.FileName, StringComparison.OrdinalIgnoreCase))) continue;
                hit = x.Directory!.Name + "/" + x.Name;
                if (!await Taken(hit)) break;   // sahipsiz olan yeğlenir
            }
        if (hit == null) return;
        if (!await Taken(hit)) { linked.Add(hit); f.StoredName = hit; return; }
        // Başka kayıt kullanıyor: paylaşılmaz, kopyalanır (SyncCustomerAsync müşteri klasörüne taşır)
        try
        {
            var name = Guid.NewGuid().ToString("N") + Path.GetExtension(hit).ToLowerInvariant();
            Directory.CreateDirectory(Dir(dstRecordId));
            File.Copy(Full(hit)!, Path.Combine(Dir(dstRecordId), name));
            f.StoredName = name;
        }
        catch (Exception ex) { _log.LogWarning(ex, "3B dosya kopyalanamadı: {File}", hit); }
    }

    /// <summary>Eski sipariş klasöründeki dosyayı yeni siparişin klasörüne kopyalar; kaynak yoksa false.</summary>
    bool CopyFrom(int srcRecordId, string storedName, int dstRecordId)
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
    /// (downloadOf = null) yine octet-stream: tarayıcı içeriği sayfa olarak yorumlamaz.</summary>
    /// <param name="downloadOf">İndirmede dosyanın siparişi: inen dosyanın adına model kodu yazılır.</param>
    public FileStreamResult? Open(OrderFile f, OrderRecord? downloadOf)
    {
        var p = FullPath(f);
        if (p == null || !File.Exists(p)) return null;
        // Delete paylaşımı: dosya o sırada indiriliyor olsa da taşınabilsin / silinebilsin
        var s = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, useAsync: true);
        var res = new FileStreamResult(s, "application/octet-stream") { EnableRangeProcessing = true };
        if (downloadOf != null) res.FileDownloadName = DownloadName(f, downloadOf);
        return res;
    }

    /// <summary>3B dosya klasördeki adıyla ("MSB-27011_yzk.stl") iner. Kodu olmayan siparişte klasördeki ad model adıyla başlar;
    /// müşterinin model adını görme izni olmayabileceği için orada özgün ad kullanılır.</summary>
    static string DownloadName(OrderFile f, OrderRecord r) =>
        f.StoredName.Contains('/') && !string.IsNullOrWhiteSpace(r.Code) ? Path.GetFileName(f.StoredName) : f.FileName;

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
