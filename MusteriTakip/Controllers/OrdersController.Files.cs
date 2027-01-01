using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MusteriTakip.Helpers;
using MusteriTakip.Models;
using MusteriTakip.Models.ViewModels;
using MusteriTakip.Services;

namespace MusteriTakip.Controllers;

/// <summary>Sipariş dosyaları ve paylaşım (müşteri sayfasındaki 📎 kartı).
/// Kart işlemleri sayfayı yenilemez: her POST kartın gövdesini (_FilesBody) yeniden çizip döndürür;
/// mesaj gövdenin data-of-msg özniteliğinde, satırdaki 📎 düğmesinin yeni hâli gövdedeki şablonda gelir.</summary>
public partial class OrdersController
{
    private Task<OrderRecord?> LoadForFilesAsync(int id) =>
        _db.OrderRecords.Include(x => x.Customer).Include(x => x.Files).Include(x => x.Links)
            .FirstOrDefaultAsync(x => x.Id == id && !x.IsDebt);

    private static string RecTxt(OrderRecord r) => string.Join(" · ", new[] { r.Code, r.Model }.Where(s => !string.IsNullOrWhiteSpace(s)));

    private string ShareUrl(OrderRecord r) => $"{Request.Scheme}://{Request.Host}{Request.PathBase}/s/{r.ShareToken}";

    private OrderFilesVm FilesVm(OrderRecord r, string? msg = null, bool err = false) => new()
    {
        R = r,
        C = r.Customer!,
        ShareUrl = r.ShareToken != null ? ShareUrl(r) : null,
        Missing = r.Files.Where(f => !_files.Exists(f)).Select(f => f.Id).ToHashSet(),
        Pending = PendingFiles(r),
        PendingLinks = PendingLinks(r),
        NotifyBlock = NotifyBlock(r.Customer!, r.Links.Count > 0),
        NotifyMail = CanMail(r.Customer!),
        NotifyWaUrl = NotifyWaUrl(r),
        Msg = msg,
        Err = err
    };

    private IActionResult Body(OrderRecord r, string? msg = null, bool err = false, bool del = false)
    {
        var vm = FilesVm(r, msg, err);
        vm.Del = del;
        return PartialView("_FilesBody", vm);
    }

    // GET /Orders/Files/5 — 📎 kartı
    public async Task<IActionResult> Files(int id)
    {
        var r = await LoadForFilesAsync(id);
        if (r == null) return NotFound();
        ViewData["Back"] = Url.Action("Details", "Customers", new { id = r.CustomerId });
        return View("Files", FilesVm(r));
    }

    // POST /Orders/FileUpload/5 (çoklu dosya)
    [HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(512L * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 512L * 1024 * 1024)]
    public async Task<IActionResult> FileUpload(int id, List<IFormFile> files)
    {
        var r = await LoadForFilesAsync(id);
        if (r == null) return NotFound();
        files = files.Where(f => f != null).ToList();
        if (files.Count == 0) return Body(r, "Yüklenecek dosya seçilmedi.", true);

        var added = new List<OrderFile>();
        var errors = new List<string>();
        foreach (var f in files)
        {
            var why = OrderFileService.RejectReason(f.FileName, f.Length);
            if (why != null) { errors.Add(why); continue; }
            try { added.Add(await _files.SaveAsync(r, r.Customer!, f)); }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Dosya kaydedilemedi (sipariş {RecordId}, {Name})", r.Id, f.FileName);
                errors.Add($"{f.FileName}: kaydedilemedi.");
            }
        }
        // E-posta hemen gitmez: yanlış dosya silinebilsin diye kartta / çıkışta sorulur (FilesNotify, FilesNotifySkip)
        var ask = CanNotify(r.Customer!);
        foreach (var a in added) { a.NotifyPending = ask; r.Files.Add(a); }
        if (added.Count > 0)
        {
            _act.Add(ActivityCat.File, $"Siparişe dosya eklendi: {string.Join(", ", added.Select(a => a.FileName))} → {RecTxt(r)}", r.CustomerId);
            await _db.SaveChangesAsync();
        }

