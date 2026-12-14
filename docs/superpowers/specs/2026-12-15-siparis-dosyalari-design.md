# Sipariş dosyaları, 3B önizleme ve siparişe özel link — tasarım

Tarih: 2026-12-15

## Amaç

Bugün her siparişte tek bir harici indirme linki (`OrderRecord.DownloadUrl`: Drive, WeTransfer…) tutuluyor; link sipariş
düzenleme formuna yazılıyor, müşteri portalda ".STL Dosyasını İndir" ile bu linke yönlendiriliyor. Bunun yerine:

- Dosyalar programın kendisine yüklenir (bir siparişe birden fazla dosya).
- Yönetim tablodaki ✎ düğmesinin yanındaki 📎 düğmesiyle açılan "Sipariş dosyaları ve paylaşım" kartından yapılır
  (kullanıcının gönderdiği ekran görüntüsü ve `Müşteri Takip - Müşteri Erişimi.html` tasarımı örnek alınır).
- STL ve OBJ dosyaları tarayıcıda 3B önizlenir (yönetici ve müşteri).
- İsteğe bağlı siparişe özel, şifresiz link.

Tasarım dosyasındaki KVKK metni ve iki adımlı doğrulama bu işin **dışında**.

## Hedefler / hedef dışı

- Hedef: mevcut yetkiler (indirme, e-posta, önizleme), bakiye limiti kilidi ve hareket kayıtları yeni dosyalarla aynen çalışsın.
- Hedef: sayfa yenilenmeden çalışsın (yükleme, silme, link işlemleri fetch ile; kart ve satırdaki 📎 rozeti yerinde tazelenir).
- Hedef dışı: KVKK, 2FA, dosya sürümleme, klasörler, sürükle-bırak dışında yeni yükleme yolları.
- Anti-hedef: dosyalar herkese açık bir adresten (wwwroot) erişilebilir olmamalı; bakiye limiti özel link ya da e-posta
  yoluyla delinmemeli.

## Yaklaşım

Seçilen: **dosyalar sunucu diskinde, `App_Data/SiparisDosyalari/{siparişId}/` altında; erişim yalnız yetki denetleyen
controller üzerinden.** Veritabanında yeni `OrderFiles` tablosu (dosya bilgisi), `OrderRecords`'a paylaşım sütunları.

Elenenler:
- Dosyaları veritabanında (varbinary) tutmak: 20+ MB STL'lerle veritabanı ve yedek şişer, SQL Server Express 10 GB sınırı.
- Dosyaları `wwwroot/uploads` altına koymak (model fotoları gibi): adresi bilen herkes yetki/limit denetimi olmadan indirir.
- Hazır 3B kütüphanesi (three.js): tasarım dosyasındaki bağımlılıksız WebGL görüntüleyici yeterli ve projede CDN/npm yok.

## Veri

