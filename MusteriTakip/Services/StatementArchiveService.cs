using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Models;

namespace MusteriTakip.Services;

/// <summary>
/// Ekstre arşivi: App_Data/HesapEkstreleri/{müşteri kodu}-{müşteri adı} Hesap Ekstresi/{kod}-{ad}-gg.aa.yyyy-SS.dd.pdf|jpg.
/// Ekstre oluşturulunca değil, yalnız indirilince ya da WhatsApp / e-postayla gönderilince kaydedilir (StatementsController).
/// Klasör wwwroot dışındadır; dosyalar yalnız yönetici girişiyle açılır.
/// </summary>
public class StatementArchiveService
{
    public const string Download = "indir", WhatsApp = "whatsapp", Mail = "mail";
    public static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>
    {
        [Download] = "İndirildi", [WhatsApp] = "WhatsApp", [Mail] = "Mail"
    };

    // Boş ad seçip dosyayı yazma / taşıma tek sıradan yürür: iki kayıt aynı adı almasın
    static readonly SemaphoreSlim Gate = new(1, 1);

    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<StatementArchiveService> _log;

    public StatementArchiveService(AppDbContext db, IWebHostEnvironment env, ILogger<StatementArchiveService> log)
    {
        _db = db; _env = env; _log = log;
    }

    public string RootDir => Path.Combine(_env.ContentRootPath, "App_Data", "HesapEkstreleri");

    // ---------------- adlar ----------------

    static string DirName(Customer c) => OrderPhotoService.DirName(c) + " Hesap Ekstresi";

    /// <summary>Uzantısız dosya adı. Windows dosya adında ":" olamadığı için saat "20.45" yazılır.</summary>
    static string BaseName(Customer c, DateTime atUtc) => OrderPhotoService.DirName(c) + "-" +
        DateTime.SpecifyKind(atUtc, DateTimeKind.Utc).ToLocalTime().ToString("dd.MM.yyyy-HH.mm", CultureInfo.InvariantCulture);

    /// <summary>Dosyanın türü içeriğinden anlaşılır (adına güvenilmez); PDF ya da JPG değilse null.</summary>
    public static string? KindOf(ReadOnlySpan<byte> b) =>
        b.StartsWith("%PDF-"u8) ? "pdf" : b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF ? "jpg" : null;

    /// <summary>Göreli yolun diskteki yeri; arşiv klasörünün dışını gösteriyorsa null.</summary>
    string? Full(string? rel)
    {
        if (string.IsNullOrWhiteSpace(rel)) return null;
        var root = Path.GetFullPath(RootDir) + Path.DirectorySeparatorChar;
        var p = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
        return p.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? p : null;
    }

    /// <summary>Klasörde boş olan yol: ad doluysa sonuna " (2)", " (3)"… eklenir. PDF ve JPG aynı adı alabilir.</summary>
    string FreePath(string dir, string name, string ext)
    {
        var rel = $"{dir}/{name}{ext}";
        for (var i = 2; File.Exists(Full(rel)!); i++) rel = $"{dir}/{name} ({i}){ext}";
        return rel;
    }

    // ---------------- kaydetme ----------------

    /// <summary>Ekstreyi müşterinin klasörüne yazar ve arşive ekler. PDF / JPG olmayan içerikte null döner.</summary>
    public async Task<StatementArchive?> SaveAsync(Customer c, byte[] data, string action)
    {
        if (!Labels.ContainsKey(action) || KindOf(data) is not { } kind) return null;
        var now = DateTime.UtcNow;
        await Gate.WaitAsync();
        try
        {
            var dir = DirName(c);
            Directory.CreateDirectory(Path.Combine(RootDir, dir));
            var rel = FreePath(dir, BaseName(c, now), "." + kind);
            await File.WriteAllBytesAsync(Full(rel)!, data);
            var a = new StatementArchive { CustomerId = c.Id, File = rel, Actions = action, Size = data.LongLength, CreatedAt = now };
            _db.StatementArchives.Add(a);
            try { await _db.SaveChangesAsync(); }
            catch { TryDelete(rel); throw; }   // listede görünmeyecek dosya klasörde kalmasın
            return a;
        }
        finally { Gate.Release(); }
    }

    /// <summary>Aynı önizlemede ikinci bir işlem (ör. indirildikten sonra gönderildi): yeni dosya yazılmaz, işlem eklenir.</summary>
    public async Task AddActionAsync(StatementArchive a, string action)
    {
        var l = a.Actions.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (!Labels.ContainsKey(action) || l.Contains(action)) return;
        a.Actions = string.Join(",", l.Append(action));
        await _db.SaveChangesAsync();
    }

    // ---------------- klasör / dosya adlarını güncel tutma ----------------

