using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Models;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Ekstre arşivi: indirilen / gönderilen hesap ekstrelerini saklama, müşteriye e-postayla gönderme, listeleme ve açma.
/// Sayfa yenilenmeden çağrılır (wwwroot/js/statement.js). Yalnız yönetici (StaffOnlyConvention).</summary>
public class StatementsController : Controller
{
    private const long MaxSize = 40L * 1024 * 1024;

    private readonly AppDbContext _db;
    private readonly StatementArchiveService _arch;
    private readonly MailService _mail;
    private readonly SettingsService _settings;
    private readonly ActivityService _act;
    private readonly ILogger<StatementsController> _log;

    public StatementsController(AppDbContext db, StatementArchiveService arch, MailService mail, SettingsService settings, ActivityService act, ILogger<StatementsController> log)
    {
        _db = db; _arch = arch; _mail = mail; _settings = settings; _act = act; _log = log;
    }

    /// <summary>İndirilen ya da WhatsApp'ta paylaşılan ekstreyi arşive kaydeder. archiveId: aynı önizlemede daha önce kaydedildiyse o kayıt.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int customerId, string act, int? archiveId, IFormFile? file)
    {
        if (act is not (StatementArchiveService.Download or StatementArchiveService.WhatsApp)) return BadRequest();
        var c = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId);
        if (c == null) return Json(new { ok = false, msg = "Müşteri bulunamadı." });
        var a = await KeepAsync(c, await ReadAsync(file), act, archiveId);
        if (a == null) return Json(new { ok = false, msg = "Ekstre dosyası okunamadı." });
        return Json(new { ok = true, id = a.Id, name = Path.GetFileName(a.File) });
    }

    /// <summary>Ekstreyi e-postaya ekleyip gönderir; gönderilirse arşive kaydeder.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Mail(int customerId, string? to, int? archiveId, IFormFile? file)
    {
        var c = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId);
        if (c == null) return Json(new { ok = false, msg = "Müşteri bulunamadı." });
        to = to?.Trim();
        if (!BackupMailService.ValidAddress(to)) return Json(new { ok = false, msg = "Geçerli bir e-posta adresi yazın." });
        if (!_mail.IsConfigured) return Json(new { ok = false, msg = "E-posta ayarları yapılmamış (appsettings.json → Mail)." });
        var data = await ReadAsync(file);
        if (data == null || StatementArchiveService.KindOf(data) is not { } kind) return Json(new { ok = false, msg = "Ekstre dosyası okunamadı." });

        var st = await _settings.GetAsync();
        var shop = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName!;
        static string H(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
        var html = $"<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:15px;color:#222\"><p>Merhaba {H(c.Name)},</p>" +
                   $"<p>Hesap ekstreniz ektedir.</p><p>İyi günler dileriz.<br>{H(shop)}</p></div>";
        var name = $"Hesap Ekstresi {OrderPhotoService.Clean(c.Name, 80)} {DateTime.Now:dd.MM.yyyy}.{kind}";
        try
        {
            await _mail.SendAsync(to!, $"{shop} · Hesap ekstreniz", html, shop,
                new[] { new MailAttachment(name, data, kind == "pdf" ? "application/pdf" : "image/jpeg") });
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Ekstre e-postası gönderilemedi (müşteri {CustomerId})", c.Id);
            return Json(new { ok = false, msg = "E-posta gönderilemedi. İnternet bağlantısını ve mail ayarlarını kontrol edip yeniden deneyin." });
        }
        // E-posta gitti: bundan sonraki hata "gönderilemedi" gibi gösterilmez, yoksa ikinci kez gönderilir
        try
        {
            var a = await KeepAsync(c, data, StatementArchiveService.Mail, archiveId);
            await _act.LogAsync(ActivityCat.File, $"Hesap ekstresi e-postayla gönderildi: {to}", c.Id);
            return Json(new { ok = true, id = a?.Id, msg = $"Ekstre {to} adresine gönderildi." });
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Gönderilen ekstre arşive kaydedilemedi (müşteri {CustomerId})", c.Id);
            return Json(new { ok = true, msg = $"Ekstre {to} adresine gönderildi ama arşive kaydedilemedi." });
        }
    }

    /// <summary>Müşterinin arşivlenmiş ekstreleri, en yenisi üstte.</summary>
    public async Task<IActionResult> List(int id)
    {
        var l = await _db.StatementArchives.AsNoTracking().Where(x => x.CustomerId == id)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToListAsync();
        return Json(l.Select(a =>
        {
            var at = DateTime.SpecifyKind(a.CreatedAt, DateTimeKind.Utc).ToLocalTime();
            return new
            {
                id = a.Id,
                url = _arch.Exists(a) ? Url.Action(nameof(Open), new { id = a.Id }) : null,   // null: dosya klasörden silinmiş
                name = Path.GetFileName(a.File),
                date = at.ToString("dd.MM.yyyy"), time = at.ToString("HH:mm"),
                kind = Path.GetExtension(a.File).TrimStart('.').ToUpperInvariant(),
                actions = string.Join(" · ", a.Actions.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(k => StatementArchiveService.Labels.GetValueOrDefault(k, k)))
            };
        }));
    }

    /// <summary>Arşivdeki ekstreyi tarayıcıda açar (indirmeden).</summary>
    public async Task<IActionResult> Open(int id)
    {
        var a = await _db.StatementArchives.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (a == null || _arch.Open(a) is not { } fs) return NotFound();
        var cd = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
        cd.SetHttpFileName(Path.GetFileName(a.File));
        Response.Headers.ContentDisposition = cd.ToString();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        return File(fs, a.File.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "application/pdf" : "image/jpeg", enableRangeProcessing: true);
    }

    internal static async Task<byte[]?> ReadAsync(IFormFile? f)
    {
        if (f == null || f.Length == 0 || f.Length > MaxSize) return null;
        using var ms = new MemoryStream((int)f.Length);
        await f.CopyToAsync(ms);
        return ms.ToArray();
    }

    async Task<StatementArchive?> KeepAsync(Customer c, byte[]? data, string action, int? archiveId)
    {
        if (archiveId is { } aid && await _db.StatementArchives.FirstOrDefaultAsync(x => x.Id == aid && x.CustomerId == c.Id) is { } old
            // PDF ile JPG ayrı kayıttır: dosyanın türü kayıttakiyle aynı olmalı
            && (data == null || StatementArchiveService.KindOf(data) is not { } kind || old.File.EndsWith("." + kind, StringComparison.OrdinalIgnoreCase)))
        {
            await _arch.AddActionAsync(old, action);
            return old;
        }
        return data == null ? null : await _arch.SaveAsync(c, data, action);
    }
}