`OrderFile` (yeni tablo `OrderFiles`, `Program.cs`'teki elle şema bloğuna `IF OBJECT_ID(...) IS NULL CREATE TABLE` eklenir):
- `Id`, `OrderRecordId` (FK), `FileName` (özgün ad, 260), `StoredName` (diskteki ad: guid + uzantı), `Size` (bigint),
  `Is3D` (uzantıdan), `CreatedAt` (UTC), `CustomerSeenAt` (UTC, müşteri ilk indirdiğinde / önizlediğinde dolar → "Yeni" rozeti kalkar).

`OrderRecord`'a:
- `ShareToken` (nvarchar(32), null = link kapalı; benzersiz indeks, null hariç), `ShareCreatedAt`, `SharePrice` (bit, varsayılan 0),
  `ShareDownload` (bit, varsayılan 1), `ShareViews` (int), `ShareLastView`.

`DownloadUrl` **kalır** (eski veriler bozulmasın): sipariş formundan kaldırılır, 📎 kartında "Harici link (isteğe bağlı)"
satırı olarak düzenlenir; portalda dosyaların yanında "Harici link" düğmesi olarak çıkar (bugünkü davranış).

3B uzantıları: stl, obj, 3mf, step, stp, ply, glb, gltf, 3dm, fbx, iges, igs, dae, blend, amf, x3d, wrl, skp.
Önizlenebilen: stl, obj. Dosya başına sınır: 200 MB (Kestrel/Form sınırı zaten 512 MB). Engellenen uzantılar: exe, bat, cmd,
js, msi, ps1, vbs, scr, html, htm, svg (sunucudan ham servis edilmesin diye; indirme her zaman `attachment`).

## Yönetici tarafı

- `Customers/Details.cshtml`: her sipariş satırında `.row-actions` içine ✎'den önce 📎 düğmesi; dosya sayısı rozeti,
  3B varsa mor vurgu, özel link açıksa 🔗 işareti. Satırdaki eski `dl-info` (↓) simgesi kalkar.
- 📎 → `Orders/Files/{id}` kartı (mevcut `data-modal` sistemiyle açılır). İçerik ekrandaki gibi:
  açıklama, dosya listesi (3B etiketi · ad · boyut · 👁 Önizle · İndir · Sil), "+ Dosya ekle" (çoklu seçim + karta
  sürükle-bırak, yükleme ilerleme çubuğu), harici link satırı, ayırıcı, "🔗 Siparişe özel link" bölümü.
- Uç noktalar (OrdersController, yönetici): `Files` (GET kart), `FileUpload` (POST multipart, çoklu), `FileDelete`,
  `FileGet` (indir; `?inline=1` önizleme için ham veri), `ShareOn`, `ShareNew`, `ShareOff`, `ShareOpt`, `ExternalLink`.
  Hepsi JSON döner; kart ve satır rozeti yerinde güncellenir.
- Silme: onay sorulur; dosya diskten hemen silinir (dosya çöp kutusuna girmez). Sipariş çöp kutusuna atılınca dosyalar
  kalır, çöp kutusundan kalıcı silinince (`TrashService.PurgeAsync`) klasörü de silinir.
- Yükleme sonrası e-posta bildirimi: bugünkü `NotifyFileAsync` yüklemeye taşınır (bir yüklemede tek e-posta, dosya adlarıyla).
- Hareket kayıtları: yükleme, silme, link oluşturma/yenileme/kapatma, seçenek değişiklikleri (`ActivityCat.File` / `Account`).

## 3B önizleme

- `wwwroot/js/viewer3d.js`: tasarım dosyasındaki STL (ikili + ASCII) / OBJ ayrıştırıcı ve WebGL görüntüleyici programın
  diline uyarlanır: sürükle-döndür, tekerlek/iki parmak yakınlaştırma, renk seçimi, ölçü (en × boy × yükseklik), "Başa dön".
- Hem yönetici kartında hem portalda hem özel link sayfasında aynı dosya kullanılır. Dosya ilgili uç noktadan `fetch` ile alınır.
- WebGL yoksa / dosya okunamazsa: "İndirip kendi programınızda açabilirsiniz."

## Müşteri portalı

- "İndirme Linki" sütunu "Dosyalar" olur: her dosya için düğme (3B etiketi + ad, yeni ise "Yeni"), STL/OBJ için 👁 Önizle.
- Uç noktalar (PortalController): `File/{fileId}` (indir), `FilePreview/{fileId}` (önizleme verisi). Siparişin müşteriye ait
  olduğu, yetkiler ve bakiye limiti her çağrıda denetlenir; engellenen deneme kırmızı hareket kaydı olur (bugünkü gibi).
- Yetkiler (mevcut üç seçenek, etiketler değişmez):
  - `PortalDownload` "Dosyaları indirebilsin" → indirme düğmeleri.
  - `PortalFiles` "3B dosyaları tarayıcıda önizleyebilsin" → 👁 Önizle. (Etiket zaten böyle; anlamı buna eşitlenir.
    Bugün sütunun görünmesini de yönetiyordu; artık sütun her zaman görünür, iki izin de kapalıysa yalnız "N dosya" yazar.)
  - `PortalMail` → e-postayla gönderme (aşağıda).
- Bakiye limiti aşıldıysa indirme kapalı (🔒), önizleme açık kalır (dosya müşteriye geçmez, yalnız ekranda görür).
  _Bu benim kararım: istenirse önizleme de kilitlenir._
- "Yeni" rozeti: müşterinin henüz indirmediği / önizlemediği dosyalarda.
- Yönetici önizlemesi (`Access/Preview`): bugünkü gibi; indirme/önizleme kayıt yazmaz, `CustomerSeenAt` değişmez.

## E-postayla gönderme ("Seçilenleri Gönder")

Dosyalar artık giriş gerektirdiği için e-postaya düz dosya adresi konamaz. **Karar (kullanıcı, A seçeneği):** e-postada
her dosya için **7 gün geçerli kişisel indirme linki** olur: `/s/f/{fileId}?e={son geçerlilik}&k={HMAC imza}`.
İmza sunucudaki gizli anahtarla (ASP.NET Data Protection) üretilir; tıklandığı anda süre, siparişin silinmemiş olması ve
müşterinin bakiye limiti yeniden denetlenir. Kalıcı / herkese açık sayfa oluşmaz. İndirme hareket kaydına
"e-postadaki linkten" diye yazılır. Gönderim sınırları (dakikada 1, saatte 10) aynen kalır.

## Siparişe özel link

- Adres: `/s/{token}` — yeni `ShareController` (`[AllowAnonymous]`; `StaffOnlyConvention` bu controller'ı atlar).
  Token: 16 rastgele bayt, base64url (22 karakter).
- Sayfa `_PortalLayout` görünümünde: model fotosu, müşteri adı, sipariş kodu, tarih, tür, (izinliyse) fiyat, dosyalar
  (indir + önizle). Bakiye, ödemeler, diğer siparişler yok.
- Denetimler: link kapalı/yenilenmişse "Bu link geçersiz" (kırmızı hareket kaydı). Müşterinin bakiye limiti aşıldıysa
  linkte de indirme kapalı. Sipariş çöp kutusundaysa geçersiz. Müşterinin portal girişi kapalı olsa da link çalışır
  (portal hesabı olmayana göndermek için var).
- Kartta: link kutusu + Kopyala + WhatsApp (müşteri telefonuna hazır mesaj), "Linkte fiyat görünsün",
  "Dosyalar indirilebilsin", açılma sayısı/son açılma, "Yeni link", "Linki kapat".
- Görüntülenme sayacı ve hareket kaydı aynı ziyaretçi için 10 dakikada bir (portaldaki `LogViewAsync` gibi).
- Not: uygulama yerelde çalıştığı sürece link yalnız bu bilgisayarda/ağda açılır; sunucuya taşınınca dışarıdan çalışır.
  Link adresi isteğin geldiği adresten (`Request.Scheme/Host`) üretilir.

## Yedekleme ve taşıma

- JSON yedeğe dosya **bilgileri** ve paylaşım alanları yazılır, dosya içerikleri yazılmaz (yedek 100'lerce MB olmasın).
  `App_Data/SiparisDosyalari` klasörü sunucuya taşımada ve elle yedeklemede ayrıca kopyalanmalı; Ayarlar → Yedekleme
  sayfasına bu klasörün yeri ve toplam boyutu bilgi olarak yazılır. _Benim kararım._
- Yedekten geri yüklemede dosyası diskte bulunmayan kayıtlar listede "dosya bulunamadı" diye görünür, silinebilir.

## Kurucuya bırakılanlar

CSS ayrıntıları (mevcut `site.css` değişkenleri ve kayar tik bileşeniyle), yükleme ilerleme çubuğunun görünümü,
viewer kodunun dosya içi düzeni.
