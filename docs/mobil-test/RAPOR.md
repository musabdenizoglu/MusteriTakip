# Mobil Görünüm Test Raporu

**Tarih:** 20.12.2026 · **Cihazlar:** iPhone 13 (WebKit, 390×664) ve Pixel 7 (Chromium, 412×839), Playwright'ın hazır cihaz tanımlarıyla (ekran, dokunmatik, User-Agent)
**Veri:** Gerçek veritabanının kopyası (`MusteriTakip_MobilTest`, SQL Server). Gerçek veritabanına hiçbir şey yazılmadı.
**Kod:** Hiçbir dosya değiştirilmedi.

---

## Özet

Telefon için ayrı yazılmış 6 sayfa (Ana sayfa, Müşteriler, Müşteri detayı, Kasa, Giderler, Müşteri portalı) **iki cihazda da sorunsuz**:

- Hiçbir sayfada yana taşma yok (`scrollWidth = innerWidth`).
- Bütün pencereler ekrana sığıyor. Kapatma düğmesi her pencerede görünür ve 44×44 px. Kaydet düğmesine kaydırarak ulaşılıyor.
- Mobil sayfalarda 16 px'ten küçük giriş alanı yok (iPhone yakınlaştırma yapmıyor).
- Sipariş, ödeme, gider ve müşteri ekleme / düzenleme / silme (onay kartı ve "Geri al" dahil) çalışıyor, sayfa yenilenmiyor.
- Arama, dönem süzgeci, sıralama ve sekmeler çalışıyor. Tarayıcı konsolunda JavaScript hatası yok.
- "Masaüstü / Mobil sürüme geç" bağlantısı çalışıyor. Tercih 1 yıllık çerezde tutuluyor; başka sayfalarda ve tarayıcı yeniden açılınca hatırlanıyor.

Sorunlar çoğunlukla **mobil sürümü olmayan sayfalarda**:

| Önem | Adet | Başlıca konu |
|---|---|---|
| Kritik | 1 | Hesap ekstresi telefonda 980 px masaüstü genişliğinde, küçülmüş açılıyor (müşteri portalı dahil) |
| Orta | 5 | Raporlar sayfası (grafik çizilmiyor, sekmeler biçimsiz, müşteri adları kesik), Müşteri Yönetimi tablosu, yeni müşteri hatasında sayfanın yenilenmesi |
| Küçük | 9 | 44 px'in altında kalan bazı dokunma alanları, müşteri formunun iki sütunlu kalması, sayfa sonundaki boşluk vb. |

---

## Sorunlar (önem sırasıyla)

### K1 · Kritik — Hesap ekstresi telefonda küçülmüş masaüstü sayfası olarak açılıyor
- **Sayfa:** `Customers/Statement` (yönetici) ve `Portal/Statement` (müşteri: "Hesap ekstresi / PDF")
- **Cihaz:** İkisi de
- **Ne oluyor:** Sayfa 980 px genişliğinde çiziliyor ve ekrana sığsın diye yaklaşık %40'a küçültülüyor. Yazılar okunamayacak kadar küçük, düğmeler ve tarih kutuları parmakla zor seçiliyor. Kullanıcının iki parmakla yakınlaştırması gerekiyor. Müşterinin kendisinin açtığı bir sayfa olduğu için en görünür sorun bu.
- **Ekran görüntüsü:** `ekstre-iphone13.png`, `ekstre-pixel7.png`, `portal-ekstre-iphone13.png`, `portal-ekstre-pixel7.png`
- **Muhtemel sebep:** `Views/Customers/Statement.cshtml` → `Layout = null` (satır 4). `<head>` içinde (satır 17–21) `<meta name="viewport" content="width=device-width, initial-scale=1">` yok. Bu yüzden telefon tarayıcısı varsayılan 980 px masaüstü genişliğini kullanıyor. Ayrıca tarih kutularının yazısı 15.2 px (`.stmt-bar input`); viewport düzelince iPhone'da yakınlaştırmaya yol açacak.

