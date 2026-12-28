using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Controllers;
using MusteriTakip.Data;
using MusteriTakip.Models;

namespace MusteriTakip.Services;

/// <summary>
/// Yedeği e-postayla gönderir: resimsiz tam yedek (JSON) zip'lenip SMTP ile ek olarak yollanır.
/// Ayarlar → Yedekleme'deki "Şimdi gönder" ve <see cref="BackupMailWorker"/> (her gün otomatik) bunu kullanır.
/// </summary>
public class BackupMailService
{
    /// <summary>Zip için üst sınır. Gmail'in 25 MB sınırı ekin e-postadaki (base64, ~%33 büyük) haline uygulanır.</summary>
    public const long MaxZipBytes = 18L * 1024 * 1024;
    /// <summary>Başarısız denemeden sonra otomatik gönderim en erken bu kadar sonra yeniden denenir.</summary>
    static readonly TimeSpan RetryGap = TimeSpan.FromHours(1);
    public const string DefaultTime = "23:00";

    private readonly AppDbContext _db;
    private readonly BackupService _backup;
    private readonly MailService _mail;
    private readonly SettingsService _settings;
    private readonly ActivityService _act;
    private readonly ILogger<BackupMailService> _log;

    public BackupMailService(AppDbContext db, BackupService backup, MailService mail, SettingsService settings, ActivityService act, ILogger<BackupMailService> log)
    {
        _db = db; _backup = backup; _mail = mail; _settings = settings; _act = act; _log = log;
    }

    public bool MailConfigured => _mail.IsConfigured;

    /// <summary>Adres geçerli bir e-posta mı?</summary>
    public static bool ValidAddress(string? s)
    {
        if (string.IsNullOrWhiteSpace(s) || s.Length > 120) return false;
        try { return new MailAddress(s.Trim()).Address == s.Trim(); } catch { return false; }
    }