        var msg = added.Count switch { 0 => "", 1 => "Dosya eklendi.", var n => $"{n} dosya eklendi." };
        if (errors.Count > 0) msg = (msg + " " + string.Join(" ", errors)).Trim();
        return Body(r, msg, added.Count == 0);
    }

    // POST /Orders/FileDelete?fileId=7
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> FileDelete(int fileId)
    {
        var f = await _db.OrderFiles.FirstOrDefaultAsync(x => x.Id == fileId);
        if (f == null) return NotFound();
        var r = await LoadForFilesAsync(f.OrderRecordId);
        if (r == null) return NotFound();
        _files.Delete(f);
        r.Files.Remove(f);
        _db.OrderFiles.Remove(f);
        _act.Add(ActivityCat.File, $"Siparişten dosya silindi: {f.FileName} → {RecTxt(r)}", r.CustomerId);
        await _db.SaveChangesAsync();
        return Body(r, "Dosya silindi.", del: true);
    }

    // GET /Orders/FileGet?fileId=7[&inline=true] — yönetici indirmesi / önizleme verisi (kayıt yazmaz)
    public async Task<IActionResult> FileGet(int fileId, bool inline = false)
    {
        var f = await _db.OrderFiles.Include(x => x.OrderRecord).FirstOrDefaultAsync(x => x.Id == fileId);
        if (f?.OrderRecord == null) return NotFound();
        return (IActionResult?)_files.Open(f, downloadOf: inline ? null : f.OrderRecord) ?? NotFound("Dosya bulunamadı.");
    }

    // GET /Orders/LinkPreview/5 (link kimliği) — harici linkteki 3B dosyanın adresi (Drive / Dropbox; kayıt yazmaz)
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> LinkPreview(int id, [FromServices] LinkPreviewService links) =>
        links.Get(await _db.OrderLinks.FirstOrDefaultAsync(x => x.Id == id)) is { } p ? Json(p) : NotFound();

    // POST /Orders/LinkAdd/5 (sipariş kimliği) — harici link ekler (Drive, Dropbox, WeTransfer…)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> LinkAdd(int id, string? url)
    {
        var r = await LoadForFilesAsync(id);
        if (r == null) return NotFound();
        if (CleanUrl(url) is not { } clean) return Body(r, "Harici link http:// ya da https:// ile başlayan geçerli bir adres olmalı.", true);
        var l = r.Links.FirstOrDefault(x => x.Url == clean);
        var exists = l != null;
        var remote = LinkPreviewService.HasRemoteName(clean);
        if (l != null && (l.Name != null || !remote)) return Body(r, "Bu link zaten ekli.", true);
        l ??= new OrderLink { Url = clean, CreatedAt = DateTime.UtcNow };
        l.Name = await LinkPreviewService.FetchNameAsync(clean);
        if (!exists)
        {
            l.NotifyPending = CanNotifyLinks(r.Customer!);   // müşteriye bildirilsin mi: kartta / çıkışta sorulur
            r.Links.Add(l);
            _act.Add(ActivityCat.File, $"Harici link eklendi: {LinkPreviewService.Label(l)} → {RecTxt(r)}", r.CustomerId);
        }
        await _db.SaveChangesAsync();
        var warn = remote && l.Name == null ? " Dosyanın adı alınamadı: Drive’da “bağlantıya sahip olan herkes” olarak paylaşıldığından emin olup aynı linki yeniden ekleyin." : "";
        return Body(r, (exists ? (l.Name == null ? "Bu link zaten ekli." : "Dosyanın adı alındı.") : "Harici link eklendi.") + warn);
    }

    // POST /Orders/LinkDelete?linkId=7
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> LinkDelete(int linkId)
    {
        var l = await _db.OrderLinks.FirstOrDefaultAsync(x => x.Id == linkId);
        if (l == null) return NotFound();
        var r = await LoadForFilesAsync(l.OrderRecordId);
        if (r == null) return NotFound();
        r.Links.Remove(l);
        _db.OrderLinks.Remove(l);
        _act.Add(ActivityCat.File, $"Harici link kaldırıldı: {LinkPreviewService.Label(l)} → {RecTxt(r)}", r.CustomerId);
        await _db.SaveChangesAsync();
        return Body(r, "Harici link kaldırıldı.", del: true);
    }

    // POST /Orders/ShareOn/5 — siparişe özel link oluştur
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ShareOn(int id) => await ShareSet(id, renew: false);

    // POST /Orders/ShareNew/5 — yeni link (eski link çalışmaz olur)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ShareNew(int id) => await ShareSet(id, renew: true);

    private async Task<IActionResult> ShareSet(int id, bool renew)
    {
        var r = await LoadForFilesAsync(id);
        if (r == null) return NotFound();
        if (r.ShareToken != null && !renew) return Body(r);
        r.ShareToken = OrderFileService.NewToken();
        r.ShareCreatedAt = DateTime.UtcNow;
        r.ShareExpiresAt = r.ShareDays is { } d ? r.ShareCreatedAt.Value.AddDays(d) : null;   // yenilenince aynı süre baştan başlar
        r.ShareViews = 0;
        r.ShareLastView = null;
        _act.Add(ActivityCat.Account, (renew ? "Sipariş linki yenilendi (eski link geçersiz)" : "Siparişe özel link oluşturuldu") + " → " + RecTxt(r), r.CustomerId);
        await _db.SaveChangesAsync();
        return Body(r, renew ? "Yeni link oluşturuldu. Eski link artık açılmaz." : "Link oluşturuldu.");
    }

    // POST /Orders/ShareOff/5 — linki kapat
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ShareOff(int id)
    {
        var r = await LoadForFilesAsync(id);
        if (r == null) return NotFound();
        if (r.ShareToken == null) return Body(r);
        r.ShareToken = null;
        r.ShareDays = null;
        r.ShareExpiresAt = null;
        _act.Add(ActivityCat.Account, "Sipariş linki kapatıldı → " + RecTxt(r), r.CustomerId);
        await _db.SaveChangesAsync();
        return Body(r, "Link kapatıldı.");
    }

    // POST /Orders/ShareOpt/5?key=price|download&on=true
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ShareOpt(int id, string key, bool on)
    {
        var r = await LoadForFilesAsync(id);
        if (r == null) return NotFound();
        string txt;
        if (key == "price") { r.SharePrice = on; txt = on ? "Sipariş linkinde fiyat açıldı" : "Sipariş linkinde fiyat kapatıldı"; }
        else if (key == "download") { r.ShareDownload = on; txt = on ? "Sipariş linkinde dosya indirme açıldı" : "Sipariş linkinde dosya indirme kapatıldı"; }
        else return BadRequest();
        _act.Add(ActivityCat.Account, txt + " → " + RecTxt(r), r.CustomerId);
        await _db.SaveChangesAsync();
        return Body(r);
    }

    // POST /Orders/ShareLife/5 (days=0: süresiz, 1/3/7/30: şu andan itibaren gün) — link adresi değişmez
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ShareLife(int id, int days)
    {
        if (days != 0 && !OrderFileService.ShareDayOptions.Contains(days)) return BadRequest();
        var r = await LoadForFilesAsync(id);
        if (r == null) return NotFound();
        if (r.ShareToken == null) return Body(r, "Link kapalı. Önce link oluşturun.", true);
        r.ShareDays = days == 0 ? null : days;
        r.ShareExpiresAt = days == 0 ? null : DateTime.UtcNow.AddDays(days);
        var txt = days == 0 ? "süresiz" : days + " gün";
        _act.Add(ActivityCat.Account, $"Sipariş linkinin süresi ayarlandı: {txt} → {RecTxt(r)}", r.CustomerId);
        await _db.SaveChangesAsync();
        return Body(r, days == 0 ? "Link süresiz yapıldı." : $"Link {txt} geçerli olacak.");
    }

    // POST /Orders/ShareWa/5 — WhatsApp ile paylaşıldı kaydı (pencereyi tarayıcı açar)
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ShareWa(int id)
    {
        var r = await LoadForFilesAsync(id);
        if (r == null) return NotFound();
        await _act.LogAsync(ActivityCat.Account, "Sipariş linki WhatsApp ile paylaşıldı → " + RecTxt(r), r.CustomerId);
        return Ok();
    }

    /// <summary>Müşteri Erişimi → yeni dosya bildirimi açık ve müşteriye (e-posta ya da WhatsApp ile) gönderilebilir durumda mı?</summary>
    private bool CanNotify(Customer c) => c.PortalNotifyFiles && NotifyBlock(c) == null;

    private bool CanMail(Customer c) => _mail.IsConfigured && !string.IsNullOrWhiteSpace(c.Email);
    private static bool CanWa(Customer c) => Fmt.WaNumber(c.Phone) != "";

    /// <summary>Harici link müşteri sayfasında yalnız indirme izniyle açılır; izin yoksa link bildirilmez.</summary>
    private bool CanNotifyLinks(Customer c) => CanNotify(c) && c.PortalDownload;

    /// <summary>Bildirim seçeneği açık olduğu hâlde bildirim gönderilemiyorsa nedenleri (kartta yazılır); engel yoksa ya da bildirim kapalıysa boş.</summary>
    private string? NotifyBlock(Customer c, bool hasLinks = false)
    {
        if (!c.PortalNotifyFiles) return null;
        var why = new List<string>();
        if (!c.PortalEnabled) why.Add("programa girişi kapalı");
        if (!c.PortalDownload && !c.PortalFiles) why.Add("dosyaları indirme ve önizleme izni kapalı");
        if (!CanMail(c) && !CanWa(c))
            why.Add(string.IsNullOrWhiteSpace(c.Email) ? "e-posta adresi ve geçerli telefonu yok" : "geçerli telefonu yok, programın e-posta gönderim ayarları da yapılmamış");
        var txt = why.Count > 0 ? "Bu müşteriye yeni dosya bildirimi gönderilemiyor: " + string.Join(", ", why) + ". Müşteri Erişimi kartından düzeltebilirsiniz." : null;
        if (txt == null && hasLinks && !c.PortalDownload) txt = "Bu müşteriye harici linkler bildirilemiyor: dosyaları indirme izni kapalı. Müşteri Erişimi kartından düzeltebilirsiniz.";
        return txt;
    }

    private List<OrderFile> PendingFiles(OrderRecord r) =>
        CanNotify(r.Customer!) ? r.Files.Where(f => f.NotifyPending).OrderBy(f => f.CreatedAt).ThenBy(f => f.Id).ToList() : new();

    private List<OrderLink> PendingLinks(OrderRecord r) =>
        CanNotifyLinks(r.Customer!) ? r.Links.Where(l => l.NotifyPending).OrderBy(l => l.Id).ToList() : new();

    // POST /Orders/FilesNotify/5 — bekleyen dosya ve linkleri müşteriye tek e-postayla bildirir; gönderilemezse beklemede kalırlar
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> FilesNotify(int id)
    {
        var r = await LoadForFilesAsync(id);
        if (r == null) return NotFound();
        var pending = PendingFiles(r);
        var links = PendingLinks(r);
        if (pending.Count + links.Count == 0) return Body(r, "Bildirilecek dosya ya da link yok.");
        if (!CanMail(r.Customer!) || !await SendFilesMailAsync(r.Customer!, r, pending, links))
            return Body(r, "Müşteriye e-posta bildirimi gönderilemedi. Tekrar deneyebilirsiniz.", true);
        foreach (var f in pending) f.NotifyPending = false;
        foreach (var l in links) l.NotifyPending = false;
        _act.Add(ActivityCat.File, $"Yeni dosya bildirimi e-postayla gönderildi ({RecTxt(r)})", r.CustomerId);
        await _db.SaveChangesAsync();
        return Body(r, $"Müşteriye e-posta bildirimi gönderildi ({r.Customer!.Email}).");
    }

    /// <summary>Bekleyen dosya ve linkleri haber veren hazır WhatsApp mesajının adresi; telefon ya da bekleyen yoksa boş.
    /// E-postadaki gibi dosya / link adresi değil adı ve giriş adresi yazılır. Mesajı gönderen kullanıcıdır.</summary>
    private string? NotifyWaUrl(OrderRecord r)
    {
        var names = PendingFiles(r).Select(f => f.FileName).Concat(PendingLinks(r).Select(l => LinkPreviewService.Label(l) + " (link)")).ToList();
        if (names.Count == 0 || !CanWa(r.Customer!)) return null;
        const int max = 15;   // adres çok uzamasın
        var what = RecTxt(r);
        var (nf, nl) = (PendingFiles(r).Count, PendingLinks(r).Count);
        var kind = nl == 0 ? "dosya" : nf == 0 ? "link" : "dosya ve link";
        var text = $"Merhaba {r.Customer!.Name},\nSiparişinize{(what != "" ? " (" + what + ")" : "")} yeni {kind} eklendi:\n"
            + string.Join("\n", names.Take(max).Select(n => "• " + n)) + (names.Count > max ? $"\n… ve {names.Count - max} tane daha" : "")
            + $"\n\nMüşteri sayfanızdan ulaşabilirsiniz: {Request.Scheme}://{Request.Host}{Url.Action("Login", "Account")}";
        return $"https://wa.me/{Fmt.WaNumber(r.Customer.Phone)}?text={Uri.EscapeDataString(text)}";
    }

    // POST /Orders/FilesNotifyWa/5 — kullanıcı WhatsApp mesajını gönderdiğini onayladı: bekleyenler bildirildi sayılır
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> FilesNotifyWa(int id)
    {
        var r = await LoadForFilesAsync(id);
        if (r == null) return NotFound();
        foreach (var f in PendingFiles(r)) f.NotifyPending = false;
        foreach (var l in PendingLinks(r)) l.NotifyPending = false;
        _act.Add(ActivityCat.File, $"Yeni dosya bildirimi WhatsApp ile gönderildi ({RecTxt(r)})", r.CustomerId);
        await _db.SaveChangesAsync();
        return Body(r, "Müşteriye WhatsApp ile bildirildi.");
    }

    // POST /Orders/FilesNotifySkip/5 — bekleyen dosya ve linkler bildirilmeyecek
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> FilesNotifySkip(int id)
    {
        var r = await LoadForFilesAsync(id);
        if (r == null) return NotFound();
        foreach (var f in r.Files) f.NotifyPending = false;
        foreach (var l in r.Links) l.NotifyPending = false;
        await _db.SaveChangesAsync();
        return Body(r, "Müşteriye bildirim gönderilmedi.");
    }

    /// <summary>Yeni dosya bildirimi e-postası (dosya ya da linkin kendisi değil, adı ve giriş adresi gider; indirme yetkisi portalda denetlenir).
    /// Gönderildiyse doğru döner.</summary>
    private async Task<bool> SendFilesMailAsync(Customer c, OrderRecord r, IList<OrderFile> added, IList<OrderLink> links)
    {
        var st = await _settings.GetAsync();
        var shop = string.IsNullOrWhiteSpace(st.ShopName) ? "Müşteri Takip" : st.ShopName!;
        var url = $"{Request.Scheme}://{Request.Host}{Url.Action("Login", "Account")}";
        string H(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
        var what = RecTxt(r);
        var names = string.Concat(added.Select(a => $"<li>{H(a.FileName)} <span style=\"color:#777\">({H(OrderFileService.FmtSize(a.Size))})</span></li>"))
            + string.Concat(links.Select(l => $"<li>{H(LinkPreviewService.Label(l))} <span style=\"color:#777\">(link)</span></li>"));
        var n = added.Count + links.Count;
        var kind = links.Count == 0 ? "dosya" : added.Count == 0 ? "link" : "dosya ve link";
        var html =
            "<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:15px;color:#222\">" +
            $"<p>Merhaba {H(c.Name)},</p>" +
            $"<p>Siparişinize {(n == 1 ? "yeni bir " + kind : added.Count > 0 && links.Count > 0 ? "yeni dosya ve linkler" : n + " yeni " + kind)} eklendi{(what != "" ? ": <b>" + H(what) + "</b>" : ".")}</p>" +
            $"<ul style=\"padding-left:20px\">{names}</ul>" +
            $"<p>{(links.Count == 0 ? "Dosyalara" : added.Count == 0 ? "Linklere" : "Dosyalara ve linklere")} müşteri sayfanızdan ulaşabilirsiniz: <a href=\"{H(url)}\">{H(url)}</a></p>" +
            $"<p>İyi günler dileriz.<br>{H(shop)}</p></div>";
        try
        {
            await _mail.SendAsync(c.Email!.Trim(), $"{shop} · Siparişinize yeni {kind} eklendi", html, shop);
            return true;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Yeni dosya bildirimi gönderilemedi (müşteri {CustomerId})", c.Id);
            return false;
        }
    }
}