### O1 · Orta — Raporlar: aylık grafik çizilmiyor
- **Sayfa:** Raporlar · **Cihaz:** İkisi de
- **Ne oluyor:** "2026 yılı — aylık özet" kartında çubuklar görünmüyor; yalnızca alt alta ay adları ("Oca, Şub, Mar…") var.
- **Ekran görüntüsü:** `raporlar-pixel7.png`, `raporlar-iphone13.png`
- **Muhtemel sebep:** `Views/Reports/Index.cshtml` satır 44–56'daki `.bars / .bar-col / .bar-stack` sınıflarının **hiçbir CSS dosyasında karşılığı yok**. Bu yüzden grafik masaüstünde de çizilmiyor olabilir (masaüstünde doğrulanmadı).

### O2 · Orta — Raporlar: üstteki sekmeler biçimsiz bağlantı olarak görünüyor
- **Sayfa:** Raporlar · **Cihaz:** İkisi de
- **Ne oluyor:** "Hareketler Giderler Raporlar" altı çizili düz mavi bağlantılar olarak görünüyor. Dokunma alanları 60–72×21 px; seçili sekme ayırt edilmiyor.
- **Ekran görüntüsü:** `raporlar-pixel7.png`
- **Muhtemel sebep:** Raporlar sayfası sekmeleri `<a>` ile yazıyor (`Reports/Index.cshtml` satır 21–25). Stiller ise yalnızca `.seg-tabs button` için tanımlı (`site.css` satır 86–89 ve kurumsal tema satır 3211–3213). Kasa sayfası aynı sekmeleri `<button data-href>` ile kullanıyor (`Shared/_KasaTabs.cshtml`).

### O3 · Orta — Raporlar: "En çok iş yapılan müşteriler" listesinde adlar okunmuyor
- **Sayfa:** Raporlar · **Cihaz:** İkisi de
- **Ne oluyor:** Müşteri adları "ŞE…", "AY…", "ME…" diye kesiliyor; yer, sipariş sayısı ve tutar sütunlarına gidiyor. Satır yüksekliği 39 px.
- **Ekran görüntüsü:** `raporlar-pixel7.png` (alt kısım)
- **Muhtemel sebep:** `site.css` satır 1468: `.top-cust-row { grid-template-columns: 26px minmax(0,1fr) auto auto; }`. Dar ekranda iki `auto` sütun genişliği alıyor, ad sütunu sıfıra yakın kalıyor. Dar ekran için bir kural yok.

### O4 · Orta — Müşteri Yönetimi (Erişim): tablo ekrandan taşıyor, onay kutuları çok küçük
- **Sayfa:** `/Access` · **Cihaz:** İkisi de
- **Ne oluyor:** Hesap tablosu 940 px genişliğinde. Sayfa taşmıyor, tablo kendi içinde yana kayıyor; ama kaydırılabildiğine dair bir ipucu yok ve "Görebildikleri" sütunu ilk bakışta kesik ("Giriş ka…"). Seçim kutuları 20×20 px, "hesabı aç" düğmesi 44×32 px, sekmeler 36 px yüksek.
- **Ekran görüntüsü:** `erisim-pixel7.png`, `erisim-iphone13.png`
- **Muhtemel sebep:** `access.css` satır 69 `#accPage .ac-scroll { overflow-x: auto; }`. Tablo masaüstü düzeninde kalıyor; `mobile.css`'te bu sayfa için kart düzenine geçen bir kural yok. Küçük kutular `input.acc-sel`, `#accSelAll`, `button.ac-go`, `.ac-seg a`.

### O5 · Orta — Yeni müşteri: sunucu hatasında sayfa yenileniyor ve masaüstü iskeletine geçiyor
- **Sayfa:** Müşteriler → "+ Yeni Müşteri" · **Cihaz:** İkisi de
- **Ne oluyor:** Var olan bir adla kaydedince "Bu müşteri zaten kayıtlı." uyarısı pencerede doğru çıkıyor. Ama form normal yolla gönderildiği için sayfa `/Customers/Create` adresine yenileniyor; pencerenin arkası mobil sayfa yerine masaüstü iskeleti oluyor (üst kur çubuğu, genel arama). Bu, "kaydet sonrası sayfa yenilenmesin" ilkesine de aykırı. Pencere kapatılınca nereye dönüldüğü test edilmedi.
- **Ekran görüntüsü:** `musteriler-ayni-ad-sunucu-hata-pixel7.png`
- **Muhtemel sebep:** Müşteri ekleme formu (`Views/Customers/Form.cshtml`, `#newCustModal`) `site.js`'teki `ajaxSave` ile gönderilmiyor. `mountModal` yalnızca `input[data-return-url]` taşıyan formlarda `submit`'i fetch'e çeviriyor (`site.js` satır 1427–1429). Sunucu da hata durumunda `View("Form")` döndürüyor ve `Customers/Form.cshtml`'in mobil sürümü yok.

