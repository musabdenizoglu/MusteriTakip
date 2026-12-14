# Sipariş Dosyaları Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Siparişe çoklu dosya yükleme (📎 kartı), STL/OBJ 3B önizleme, portalda dosyalar, imzalı e-posta linkleri ve siparişe özel link.

**Architecture:** Dosyalar `App_Data/SiparisDosyalari/{recordId}/{guid}.{ext}` altında; bilgi `OrderFiles` tablosunda. Tüm erişim
yetki denetleyen controller uçlarından (yönetici: OrdersController, müşteri: PortalController, anonim: ShareController).
Ortak iş kuralları `OrderFileService`'te. Önizleme bağımlılıksız WebGL (`wwwroot/js/viewer3d.js`).

**Tech Stack:** ASP.NET Core MVC (.NET), EF Core + SQL Server (EnsureCreated + `Program.cs` elle şema), Razor, düz JS.

**Spec:** `docs/superpowers/specs/2026-12-15-siparis-dosyalari-design.md`

## Global Constraints

- Arayüz metinleri Türkçe. Sayfa yenilenmez: kart işlemleri fetch + JSON, yerinde tazeleme.
- Uygulamayı kullanıcı F5 ile çalıştırır; doğrulama `dotnet build` + kullanıcının elle denemesi (projede test projesi yok).
- Dosya başına en çok 200 MB. Engelli uzantılar: exe, bat, cmd, com, js, msi, ps1, vbs, scr, html, htm, svg, hta.
- 3B uzantıları: stl obj 3mf step stp ply glb gltf 3dm fbx iges igs dae blend amf x3d wrl skp. Önizlenebilen: stl, obj.
- İndirme yanıtı her zaman `Content-Disposition: attachment` + `application/octet-stream`; önizleme verisi de octet-stream.
- E-posta linki 7 gün geçerli; özel link token'ı 16 rastgele bayt base64url.
- Bakiye limiti (`LedgerService.DownloadLocked`) portal, e-posta linki ve özel linkteki her indirmede denetlenir; önizlemeyi kilitlemez.

## Review Focus

1. Sipariş formu kaydedilince `DownloadUrl` silinmemeli (ApplyAsync artık o alana dokunmaz).
2. Başka müşterinin dosya Id'si portalda / özel linkte istenirse 404 (dosya → sipariş → müşteri zinciri denetlenir).
3. Çöp kutusundaki siparişin dosyaları portal/özel link/e-posta linkinden inmez (query filter + açık denetim).
4. Türkçe karakterli / çok uzun dosya adları: diskte guid adı, indirmede özgün ad (RFC 5987 `filename*`).
5. Diskte bulunmayan dosya (yedekten dönüş): listede "dosya bulunamadı", indirme 404 yerine mesaj; silinebilir.

---

### Task 1: Veri modeli, şema ve OrderFileService

