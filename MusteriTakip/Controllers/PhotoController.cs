using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Data;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Sipariş fotoğrafının filigranlı kopyası. Giriş istemez (siparişe özel linkte de görünür): adresteki anahtar
/// rastgeledir, dosya adından tahmin edilemez. Orijinal fotoğraf buradan verilmez (OrdersController.PhotoOriginal).</summary>
[AllowAnonymous]
public class PhotoController : Controller
{
    private readonly AppDbContext _db;
    private readonly OrderPhotoService _photos;
    public PhotoController(AppDbContext db, OrderPhotoService photos) { _db = db; _photos = photos; }

    [HttpGet("/foto/{key}")]
    public async Task<IActionResult> Show(string key, int k = 0)
    {
        var path = OrderPhotoService.UrlPrefix + key;
        var r = await _db.OrderRecords.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.ImagePath == path);
        if (r == null) return NotFound();
        // ?k=1: listelerdeki küçük resim; yoksa fotoğrafın büyüğü verilir
        var thumb = k == 1 ? _photos.OpenThumb(r) : null;
        if ((thumb ?? _photos.OpenShown(r)) is not { } s) return NotFound();
        // Fotoğraf değişince adresi de değişir: tarayıcı kopyasını yeniden sormadan kullanabilir
        Response.Headers.CacheControl = k == 1 && thumb == null ? "private, max-age=600" : "private, max-age=2592000, immutable";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(s, Path.GetExtension(s.Name).ToLowerInvariant() switch
        {
            ".png" => "image/png", ".webp" => "image/webp", ".gif" => "image/gif", ".bmp" => "image/bmp", _ => "image/jpeg"
        });
    }
}