### K-1 · Küçük — Bazı dokunma alanları 44 px'in altında (mobil sayfalar)
| Öğe | Boyut | Sayfa | Seçici |
|---|---|---|---|
| Ana sayfa kartındaki müşteri adı bağlantısı | ~200×19 px | Ana sayfa | `.mb-card .mb-l2 a.mb-sub.mb-link`. Kartın kendisi de dokunulabilir (sipariş ayrıntısını açar); ince bağlantıyı ıskalayınca yanlış hedef açılıyor. |
| Müşteri başlığındaki telefon / e-posta bağlantısı | ~230×24 px | Müşteri detayı | `.mb-custhead a.mb-sub.mb-link` |
| Müşteri başlığındaki ✎ düğmesi | 37–40×44 px | Müşteri detayı (adı uzun müşteride) | `.mb-custhead > .mb-act.edit`: flex içinde daralıyor; `.mb-acts` içindeki ✎'lerin aksine `flex:none` yok (`mobile-pages.css` satır 175) |
| Müşteri seçme listesinin ▾ düğmesi | 44×40 px | Yeni sipariş penceresi | `#pickCustModal .pc-caret` (`site.css` satır 4150, 32 px + dolgu) |
| "Bu ödeme altın borcuna sayılsın" satırı | ~300×21 px | Ödeme penceresi | `#pmGoldClose .gc-chk` (`site.css` satır 1526, 4320–4322) |

> Not: Kartlardaki "i" (not) düğmesi 26 px görünüyor ama `::after { inset:-9px }` ile dokunma alanı 44 px'e genişletilmiş (`mobile-pages.css` satır 133–136); sorun değil.

### K-2 · Küçük — Mobil sürümü olmayan sayfalarda küçük dokunma alanları
- Üst çubuktaki 🌙 düğmesi 44×40 px (`#modeBtn.mode-btn`, `site.css` satır 1287): tüm masaüstü iskeletli sayfalar.
- Sipariş dosyaları penceresi: harici link kutusu 34 px, yanındaki "Kaydet" 69×32 px (`site.css` satır 4551 `.of-shrow .btn { height:32px }`).
- Erişim kayıtları: süzgeç kutuları 36 px, "Excel'e aktar" ve "Daha eski hareketler" 34 px (`#logFilters select`, `a.ac-btn`).
- Yedekleme: "Mevcut kayıtları sil…" onay satırı 43 px.
- Sipariş düzenleme penceresi: model no kutusu 40–43 px genişliğinde (`#recordNo`).

### K-3 · Küçük — Müşteri formu pencerede iki sütunlu kalıyor
- **Sayfa:** "+ Yeni Müşteri" / ✎ düzenle penceresi · **Cihaz:** İkisi de
- **Ne oluyor:** Alanlar pencerenin yalnızca ~%65'ini kullanıyor, sağda "Profil resmi ekle" sütunu duruyor. Telefonda alanların tam genişlik olması, resmin üstte ya da altta durması daha rahat olur. Ayrıca "Telefon ya da e-postadan birini doldurun" baloncukları bir alt satırdaki "E-posta" etiketinin üstüne biniyor.
- **Ekran görüntüsü:** `musteriler-yeni-pixel7.png`, `musteriler-ayni-ad-hata-pixel7.png`
- **Muhtemel sebep:** `Views/Customers/Form.cshtml` içindeki iki sütunlu düzen (`.profile-upload`, `site.css` satır 318). `mobile.css`'te pencere içi tek sütun kuralı yok.