    /// <summary>Müşterinin kodu / adı değişince ya da birleştirilince ekstreleri olması gereken klasöre ve ada taşır.
    /// Taşınamayan (açık olan) dosya yerinde kalır ve çalışmaya devam eder; sonraki çağrıda yeniden denenir.</summary>
    public async Task SyncCustomerAsync(int customerId)
    {
        var c = await _db.Customers.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId);
        if (c == null) return;
        await Gate.WaitAsync();
        try
        {
            var dir = DirName(c);
            foreach (var a in await _db.StatementArchives.Where(x => x.CustomerId == customerId).OrderBy(x => x.Id).ToListAsync())
            {
                var ext = Path.GetExtension(a.File);
                var name = BaseName(c, a.CreatedAt);
                if (Regex.IsMatch(a.File, "^" + Regex.Escape($"{dir}/{name}") + @"( \(\d+\))?" + Regex.Escape(ext) + "$")) continue;
                if (Full(a.File) is not { } src || !File.Exists(src)) continue;
                var to = FreePath(dir, name, ext);
                try
                {
                    Directory.CreateDirectory(Path.Combine(RootDir, dir));
                    File.Move(src, Full(to)!);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _log.LogWarning(ex, "Ekstre taşınamadı: {From} → {To}", a.File, to);
                    continue;
                }
                RemoveIfEmpty(Path.GetDirectoryName(src)!);
                a.File = to;
                await _db.SaveChangesAsync();
            }
        }
        finally { Gate.Release(); }
    }

    /// <summary>Müşteri birleştirme: kaynağın ekstreleri hedef müşterinin arşivine ve klasörüne geçer.</summary>
    public async Task MergeAsync(int fromId, int toId)
    {
        await _db.StatementArchives.Where(x => x.CustomerId == fromId).ExecuteUpdateAsync(s => s.SetProperty(x => x.CustomerId, toId));
        await SyncCustomerAsync(toId);
    }

    /// <summary>Yedekten geri yüklemeden sonra: müşterinin klasöründe duran, listede olmayan ekstreler yeniden listeye eklenir.</summary>
    /// <param name="actions">Yedekteki işlem bilgileri (yol → "indir,mail"); yedekte olmayan dosyada boş kalır.</param>
    public async Task RelinkAsync(int customerId, IReadOnlyDictionary<string, string> actions)
    {
        var c = await _db.Customers.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId);
        if (c == null) return;
        var dir = DirName(c);
        var full = Path.Combine(RootDir, dir);
        if (!Directory.Exists(full)) return;
        var known = (await _db.StatementArchives.Select(x => x.File).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in new DirectoryInfo(full).GetFiles())
        {
            var rel = dir + "/" + f.Name;
            if (f.Extension.ToLowerInvariant() is not (".pdf" or ".jpg") || known.Contains(rel)) continue;
            // Kayıt zamanı dosya adındadır; klasör kopyalandıysa dosyanın kendi tarihi değişmiş olabilir
            var m = Regex.Match(f.Name, @"-(\d\d\.\d\d\.\d{4}-\d\d\.\d\d)( \(\d+\))?\.\w+$");
            var at = m.Success && DateTime.TryParseExact(m.Groups[1].Value, "dd.MM.yyyy-HH.mm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d)
                ? d.ToUniversalTime() : f.LastWriteTimeUtc;
            var act = string.Join(",", (actions.GetValueOrDefault(rel) ?? "").Split(',').Where(Labels.ContainsKey).Distinct());
            _db.StatementArchives.Add(new StatementArchive { CustomerId = customerId, File = rel, Actions = act, Size = f.Length, CreatedAt = at });
        }
        await _db.SaveChangesAsync();
    }

    // ---------------- silme ----------------

    /// <summary>Müşteri kalıcı silinirken ekstre dosyaları da silinir (satırlar müşteriyle birlikte gider).</summary>
    public async Task DeleteForCustomerAsync(int customerId)
    {
        foreach (var f in await _db.StatementArchives.Where(x => x.CustomerId == customerId).Select(x => x.File).ToListAsync()) TryDelete(f);
    }

    /// <summary>Bütün ekstre dosyalarını siler (Ayarlar → tümünü sıfırla, yalnız sunucuda).</summary>
    public void DeleteAll()
    {
        if (!Directory.Exists(RootDir)) return;
        foreach (var d in Directory.GetDirectories(RootDir))
            try { Directory.Delete(d, true); } catch (Exception ex) { _log.LogWarning(ex, "Ekstre klasörü silinemedi: {Dir}", d); }
    }

    void TryDelete(string rel)
    {
        if (Full(rel) is not { } p) return;
        try { if (File.Exists(p)) File.Delete(p); } catch (Exception ex) { _log.LogWarning(ex, "Ekstre silinemedi: {File}", rel); }
        RemoveIfEmpty(Path.GetDirectoryName(p)!);
    }

    static void RemoveIfEmpty(string dir)
    {
        try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { /* klasör açık olabilir */ }
    }

    // ---------------- okuma ----------------

    public bool Exists(StatementArchive a) => Full(a.File) is { } p && File.Exists(p);

    public FileStream? Open(StatementArchive a)
    {
        if (Full(a.File) is not { } p || !File.Exists(p)) return null;
        // Delete paylaşımı: dosya o sırada gösteriliyor olsa da taşınabilsin / silinebilsin
        return new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, useAsync: true);
    }
}
