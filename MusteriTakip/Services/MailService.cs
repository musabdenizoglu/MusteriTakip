using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace MusteriTakip.Services;

/// <summary>SMTP ayarları — appsettings.json → "Mail" bölümü.
/// Gmail için: Host "smtp.gmail.com", Port 587, EnableSsl true, User = Gmail adresi,
/// Password = Google hesabında oluşturulan 16 haneli "uygulama şifresi" (normal şifre çalışmaz).</summary>
public class MailOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string? User { get; set; }
    public string? Password { get; set; }
    /// <summary>Gönderen adresi; boşsa User kullanılır.</summary>
    public string? From { get; set; }
    /// <summary>Gönderen adı; boşsa işyeri adı kullanılır.</summary>
    public string? FromName { get; set; }
}

/// <summary>E-posta dosya eki.</summary>
public record MailAttachment(string FileName, byte[] Data, string ContentType);

public class MailService
{
    // IOptionsMonitor: ayarlar (user-secrets / appsettings) değişince program yeniden başlatılmadan da okunur
    private readonly IOptionsMonitor<MailOptions> _mon;
    private MailOptions _o => _mon.CurrentValue;
    public MailService(IOptionsMonitor<MailOptions> o) { _mon = o; }

    /// <summary>SMTP ayarları girilmiş mi?</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_o.Host) && !string.IsNullOrWhiteSpace(FromAddress);

    /// <summary>Gönderen adresi: From boşsa ("" dahil) User. appsettings'te "From": "" boş metin olarak durur.</summary>
    string? FromAddress => string.IsNullOrWhiteSpace(_o.From) ? _o.User?.Trim() : _o.From.Trim();

    /// <summary>HTML e-posta gönderir. Hata olursa istisna fırlatır.</summary>
    public Task SendAsync(string to, string subject, string html, string? fromName = null) =>
        SendAsync(to, subject, html, fromName, null);

    /// <summary>HTML e-posta gönderir; <paramref name="attachments"/> dosya ekleridir. Hata olursa istisna fırlatır.</summary>
    public async Task SendAsync(string to, string subject, string html, string? fromName, IEnumerable<MailAttachment>? attachments)
    {
        if (!IsConfigured) throw new InvalidOperationException("E-posta ayarları yapılmamış.");
        using var msg = new MailMessage
        {
            From = new MailAddress(FromAddress!,string.IsNullOrWhiteSpace(_o.FromName) ? fromName : _o.FromName),
            Subject = subject,
            Body = html,
            IsBodyHtml = true,
            BodyEncoding = System.Text.Encoding.UTF8,
            SubjectEncoding = System.Text.Encoding.UTF8
        };
        msg.To.Add(to);
        if (attachments != null)
            foreach (var a in attachments)
                msg.Attachments.Add(new Attachment(new MemoryStream(a.Data), a.FileName, a.ContentType));
        using var smtp = new SmtpClient(_o.Host, _o.Port)
        {
            EnableSsl = _o.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            // Ekli e-postalar (yedek dosyası) yavaş bağlantıda 20 saniyeye sığmayabilir
            Timeout = msg.Attachments.Count > 0 ? 180000 : 20000
        };
        if (!string.IsNullOrWhiteSpace(_o.User))
            smtp.Credentials = new NetworkCredential(_o.User, _o.Password);
        await smtp.SendMailAsync(msg);
    }
}