### K-4 · Küçük — Müşteri kartlarındaki bakiye rozetleri farklı yazı tipinde
- **Sayfa:** Müşteriler (mobil) · **Ne oluyor:** "Borç 78,00 $ · Borç 3,150 gr" serifli bir yazı tipiyle ve rozet zemini olmadan çıkıyor; sayfanın geri kalanıyla uyumsuz.
- **Ekran görüntüsü:** `musteriler-pixel7.png`
- **Muhtemel sebep:** `.cl-bal` rozet stilleri yalnızca masaüstü listesi için tanımlı (`.cust-list li .cl-bal`, `site.css` satır 124–126, 3231). Mobil kartta (`.mb-card .cl-bal`, `mobile-pages.css` satır 164) yalnızca boyut veriliyor; yazı tipi ve renk başka bir kuraldan miras geliyor (kaynağı kesin belirlenmedi).

### K-5 · Küçük — Masaüstü iskeletli sayfaların altında büyük boş alan
- **Sayfa:** Ayarlar, Raporlar, Erişim vb. · **Ne oluyor:** "Masaüstü sürümüne geç" bağlantısının altında ~300–450 px boşluk kalıyor.
- **Ekran görüntüsü:** `ayarlar-pixel7.png`, `erisim-pixel7.png`
- **Muhtemel sebep:** `_Layout` ana kapsayıcısının telefonda alt çubuk için verilen alt boşluğu ile `min-height` birlikte uygulanıyor (`mobile.css`, `.home-content` / `#mainScreen`); kesin kural doğrulanmadı.