**Files:**
- Modify: `MusteriTakip/Models/Entities.cs` (OrderFile sınıfı; OrderRecord'a `Files` + paylaşım alanları)
- Modify: `MusteriTakip/Data/AppDbContext.cs` (DbSet, ilişki cascade, `ShareToken` benzersiz filtreli indeks)
- Modify: `MusteriTakip/Program.cs` (elle şema: `OrderFiles` tablosu, OrderRecords paylaşım sütunları; servis kaydı)
- Create: `MusteriTakip/Services/OrderFileService.cs`

**Interfaces — Produces:**
- `OrderFile { int Id; int OrderRecordId; OrderRecord? OrderRecord; string FileName(260); string StoredName(80); long Size; bool Is3D; DateTime CreatedAt; DateTime? CustomerSeenAt; }`
- `OrderRecord`: `List<OrderFile> Files`, `string? ShareToken(32)`, `DateTime? ShareCreatedAt`, `bool SharePrice`, `bool ShareDownload = true`, `int ShareViews`, `DateTime? ShareLastView`
- `OrderFileService` (scoped):
  - `static bool Is3D(string name)`, `static bool CanPreview(string name)`, `static string? RejectReason(string name, long size)`
  - `Task<OrderFile> SaveAsync(OrderRecord r, IFormFile f)` (diske yazar, entity döner; SaveChanges çağıran yapar)
  - `string FullPath(OrderFile f)`, `bool Exists(OrderFile f)`, `void Delete(OrderFile f)`, `void DeleteFolder(int recordId)`
  - `IActionResult`-bağımsız: `FileStreamResult? Open(OrderFile f, bool attachment)` (yoksa null)
  - `static string NewToken()`
  - `string MailLink(HttpRequest req, OrderFile f, DateTime expiresUtc)` / `bool VerifyMail(int fileId, long exp, string sig)` (IDataProtectionProvider ile HMAC)
  - `static string FmtSize(long bytes)` ("22,9 MB")
  - `string RootDir` (Ayarlar sayfası için) ve `(int count, long bytes) Stats()`

- [ ] Step 1: Entity + DbContext + Program.cs SQL (`IF OBJECT_ID('OrderFiles') IS NULL CREATE TABLE ...` FK ON DELETE CASCADE, `IX_OrderFiles_OrderRecordId`; `IF COL_LENGTH('OrderRecords','ShareToken') IS NULL ALTER TABLE ... ADD ...` + `CREATE UNIQUE INDEX ... WHERE ShareToken IS NOT NULL` (EXEC ile)).
- [ ] Step 2: OrderFileService.
- [ ] Step 3: `dotnet build` → 0 hata. Commit.

### Task 2: Yönetici — 📎 kartı ve uçları

**Files:**
- Create: `MusteriTakip/Views/Orders/Files.cshtml` (confirm-modal, ekran görüntüsündeki düzen)
- Modify: `MusteriTakip/Controllers/OrdersController.cs`
- Modify: `MusteriTakip/Views/Orders/Form.cshtml` (İndirme linki alanı kalkar)
- Modify: `MusteriTakip/Models/ViewModels/ViewModels.cs` (`OrderFormVm.DownloadUrl` kalkar; `OrderFilesVm`)
- Modify: `MusteriTakip/Views/Customers/Details.cshtml` (row-actions'a 📎, `dl-info` kalkar; kayıtlar `Files` ile yüklenir)
- Modify: controller/servis — Details'in kayıtları nereden yüklüyorsa `.Include(r => r.Files)` (LedgerService.LoadCustomerAsync)
- Create: `MusteriTakip/wwwroot/js/files.js`, CSS → `MusteriTakip/wwwroot/css/site.css` sonuna `/* Sipariş dosyaları */` bölümü

**Uçlar (hepsi `[HttpPost, ValidateAntiForgeryToken]` ve JSON `{ok,msg,html?,badge?}` döner, GET'ler hariç):**
- `GET Files(int id)` → kart. `POST FileUpload(int id, List<IFormFile> files)` (`[RequestSizeLimit(512MB)]`).
- `POST FileDelete(int fileId)`. `GET FileGet(int fileId, bool inline=false)`.
- `POST ExternalLink(int id, string? url)` (`CleanUrl` ile). `POST ShareOn/ShareNew/ShareOff(int id)`, `POST ShareOpt(int id, string key, bool on)` (key: price|download).
- Her başarılı yanıt kartın liste+paylaşım bölümünün yeni HTML'ini (`_FilesBody` partial) ve satır rozeti HTML'ini döner.
- `NotifyFileAsync` → `NotifyFilesAsync(Customer c, OrderRecord r, IList<OrderFile> added)`; Create/Edit'ten çağrılar kalkar, FileUpload'tan çağrılır.
- `ApplyAsync`'ten `r.DownloadUrl = ...` satırı ve ValidateAsync'teki DownloadUrl denetimi kalkar.
- Hareket kayıtları `_act.Add(ActivityCat.File | Account, metin, customerId)`.

- [ ] Step 1: Uçlar + view + JS (çoklu seçim, karta sürükle-bırak, XHR ile ilerleme yüzdesi, Sil onayı, Kopyala, WhatsApp `wa.me/90…`).
- [ ] Step 2: Details satırı 📎 (sayı rozeti, `.has3d`, 🔗), kart kapanınca/işlem sonrası rozet yerinde güncellenir.
- [ ] Step 3: `dotnet build`. Commit.

### Task 3: 3B görüntüleyici

**Files:** Create `MusteriTakip/wwwroot/js/viewer3d.js`; CSS site.css (ve portal sayfası için aynı dosya portal layout'ta yüklü mü kontrol; değilse portal view'da `<link>`).

**Produces:** `window.Viewer3D.open({ url: string, name: string, title?: string })` — kendi tam ekran penceresini kurar, `fetch(url)` → ArrayBuffer → `parseSTL`/`parseOBJ` → WebGL; renk düğmeleri, ölçü (X × Y × Z mm), "Başa dön", sürükle-döndür, tekerlek/pinch zoom, Esc/✕ kapatır. Hata metinleri spec'teki gibi.

- [ ] Step 1: Tasarım dosyasındaki (`Downloads/Müşteri Takip - Müşteri Erişimi.html` ~13203-13336) ayrıştırıcı ve çizimi uyarlayarak yaz.
- [ ] Step 2: Kartta 👁 Önizle → `Viewer3D.open({url: FileGet?inline=1})`. Build, commit.

### Task 4: Portal — dosyalar, yetkiler, imzalı e-posta linkleri

**Files:** `PortalController.cs`, `Views/Portal/Index.cshtml`, `Services/LedgerService.cs` (Include Files), yeni `Controllers/ShareController.cs` içinde e-posta linki ucu (anonim), `Helpers/Auth.cs` (convention ShareController'ı atlar).

- `GET Portal/File(int id)` indir: yetki `PortalDownload`, limit, sahiplik; `CustomerSeenAt` doldur; hareket kaydı (bugünkü metinlerle: "Dosyayı indirdi · {title} · {dosya}").
- `GET Portal/FilePreview(int id)`: yetki `PortalFiles` ve `CanPreview`; limit denetlenmez; `CustomerSeenAt` doldur; kayıt "3B önizledi".
- Yönetici önizlemesi (`ViewData["PreviewId"]`): linkler `Orders/FileGet`'e gider, kayıt yazılmaz.
- Sütun: "Dosyalar"; hücre: her dosya düğmesi (3B etiketi, ad, "Yeni" = CustomerSeenAt null), 👁; iki izin kapalı → "N dosya"; harici link varsa "Harici link" düğmesi (mevcut `Download` ucu).
- `hasLink` = dosya ya da harici link var. SendLinks: kayıtlar `Files.Any() || DownloadUrl`; e-postada her dosya için `MailLink(…, now+7g)` ve harici link.
- `GET /s/f/{fileId}?e=&k=` (ShareController.MailFile): imza+süre, sipariş silinmemiş, `DownloadLocked` → engelse sade hata sayfası + kırmızı kayıt; değilse indir + kayıt "e-postadaki linkten".
- `Download(int id)` (harici link) kalır.

- [ ] Step 1-3: uçlar, view, build, commit.

### Task 5: Siparişe özel link sayfası

**Files:** `Controllers/ShareController.cs` (`[AllowAnonymous]`, route `s/{token}`, `s/{token}/f/{fileId}`, `s/{token}/p/{fileId}`), `Views/Share/Index.cshtml` (`_PortalLayout`), `Helpers/Auth.cs`.

- Geçersiz/kapalı/silinmiş → "Bu link geçersiz" + `Bad` kayıt. Açılış sayacı ve kayıt 10 dk'da bir (IP+token anahtarı).
- İndirme: `ShareDownload` ve `DownloadLocked` denetlenir. Önizleme her zaman (stl/obj).
- [ ] Step 1-2: controller+view, build, commit.

### Task 6: Çöp kutusu, yedek, ayarlar

**Files:** `Services/TrashService.cs` (PurgeAsync: kayıt ve müşteri silmede `DeleteFolder`), `Services/BackupService.cs` (dışa: kayıtta `files:[{name,size,is3d,at,stored}]` + share alanları; içe: OrderFile satırları geri yazılır, disk dosyası yoksa kalır), `Views/Settings/Index.cshtml` yedekleme bölümüne klasör yolu + sayı/boyut bilgisi (`OrderFileService.Stats`).
- [ ] Step 1-2: değişiklikler, build, commit.
