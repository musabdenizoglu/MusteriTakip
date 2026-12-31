using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Telefondaki "Seçilenleri kolaj yap": seçilen siparişlerin fotoğraf adresleri ve hazır kolajın e-postayla gönderilmesi.
/// Kolaj telefonda çizilir (wwwroot/js/collage.js) ve arşive kaydedilmez. Yalnız yönetici (StaffOnlyConvention).</summary>
public class CollageController : Controller
{
    private readonly AppDbContext _db;
    private readonly OrderPhotoService _photos;
    private readonly MailService _mail;
    private readonly SettingsService _settings;
    private readonly ActivityService _act;
    private readonly ILogger<CollageController> _log;

    public CollageController(AppDbContext db, OrderPhotoService photos, MailService mail, SettingsService settings, ActivityService act, ILogger<CollageController> log)
    {
        _db = db; _photos = photos; _mail = mail; _settings = settings; _act = act; _log = log;
    }

    /// <summary>Müşterinin seçilen siparişleri (borç ve başka müşterinin siparişi alınmaz), sipariş listesiyle aynı sırada.
    /// shown: programda görünen (filigranlı) fotoğraf, original: filigransız orijinal; diskte yoksa null.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Photos(int customerId, int[] ids)
    {
        var c = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId);
        if (c == null) return NotFound();
        var recs = await _db.OrderRecords.AsNoTracking()
            .Where(r => r.CustomerId == customerId && !r.IsDebt && ids.Contains(r.Id))
            .OrderByDescending(r => r.Date).ThenByDescending(r => r.CreatedAt).ToListAsync();
        return Json(new
        {
            cust = new { id = c.Id, name = c.Name, code = c.Code, wa = Fmt.WaPhone(c.Phone), email = c.Email },
            photos = recs.Select(r => new
            {
                id = r.Id,
                code = string.IsNullOrWhiteSpace(r.Code) ? r.Model : r.Code,
                shown = _photos.ShownPath(PhotoRef.Of(r)) != null ? r.ImagePath : null,
                shownExt = Ext(r.ImagePath),
                original = _photos.OriginalExists(r.PhotoOriginal) ? Url.Action("PhotoOriginal", "Orders", new { id = r.Id }) : null,
                originalExt = Ext(r.PhotoOriginal)
            })
        });
    }

    static string Ext(string? path) => Path.GetExtension(path ?? "").TrimStart('.').ToUpperInvariant();

    /// <summary>Kolajı (yalnız PDF ya da JPG) e-postaya ekleyip gönderir. Arşive yazılmaz.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Mail(int customerId, string? to, IFormFile? file)
    {
        var c = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId);
        if (c == null) return Json(new { ok = false, msg = "Müşteri bulunamadı." });
        to = to?.Trim();
        if (!BackupMailService.ValidAddress(to)) return Json(new { ok = false, msg = "Geçerli bir e-posta adresi yazın." });
        // Dosyanın türü içeriğinden anlaşılır; PDF ya da JPG değilse gönderilmez
        var data = await StatementsController.ReadAsync(file);
        if (data == null || StatementArchiveService.KindOf(data) is not { } kind) return Json(new { ok = false, msg = "Kolaj dosyası okunamadı. Yalnız PDF ya da JPG gönderilebilir." });
        if (!_mail.IsConfigured) return Json(new { ok = false, msg = "E-posta ayarları yapılmamış (appsettings.json → Mail)." });

        var st = await _settings.GetAsync();
        var shop = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName!;
        static string H(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
        var html = $"<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:15px;color:#222\"><p>Merhaba {H(c.Name)},</p>" +
                   $"<p>Model kolajınız ektedir.</p><p>İyi günler dileriz.<br>{H(shop)}</p></div>";
        var name = $"Kolaj {OrderPhotoService.Clean(c.Name, 80)} {DateTime.Now:dd.MM.yyyy}.{kind}";
        try
        {
            await _mail.SendAsync(to!, $"{shop} · Model kolajınız", html, shop,
                new[] { new MailAttachment(name, data, kind == "pdf" ? "application/pdf" : "image/jpeg") });
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Kolaj e-postası gönderilemedi (müşteri {CustomerId})", c.Id);
            return Json(new { ok = false, msg = "E-posta gönderilemedi. İnternet bağlantısını ve mail ayarlarını kontrol edip yeniden deneyin." });
        }
        // E-posta gitti: hareket kaydı yazılamasa da "gönderilemedi" denmez, yoksa ikinci kez gönderilir
        try { await _act.LogAsync(ActivityCat.File, $"Kolaj e-postayla gönderildi: {to}", c.Id); }
        catch (Exception ex) { _log.LogError(ex, "Kolaj hareket kaydı yazılamadı (müşteri {CustomerId})", c.Id); }
        return Json(new { ok = true, msg = $"Kolaj {to} adresine gönderildi." });
    }
}