### K-6 · Küçük — Masaüstü sürümü seçilince Kasa listesi telefonda sıkışık
- Kullanıcı "Masaüstü sürümüne geç" derse Kasa listesi 935 px genişliğinde, iç içe kaydırma kutusunda kalıyor. Tarih sütunu kesiliyor ("20.12.202…"), son satırın seçim kutusu alt çubuğun altında kalıyor. Kullanıcı bunu bilerek seçtiği için önemi düşük.
- **Ekran görüntüsü:** `gecis-masaustu-kasa-pixel7.png`, `gecis-masaustu-kasa-pixel7-sayfa-sonu.png`
- **Sebep:** `#kasaScroll` / `.hist-row.kasa-row span.hist-date` (76 px'e sabit).

### K-7 · Küçük — Giriş sayfasında görünüm geçiş bağlantısı yok
- `_LoginLayout` tek düzenli olduğu için gerek yok gibi; yalnızca bilgi olarak not edildi.

### K-8 · Küçük (bilgi) — Müşteri portalında sipariş kartına dokununca ayrıntı açılmıyor
- Yönetici sayfalarında karta dokununca ayrıntı penceresi açılıyor; portalda böyle bir pencere yok (masaüstü portalda da yok). Hata değil, tasarım farkı.

### K-9 · Küçük (bilgi) — Dış kur servisi isteği yarıda kesiliyor
- Pixel 7'de sayfa geçişi sırasında `https://finans.truncgil.com/today.json → ERR_ABORTED` görüldü. Sayfa değişince bekleyen istek iptal ediliyor; zararsız.

---

## Sayfa sayfa sonuç

| Sayfa | iPhone 13 | Pixel 7 | Not |
|---|---|---|---|
| Giriş | ✔ | ✔ | Hatalı giriş mesajı görünür |
| Ana sayfa (mobil) | ✔ | ✔ | Arama, sipariş ayrıntısı, yeni sipariş → kayıt çalışıyor · K-1 |
| Müşteriler (mobil) | ✔ | ✔ | Arama, sıralama, yeni müşteri, düzenle · O5, K-3, K-4 |
| Müşteri detayı (mobil) | ✔ | ✔ | Sekmeler, dönem, + Sipariş / Ödeme / Borç, düzenle, sil + geri al · K-1 |
| Kasa (mobil) | ✔ | ✔ | Arama, dönem, ödeme / gider pencereleri |
| Giderler (mobil) | ✔ | ✔ | Ekle → düzenle (üstteki kartta) → sil |
| Müşteri portalı (mobil) | ✔ | ✔ | Resim büyütme, dosya düğmeleri 44 px, sekmeler · K1 (ekstre) |
| Yeni sipariş / Sipariş düzenle / Dosyalar | ✔ | ✔ | Pencere sığıyor · K-2 |
| Ödeme ekle | ✔ | ✔ | K-1 (onay satırı) |
| Hesap ekstresi | ✘ | ✘ | **K1** |
| Raporlar | ✘ | ✘ | **O1, O2, O3** |
| Ayarlar | ✔ | ✔ | Açılır bölümler düzgün · K-5 |
| Çöp kutusu | ✔ | ✔ | Pencere sığıyor |
| Yedekleme | ✔ | ✔ | K-2 |
| Erişim / Erişim kayıtları | ~ | ~ | **O4**, K-2 |
| Sürüm geçişi | ✔ | ✔ | Gidip gelme ve hatırlama çalışıyor |
| Alt sekme çubuğu | ✔ | ✔ | Düğmeler 76–81×52 px |
| Kilit ekranı | — | ✔ | Kart sığıyor, şifre kutusu 16 px, kilit açılıyor |

---

## Düzeltme planı (öneri — uygulanmadı)

Sıra önem ve kolaylığa göre. Hepsi yalnızca görünüm (CSS / Razor) değişikliği; veri ve iş mantığına dokunulmaz.

1. **K1 Ekstre:** `Views/Customers/Statement.cshtml` `<head>`'ine viewport etiketi eklenir. `mobile.css`'e ya da sayfanın kendi `<style>`'ına dar ekran kuralı eklenir: `.stmt-bar` tek sütun, tarih kutuları 16 px, tablo `overflow-x:auto` kapsayıcıda, yazdırma (`@media print`) görünümü aynen korunur. Yönetici ve portal aynı dosyayı kullandığı için tek değişiklik ikisini de düzeltir.
2. **O1 Grafik:** `site.css`'e `.bars` (yatay flex, sabit yükseklik), `.bar-col`, `.bar-stack` (alt hizalı üç çubuk) ve ay etiketi stilleri eklenir. Önce masaüstünde de bozuk olup olmadığına bakılır.
3. **O2 Sekmeler:** Raporlar'daki `<a>`'lar `_KasaTabs` partial'ı ile değiştirilir (`<partial name="_KasaTabs" model="@("panelRaporlar")" />`) ya da `site.css`'teki `.seg-tabs button` kuralları `.seg-tabs a`'yı da kapsayacak şekilde genişletilir.
4. **O3 En çok iş yapılanlar:** `mobile.css`'e dar ekranda `.top-cust-row`'u iki satıra bölen kural eklenir (1. satır: sıra + ad, 2. satır: sipariş/kâr + tutar) ve satır yüksekliği 44 px yapılır.
5. **O5 Yeni müşteri:** Müşteri formu da sipariş formu gibi `site.js`'in `ajaxSave` yoluna alınır (`data-return-url` alanı ya da açık bir `data-ajax` işareti). Sunucu hatası pencerede, sayfa yenilenmeden gösterilir. Gerekirse `CustomersController.Create` hata durumunda `X-Modal` başlığına göre yalnızca pencereyi döndürür.
6. **O4 Erişim:** `access.css`'e dar ekran (≤600 px) kuralı eklenir: tablo satırları kart düzenine geçer (ad + durum + "aç" düğmesi), seçim kutuları 24 px ve etiketle birlikte 44 px dokunma alanı, `.ac-go` ve `.ac-seg a` 44 px yükseklik. Daha kısa yol: tabloyu bırakıp kaydırma kutusunun sağına gölge ile "kaydırılabilir" ipucu vermek.
7. **K-1 / K-2 küçük dokunma alanları:** `mobile.css` ve `mobile-pages.css`'te
   - `.mb-l2 a.mb-link` ve `.mb-custhead a.mb-link`: `display:inline-block; padding:10px 0; margin:-10px 0` (görünüm aynı, dokunma alanı 44 px)
   - `.mb-custhead > .mb-act.edit`: `flex:none`
   - `#pickCustModal .pc-caret`, `#modeBtn`: `min-height/min-width:44px`
   - `#pmGoldClose .gc-chk`, `.of-shrow input/.btn`, `#logFilters select`, `a.ac-btn`: `min-height:44px`
8. **K-3 Müşteri formu:** `mobile.css`'e pencere içi kural eklenir: dar ekranda form ızgarası tek sütun, profil resmi alanı en üstte ortalı.
9. **K-4 Rozetler:** `mobile-pages.css` satır 164'e masaüstündeki rozet görünümü (zemin rengi, yuvarlak köşe, `font-family:inherit`) eklenir.
10. **K-5 Boşluk / K-6 Kasa masaüstü:** Sayfa sonu boşluğunu yaratan kural bulunup alt çubuk yüksekliğine indirilir. K-6 için `.hist-date` genişliği telefonda biraz artırılır (kullanıcı masaüstü sürümü seçtiği için isteğe bağlı).

Her düzeltmeden sonra aynı test betiği (`mobil-test/test.mjs`) iki cihazla yeniden çalıştırılıp ekran görüntüleri karşılaştırılabilir.

---

## Test ortamı ve yöntem

- **Program:** `dotnet run --no-launch-profile --urls http://localhost:5180`, bağlantı dizesi yalnızca bu süreç için `ConnectionStrings__SqlServer` ortam değişkeniyle kopya veritabanına yönlendirildi. `appsettings.json` değişmedi.
- **Kopya veritabanı:** `MusteriTakip_MobilTest`. Gerçek veritabanından `COPY_ONLY` yedekle oluşturuldu (yedek zincirini etkilemez). Yedek dosyası: `C:\Program Files\Microsoft SQL Server\MSSQL17.MSSQLSERVER\MSSQL\Backup\MusteriTakip_mobiltest.bak`.
- **Test kullanıcıları (yalnızca kopyada):** yönetici `mobiltest`, portal girişi `portaltest` (ŞEMSEDDİN KOYTAVİLOĞLU müşterisine bağlandı); şifre seed'deki `admin123` karması. Kopyada otomatik yedek e-postası kapatıldı.
- **Kopyaya yazılan test kayıtları:** "MOBİL TEST PIXEL7 / IPHONE13" müşterileri, siparişleri ve ödemeleri, test giderleri (silindi → çöp kutusunda), ŞEMSEDDİN'e eklenen "MOBIL TEST …" siparişleri. Hepsi kopyada; gerçek veriye dokunulmadı.
- **Araç:** Playwright 1.x, `D:\Müşteri Takip\mobil-test` klasöründe (proje klasörüne paket kurulmadı). Betik: `test.mjs` (ana tur), `ek.mjs` (aynı ad hatası ve kilit ekranı). Ham ölçümler: `results-iphone13.json`, `results-pixel7.json`.
- **Ölçümler:** yatay taşma (`documentElement.scrollWidth > innerWidth`) ve taşan öğeler; 44 px altı dokunma alanları; 16 px altı giriş alanları; kesilen metinler; sayfa başında ve sonunda sabit üst çubuk / alt çubuk altında kalan öğeler; her pencerede kartın boyutu, kapatma düğmesinin görünürlüğü ve tıklanabilirliği, Kaydet düğmesine ulaşılabilirlik; konsol hataları ve başarısız ağ istekleri.
- **Ekran görüntüleri:** Bu klasörde 203 dosya, `sayfa-cihaz.png` biçiminde. Sayfalar tam sayfa; pencereler ekran boyutunda (`…-alt.png`: pencere Kaydet düğmesine kaydırılmış hâli; `…-sayfa-sonu.png`: sayfanın en altı).
  - Not: Tam sayfa görüntülerde alt sekme çubuğu sayfanın ortasında görünebilir. Bu, sabit (fixed) öğelerin tam sayfa çekimdeki bilinen davranışıdır; telefonda çubuk ekranın altında durur.
- **Sınırlar:** Playwright'ın WebKit'i gerçek iOS Safari değildir. Çentik / güvenli alan, sanal klavyenin açılması, gerçek dokunma kaydırması ve yakınlaştırma davranışı ancak gerçek cihazda kesin doğrulanır. Tarih kutularının görünümü (ör. "mm/dd/yyyy") test makinesinin bölge ayarından etkilenir; değerlendirmeye alınmadı.

> ⚠ **Gizlilik:** Ekran görüntüleri kopya veritabanındaki **gerçek müşteri adlarını, telefonlarını ve e-posta adreslerini** içeriyor. Bu klasör depoya gönderilmeden önce düşünülmeli (ör. `.gitignore`'a eklenebilir). `mobil-test/` klasörü de (node_modules ve kayıtlı oturum dosyaları `state-*.json`) şu an git'te izlenmeyen dosya olarak duruyor.