    /// <summary>"HH:mm" biçimindeyse saati döndürür, değilse varsayılan (23:00).</summary>
    public static TimeOnly ParseTime(string? s) =>
        TimeOnly.TryParseExact((s ?? "").Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t : TimeOnly.ParseExact(DefaultTime, "HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// Otomatik gönderim zamanı geldiyse gönderilmesi gereken zaman dilimi (yerel saat), gelmediyse null.
    /// En son geçen gönderim saatine bakılır: o saatte program kapalıysa açıldığında hemen gönderilir.
    /// </summary>
    public static DateTime? DueSlot(AppSetting s, DateTime nowLocal, DateTime nowUtc)
    {
        if (!s.BackupMailAuto || !ValidAddress(s.BackupMailTo)) return null;
        var slot = nowLocal.Date + ParseTime(s.BackupMailTime).ToTimeSpan();
        if (nowLocal < slot) slot = slot.AddDays(-1);
        var slotUtc = slot.ToUniversalTime();
        // Bu saatten sonra zaten gönderildiyse ya da otomatik gönderim bu saatten sonra açıldıysa bekle
        if (s.BackupMailOkAt >= slotUtc || s.BackupMailSince >= slotUtc) return null;
        // Bu saat için denendi ama olmadıysa: bir saat geçmeden tekrar deneme
        if (s.BackupMailTryAt is { } tr && tr >= slotUtc && nowUtc - tr < RetryGap) return null;
        return slot;
    }

    /// <summary>Arka plan servisi çağırır: zamanı geldiyse gönderir.</summary>
    public async Task RunIfDueAsync(CancellationToken ct = default)
    {
        var s = await _settings.GetAsync();
        if (DueSlot(s, DateTime.Now, DateTime.UtcNow) == null) return;
        if (!_mail.IsConfigured)
        {
            // SMTP ayarlanmadan her beş dakikada bir hata yazmasın: deneme saati kaydedilir, bir saat sonra yeniden bakılır
            s.BackupMailTryAt = DateTime.UtcNow;
            s.BackupMailError = NotConfiguredText;
            await _db.SaveChangesAsync(ct);
            return;
        }
        await SendAsync(auto: true, ct);
    }

    public const string NotConfiguredText = "E-posta (SMTP) ayarları yapılmamış.";

    /// <summary>Yedeği ayarlardaki adrese gönderir. Sonucu ayarlara ve hareket kayıtlarına yazar.</summary>
    public async Task<(bool ok, string message)> SendAsync(bool auto, CancellationToken ct = default)
    {
        var s = await _settings.GetAsync();
        var to = s.BackupMailTo?.Trim();
        if (!ValidAddress(to)) return (false, "Geçerli bir e-posta adresi girin.");
        if (!_mail.IsConfigured) return (false, NotConfiguredText);

        s.BackupMailTryAt = DateTime.UtcNow;
        string message;
        bool ok;
        try
        {
            var prefix = auto ? "musteri-takip-OTOMATIK-yedek" : "musteri-takip-yedek";
            var json = await _backup.ExportAsync(includeImages: false);
            var zip = Zip(json, SettingsController.StampName(prefix, "json"));
            if (zip.LongLength > MaxZipBytes)
                throw new InvalidOperationException($"Yedek dosyası çok büyük ({Mb(zip.LongLength)}); e-postayla gönderilemez. “Yedek Al” ile klasöre kaydedin.");

            var shop = string.IsNullOrWhiteSpace(s.ShopName) ? "Müşteri Takip" : s.ShopName!;
            var when = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
            var subject = $"{shop} · {(auto ? "Otomatik yedek" : "Yedek")} {when}";
            var html = await BodyAsync(shop, when, auto, zip.LongLength);
            await _mail.SendAsync(to!, subject, html, shop,
                new[] { new MailAttachment(SettingsController.StampName(prefix, "zip"), zip, "application/zip") });

            s.BackupMailOkAt = DateTime.UtcNow;
            s.BackupMailError = null;
            ok = true;
            message = $"Yedek {to} adresine gönderildi ({Mb(zip.LongLength)}).";
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Yedek e-postası gönderilemedi");
            ok = false;
            message = "Yedek gönderilemedi: " + Friendly(ex);
            s.BackupMailError = ActivityService.Cut(message, 500);
        }
        _act.Add(ActivityCat.File, (auto ? "Otomatik e-posta yedeği" : "E-posta yedeği") + (ok ? $" gönderildi: {to}" : $" gönderilemedi: {to}"),
            bad: !ok, who: auto ? ActivityWho.System : null);
        await _db.SaveChangesAsync(ct);
        return (ok, message);
    }

    /// <summary>
    /// Arşiv / yıl sonu devri dosyasını ayarlardaki yedek adresine zip olarak gönderir (günlük yedeğin durum bilgisini değiştirmez).
    /// Adres ya da e-posta ayarı yoksa gönderilmez; sonuç mesajı döner, hareket kayıtlarına yazılır.
    /// </summary>
    public async Task<(bool ok, string message)> SendFileAsync(string title, string jsonName, byte[] json, string note, CancellationToken ct = default)
    {
        var s = await _settings.GetAsync();
        var to = s.BackupMailTo?.Trim();
        if (!ValidAddress(to)) return (false, "E-posta adresi ayarlanmadığı için gönderilmedi (Admin Paneli → Arşiv ve Yedekleme → E-postayla gönder).");
        if (!_mail.IsConfigured) return (false, "E-posta (SMTP) ayarları yapılmadığı için gönderilmedi.");
        bool ok; string message;
        try
        {
            var zip = Zip(json, jsonName);
            if (zip.LongLength > MaxZipBytes)
                throw new InvalidOperationException($"Dosya çok büyük ({Mb(zip.LongLength)}); e-postayla gönderilemedi. Sunucudaki arşiv klasöründe duruyor.");
            var shop = string.IsNullOrWhiteSpace(s.ShopName) ? "Müşteri Takip" : s.ShopName!;
            var when = DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
            string H(string x) => WebUtility.HtmlEncode(x);
            var html = $@"<div style=""font-family:Segoe UI,Arial,sans-serif;font-size:14px;color:#222;line-height:1.5"">
<p><b>{H(shop)}</b> · {H(title)} ektedir ({H(when)}, {H(Mb(zip.LongLength))} zip).</p>
<p>{H(note)}</p>
<p style=""color:#666"">Müşteri şifreleri, giriş bilgileri ve izinleri bu dosyada yoktur. Dosyanın bir kopyası sunucudaki arşiv klasöründe de saklanır.</p>
</div>";
            await _mail.SendAsync(to!, $"{shop} · {title} {when}", html, shop,
                new[] { new MailAttachment(Path.ChangeExtension(jsonName, ".zip"), zip, "application/zip") });
            ok = true;
            message = $"{to} adresine e-postayla gönderildi.";
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Arşiv e-postası gönderilemedi");
            ok = false;
            message = "E-postayla gönderilemedi: " + Friendly(ex);
        }
        _act.Add(ActivityCat.File, $"{title} e-postası " + (ok ? $"gönderildi: {to}" : $"gönderilemedi: {to}"), bad: !ok);
        await _db.SaveChangesAsync(ct);
        return (ok, message);
    }

    static byte[] Zip(byte[] json, string entryName)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var e = z.CreateEntry(entryName, CompressionLevel.SmallestSize);
            using var w = e.Open();
            w.Write(json);
        }
        return ms.ToArray();
    }

