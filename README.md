# Müşteri Takip — ASP.NET Core MVC + Entity Framework Core

Bu proje, tarayıcıda çalışan **Müşteri Takip** HTML uygulamasının .NET (MVC) sürümüdür.
Veriler artık tarayıcının hafızasında değil, **Entity Framework Core** ile yönetilen bir veritabanında tutulur.

## Gereksinimler
- **.NET 10 SDK** (https://dotnet.microsoft.com/download)
- Visual Studio 2026 / VS Code / Rider (isteğe bağlı)

> .NET 8 veya 9 kullanıyorsanız: `MusteriTakip.csproj` içinde `net10.0` yerine `net8.0` / `net9.0` yazın,
> EF Core paketlerinin sürümünü de `8.0.x` / `9.0.x` yapın.

## Çalıştırma
```bash
cd "MusteriTakip"
dotnet restore
dotnet run
```
Tarayıcıda `https://localhost:7180` açılır.

**İlk giriş:** kullanıcı adı `admin`, şifre `admin123` (Admin Paneli → Güvenlik → Şifre Değiştir).
Giriş ekranındaki "Hesap oluştur" ile yeni kullanıcı da açabilirsiniz.

Visual Studio ile: `MusteriTakip.sln` dosyasını açıp **F5**'e basın.

## Veritabanı
`appsettings.json`:
```json
"DatabaseProvider": "Sqlite",              // ya da "SqlServer"
"ConnectionStrings": {
  "Sqlite":    "Data Source=musteritakip.db",
  "SqlServer": "Server=(localdb)\\MSSQLLocalDB;Database=MusteriTakip;Trusted_Connection=True;TrustServerCertificate=True"
}
```
- **SQLite (varsayılan):** kurulum gerekmez; proje klasöründe `musteritakip.db` dosyası oluşur.
- **SQL Server / LocalDB:** `DatabaseProvider` değerini `SqlServer` yapın.

Uygulama ilk açılışta veritabanını modelden oluşturur (`EnsureCreated`) ve başlangıç verilerini (seed) yazar.

### Migration ile çalışmak isterseniz
```bash
dotnet tool install --global dotnet-ef
dotnet ef migrations add Ilk
dotnet ef database update
```
Migration eklendikten sonra uygulama açılışta `Migrate()` kullanır. (Daha önce `EnsureCreated` ile
oluşmuş bir veritabanı varsa önce onu silin: `musteritakip.db`.)

### Başlangıç verileri (Data/SeedData.cs)
- Kullanıcı: `admin` / `admin123`
- Ayarlar: mum 1,50 $/gr · gümüş 1,20 $/gr · altın işçilik 2,50 $/gr · filigran "ARTE DESIGN"
- Gider etiketleri: Kira, Fatura, Malzeme, Kargo, Personel
- 4 örnek müşteri, 7 sipariş/borç (Altın ve Kalıp, masraflı), 6 ödeme (dolar, TL, has, hurda), 6 gider

Örnek veriler olmadan başlamak için `SeedData.cs` içinde müşteri/sipariş/ödeme/gider bloklarını silin
ve veritabanı dosyasını silip uygulamayı yeniden çalıştırın.

## Veritabanı modeli
| Tablo | Açıklama |
|---|---|
| `Users` | Kullanıcılar (şifreler PasswordHasher ile şifrelenir) |
| `Customers` | Müşteri: ad, telefon, e-posta, 2-3 harfli kod, profil resmi, not |
| `ModelCounters` | Yıllı model kodlarının sayacı: müşteri + yıl başına verilen son sıra no |
| `OrderRecords` | Sipariş ya da eski borç: model kodu (KY-0001, 2027'den itibaren KY-27001), tür (Altın/Kalıp), mum/gümüş/altın gr ve $, milyem, altın çıkış, çizim, fiyat, not, resim, kayıt anındaki fiyatlar |
| `OrderExpenses` | Siparişin masraf satırları (cila, kaplama, taş mıhlama…) |
| `Payments` | Ödeme: tür (Altın/Kalıp), ödeme türü (has gr / hurda / dolar / TL), kur, altın fiyatı, hurda gr × milyem, altın borcuna sayılan kısım |
| `Expenses` | Gider (₺) ve dolar kuru |
| `ExpenseTags` | Gider etiketleri |
| `Settings` | Mum/gümüş/altın fiyatları, işyeri adı, filigran yazısı |

Silinen müşteri, sipariş, ödeme ve gider **çöp kutusuna** gider (`DeletedAt`), 30 gün sonra kalıcı silinir.
Resimler `wwwroot/uploads` klasörüne kaydedilir; veritabanında yolu tutulur.

## Model kodu
Kod = müşteri kodu + `-` + numara. Numaranın düzenini **siparişin tarihi** belirler (bugünün tarihi ya da yıl sonu devri değil):

| Sipariş tarihi | Örnek | Sayaç |
|---|---|---|
| 2026 ve öncesi | `KY-0024` | Müşteride tek sayaç (`Customers.LastModelNo`), yıl değişince sıfırlanmaz |
| 2027 ve sonrası | `KY-27001` = yılın son iki hanesi + en az üç haneli sıra no | Her müşteride ve her yılda ayrı (`ModelCounters`), her yıl 001'den başlar |

- 999'dan sonra numara uzar: `KY-27999` → `KY-271000`.
- Verilmiş numara, sipariş kalıcı silinse bile otomatik olarak tekrar verilmez. Müşteri birleştirmede büyük olan sayaç geçerli olur.
- 2027 tarihli siparişte kutuya yalnız `5` yazılırsa `27005` olarak tamamlanır. 4 haneli (belirsiz) ya da başka yıla ait numara kabul edilmez.
- Kayıtlı siparişin kodu, tarihi başka yıla alınsa bile kendiliğinden değişmez; elle değiştirilebilir.
- Fotoğraf filigranına basılan kod sunucudan alınır, kaydedilen kodla aynıdır.
- Başlangıç yılı tek yerdedir: `Services/CodeService.cs` → `YearlyFrom`.

## HTML sürümündeki verilerinizi aktarma
1. Tarayıcıdaki Müşteri Takip programında **⬇ Yedek Al**'a basın (`musteri-takip-….json` iner).
2. Bu uygulamada **Admin Paneli → Arşiv ve Yedekleme → ⬆ Yedeği yükle** ile dosyayı seçin.
3. "Mevcut kayıtları sil, yedektekilerle değiştir" işaretliyse örnek verilerin yerine sizin verileriniz gelir.

Müşteriler, siparişler, ödemeler, giderler, gider etiketleri, fiyat ayarları, kullanıcılar ve resimler aktarılır.
Bu uygulamadan alınan yedek de aynı biçimdedir.

## Hesap kuralları (HTML ile aynı)
- **İki ayrı hesap:** dolar (işçilik) hesabı ve altın (gr) hesabı.
- Altın çıkış = altın gr × milyem ÷ 1000 (binde bire aşağı yuvarlanır) → müşterinin altın borcu.
- Siparişte fiyat = mum $ + gümüş $ + altın $ + çizim + masraflar, **bir üst tam dolara** yuvarlanır.
- Altın gr ve milyem girilmişse sipariş "Altın", değilse "Kalıp" olur.
- Has/hurda altın ödemesi altın hesabından düşer; dolar/TL ödemesi dolar hesabından düşer
  ("Bu ödeme altın borcuna sayılsın" işaretliyse altına çevrilir ve altın borcundan düşer).
- Kasadaki Nakit = tahsilat − gider ($). Gider $ = gider ₺ ÷ kur.

## Sayfalar
Ana Sayfa (bu ay özeti, alacaklar, son eklenen kayıtlar) · Yeni Sipariş · Yeni Müşteri · Müşteriler ·
Müşteri sayfası (sipariş geçmişi, hesap hareketleri, WhatsApp özeti, ekstre/PDF) · Kasa (filtre, Excel'e aktar) ·
Giderler · Raporlar (tek dönem seçimi; Özet, Nakit ($), Altın (gr), Kontrol sekmeleri; Excel) · Yıl Sonu Raporu ve yıl sonu devri · Admin Paneli · Çöp Kutusu · Yedekleme.

Canlı dolar / gram altın fiyatları ve fotoğraf filigranı (marka + model kodu) tarayıcıda, HTML sürümündeki gibi çalışır.
