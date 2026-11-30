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

public class MailService
{
    private readonly MailOptions _o;
    public MailService(IOptions<MailOptions> o) { _o = o.Value; }

    /// <summary>SMTP ayarları girilmiş mi?</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_o.Host) && !string.IsNullOrWhiteSpace(_o.From ?? _o.User);

    /// <summary>HTML e-posta gönderir. Hata olursa istisna fırlatır.</summary>
    public async Task SendAsync(string to, string subject, string html, string? fromName = null)
    {
        if (!IsConfigured) throw new InvalidOperationException("E-posta ayarları yapılmamış.");
        using var msg = new MailMessage
        {
            From = new MailAddress((_o.From ?? _o.User)!, string.IsNullOrWhiteSpace(_o.FromName) ? fromName : _o.FromName),
            Subject = subject,
            Body = html,
            IsBodyHtml = true,
            BodyEncoding = System.Text.Encoding.UTF8,
            SubjectEncoding = System.Text.Encoding.UTF8
        };
        msg.To.Add(to);
        using var smtp = new SmtpClient(_o.Host, _o.Port)
        {
            EnableSsl = _o.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = 20000
        };
        if (!string.IsNullOrWhiteSpace(_o.User))
            smtp.Credentials = new NetworkCredential(_o.User, _o.Password);
        await smtp.SendMailAsync(msg);
    }
}