    async Task<string> BodyAsync(string shop, string when, bool auto, long size)
    {
        var nC = await _db.Customers.CountAsync();
        var nR = await _db.OrderRecords.CountAsync();
        var nP = await _db.Payments.CountAsync();
        var nE = await _db.Expenses.CountAsync();
        string H(string x) => WebUtility.HtmlEncode(x);
        return $@"<div style=""font-family:Segoe UI,Arial,sans-serif;font-size:14px;color:#222;line-height:1.5"">
<p><b>{H(shop)}</b> {(auto ? "otomatik yedeği" : "yedeği")} ektedir.</p>
<table style=""border-collapse:collapse"">
<tr><td style=""padding:2px 12px 2px 0;color:#666"">Tarih</td><td>{H(when)}</td></tr>
<tr><td style=""padding:2px 12px 2px 0;color:#666"">Müşteri</td><td>{nC}</td></tr>
<tr><td style=""padding:2px 12px 2px 0;color:#666"">Sipariş / borç</td><td>{nR}</td></tr>
<tr><td style=""padding:2px 12px 2px 0;color:#666"">Ödeme</td><td>{nP}</td></tr>
<tr><td style=""padding:2px 12px 2px 0;color:#666"">Gider</td><td>{nE}</td></tr>
<tr><td style=""padding:2px 12px 2px 0;color:#666"">Dosya</td><td>{H(Mb(size))} (zip)</td></tr>
</table>
<p style=""color:#666"">Fotoğraflar e-posta yedeğine eklenmez. Geri yüklemek için zip dosyasını açın, içindeki .json dosyasını
Admin Paneli → Arşiv ve Yedekleme → <b>Yedeği Yükle</b> ile seçin.</p>
</div>";
    }

    static string Mb(long b) => b >= 1024 * 1024
        ? (b / 1024d / 1024d).ToString("0.0", CultureInfo.GetCultureInfo("tr-TR")) + " MB"
        : Math.Max(1, b / 1024) + " KB";

    /// <summary>SMTP hatalarını anlaşılır Türkçe metne çevirir.</summary>
    static string Friendly(Exception ex)
    {
        var inner = ex; while (inner.InnerException != null) inner = inner.InnerException;
        var m = inner.Message;
        if (ex is SmtpException se)
        {
            if (m.Contains("5.7.0") || m.Contains("5.7.8") || m.Contains("Authentication", StringComparison.OrdinalIgnoreCase) || se.StatusCode == SmtpStatusCode.ClientNotPermitted)
                return "E-posta hesabına giriş yapılamadı. Kullanıcı adını ve Gmail uygulama şifresini kontrol edin.";
            if (m.Contains("5.3.4") || m.Contains("size", StringComparison.OrdinalIgnoreCase))
                return "E-posta sunucusu dosyayı çok büyük buldu.";
            if (inner is System.Net.Sockets.SocketException || inner is IOException || m.Contains("timed out", StringComparison.OrdinalIgnoreCase))
                return "E-posta sunucusuna bağlanılamadı. İnternet bağlantısını kontrol edin.";
        }
        return m;
    }
}

/// <summary>Arka planda beş dakikada bir otomatik e-posta yedeğinin zamanı gelip gelmediğine bakar.</summary>
public class BackupMailWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<BackupMailWorker> _log;
    public BackupMailWorker(IServiceScopeFactory scopes, ILogger<BackupMailWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            // Açılışta veritabanı hazırlığı bitsin diye biraz beklenir
            await Task.Delay(TimeSpan.FromSeconds(45), ct);
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
            do
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<BackupMailService>().RunIfDueAsync(ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.LogError(ex, "Otomatik e-posta yedeği kontrolü başarısız");
                }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { /* uygulama kapanıyor */ }
    }
}
