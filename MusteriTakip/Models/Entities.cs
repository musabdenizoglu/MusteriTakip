using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace MusteriTakip.Models;

/// <summary>Çöp kutusuna atılabilen (yumuşak silinen) kayıtlar.</summary>
public interface ISoftDelete
{
    DateTime? DeletedAt { get; set; }
}

/// <summary>Sipariş/ödeme türü: HTML'deki "Altın" / "Kalıp".</summary>
public enum IslemTuru
{
    Altin = 1,
    Kalip = 2
}

/// <summary>Ödeme türü (HTML'deki payType). Hurda, Gram + Method "Hurda altın" olarak tutulur.</summary>
public enum OdemeTuru
{
    Yok = 0,   // Kalıp ödemesi: sadece dolar tutarı
    Gram = 1,  // Has / hurda altın (gr) → altın hesabına
    Usd = 2,   // Dolar ($)
    Tl = 3,    // Türk Lirası (₺) → kur ile dolara çevrilir
    Eur = 4    // Euro (€) → €/$ paritesi ile dolara çevrilir
}

public class AppUser : MusteriTakip.Services.ILoginLock
{
    public int Id { get; set; }

    [Required, MaxLength(60)]
    public string UserName { get; set; } = "";

    [Required, MaxLength(200)]
    public string PasswordHash { get; set; } = "";

    [MaxLength(80)]
    public string? DisplayName { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Üst üste hatalı şifre denemesi sayısı ve kilit bitişi (UTC) — bkz. LoginGuard.</summary>
    public int LoginFails { get; set; }
    public DateTime? LoginLockedUntil { get; set; }
}

public class Customer : ISoftDelete, MusteriTakip.Services.ILoginLock
{
    public int Id { get; set; }

    /// <summary>Ad Soyad (Türkçe kurala göre büyük harf).</summary>
    [Required, MaxLength(120)]
    public string Name { get; set; } = "";

    [MaxLength(40)]
    public string? Phone { get; set; }

    [MaxLength(120)]
    public string? Email { get; set; }

    /// <summary>2-3 harfli müşteri kodu (örn. KY, MRT). Model kodları bundan üretilir: "KY-0001", 2027'den itibaren "KY-27001".</summary>
    [MaxLength(3)]
    public string? Code { get; set; }

    /// <summary>Profil resminin wwwroot altındaki yolu (/uploads/...).</summary>
    [MaxLength(260)]
    public string? ImagePath { get; set; }

    [MaxLength(2000)]
    public string? Note { get; set; }

    /// <summary>HTML sürümünden içe aktarılan kayıtların eski kimliği (c_...).</summary>
    [MaxLength(40)]
    public string? LegacyId { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }

    // ---- Müşteri girişi (portal) ----
    /// <summary>Müşterinin giriş şifresi (karma). Boşsa müşteri ilk girişte kendisi oluşturabilir.</summary>
    [MaxLength(200)]
    public string? PasswordHash { get; set; }
    /// <summary>Yönetici müşteri girişine izin verdi mi?</summary>
    public bool PortalEnabled { get; set; }
    /// <summary>Yetki: sipariş geçmişini görebilir.</summary>
    public bool PortalRecords { get; set; } = true;
    /// <summary>Yetki: sipariş geçmişini sınırlı görür — model ismi / açıklama ve fiyat olmadan.
    /// PortalRecords ile birlikte açık olamaz (yönetici ayarında biri seçilince diğeri kapanır).</summary>
    public bool PortalRecordsBasic { get; set; }
    /// <summary>Sipariş geçmişi (tam ya da sınırlı) görünür mü?</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool PortalOrders => PortalRecords || PortalRecordsBasic;
    /// <summary>Yetki: hesap hareketlerini ve bakiyesini görebilir.</summary>
    public bool PortalMovements { get; set; } = true;
    /// <summary>Yetki: hesap ekstresini yazdırabilir / PDF alabilir.</summary>
    public bool PortalStatement { get; set; } = true;
    /// <summary>Müşteri hesap ekstresini görebilir mi? Bakiye kapalıysa ekstre de kapalıdır (ekstreden kalan borç bulunabilirdi);
    /// PortalStatement kendi değerini korur, bakiye yeniden açılınca geri gelir.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool PortalStatementOn => PortalStatement && PortalBalance;
    public DateTime? PortalLastLogin { get; set; }

    /// <summary>Bakiye limiti ($): kalan dolar borcu bu tutara ulaşınca müşteri sayfasını görür ama dosya indiremez
    /// (indirme düğmesi ve e-postayla link gönderme kapanır). Boşsa sınır yok.</summary>
    [Precision(18, 2)] public decimal? PortalLimitUsd { get; set; }
    /// <summary>Altın bakiye limiti (gr): kalan altın borcu bu miktara ulaşınca indirme kapanır. Boşsa sınır yok.</summary>
    [Precision(18, 3)] public decimal? PortalLimitGold { get; set; }

    /// <summary>Müşterinin giriş için kullanabileceği ayrı kullanıcı adı (isteğe bağlı; ad, telefon, e-posta ile de girer).</summary>
    [MaxLength(60)]
    public string? PortalUserName { get; set; }
    /// <summary>Yetki: tam sipariş geçmişinde fiyatları görür.</summary>
    public bool PortalPrices { get; set; } = true;
    /// <summary>Yetki: altın bilgisini (altın bakiye kutuları, altın hesabı, altın ödemeleri) görür.</summary>
    public bool PortalGold { get; set; } = true;
    /// <summary>Yetki: sipariş dosyalarını (indirme linki) açabilir.</summary>
    public bool PortalDownload { get; set; } = true;
    /// <summary>Yetki: sipariş dosyalarının linklerini e-postasına gönderebilir.</summary>
    public bool PortalMail { get; set; } = true;
    /// <summary>Yetki: bakiye kutularını (Bakiye / Ödenen / Kalan, altın kutuları) görür.</summary>
    public bool PortalBalance { get; set; } = true;
    /// <summary>Model fotosu tıklamayla büyütülmez (sipariş listesi ve ayrıntı penceresi).</summary>
    public bool PortalNoZoom { get; set; }
    /// <summary>Yetki: sipariş dosyalarını (İndirme Linki sütunu) görür. Kapalıysa sütun ve e-postayla gönderme hiç çıkmaz.</summary>
    public bool PortalFiles { get; set; } = true;
    /// <summary>Siparişine yeni indirme linki (dosya) eklenince müşteriye e-posta bildirimi gönderilsin mi diye sorulur.</summary>
    public bool PortalNotifyFiles { get; set; }
    /// <summary>Şifrenin son değiştirildiği an (UTC).</summary>
    public DateTime? PortalPasswordAt { get; set; }

    /// <summary>Üst üste hatalı şifre denemesi sayısı ve kilit bitişi (UTC) — bkz. LoginGuard.</summary>
    public int LoginFails { get; set; }
    public DateTime? LoginLockedUntil { get; set; }

    /// <summary>Eski düzende (tarihi 2026 ve öncesi siparişler) verilen en büyük model numarası (KOD-0012 → 12).
    /// Kayıtlar silinse bile numara buradan devam eder. Yıllı numaralar (KOD-27001) buraya yazılmaz: bkz. ModelCounters.</summary>
    public int? LastModelNo { get; set; }
    /// <summary>Yıllı düzendeki (2027 ve sonrası) model numarası sayaçları: her yıl için bir satır.</summary>
    public List<ModelCounter> ModelCounters { get; set; } = new();

    public List<OrderRecord> Records { get; set; } = new();
    public List<Payment> Payments { get; set; } = new();

    /// <summary>Alanların kopyası (kayıt listeleri aynı nesneler); dönem görünümü için, kaydedilmez.</summary>
    public Customer ShallowCopy() => (Customer)MemberwiseClone();
}

/// <summary>Yıllı model kodlarının sayacı: müşterinin o yıl verilen en büyük sıra numarası (KOD-27012 → Year 2027, LastNo 12).
/// Sipariş silinse, kalıcı silinse ya da arşivlense bile düşmez.</summary>
public class ModelCounter
{
    public int CustomerId { get; set; }
    public int Year { get; set; }
    public int LastNo { get; set; }
}

/// <summary>Sipariş (iş) ya da müşteriye yazılan eski borç / açılış bakiyesi.</summary>
public class OrderRecord : ISoftDelete
{
    public int Id { get; set; }

    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }

    /// <summary>Model kodu: "KY-0001"; tarihi 2027 ve sonrası olanlarda "KY-27001" (açılış bakiyesinde "KY-Eski B.").</summary>
    [MaxLength(24)]
    public string? Code { get; set; }

    [Required, MaxLength(160)]
    public string Model { get; set; } = "";

    public IslemTuru? Kind { get; set; }

    public DateOnly Date { get; set; }

    /// <summary>Fiyat ($) — müşterinin dolar hesabına borç yazılır.</summary>
    [Precision(18, 2)] public decimal? Price { get; set; }

    /// <summary>Sipariş değil, elle eklenen borç (eski borç / açılış bakiyesi).</summary>
    public bool IsDebt { get; set; }
    public bool IsOpening { get; set; }

    [Precision(18, 3)] public decimal? MumGram { get; set; }
    [Precision(18, 2)] public decimal? MumIscilik { get; set; }
    [Precision(18, 3)] public decimal? GumusGram { get; set; }
    [Precision(18, 2)] public decimal? GumusUsd { get; set; }
    [Precision(18, 2)] public decimal? AltinGram { get; set; }
    /// <summary>Gerçek milyem (ürünün gerçek ayarı). İşletmenin iç bilgisi: müşteriye gösterilmez.</summary>
    [Precision(18, 0)] public decimal? AltinMilyem { get; set; }
    /// <summary>Satış milyemi: müşteriye yazılan milyem (gerçek milyem + fire payı + işçilik payı). Boşsa gerçek milyem kullanılır.</summary>
    [Precision(18, 0)] public decimal? AltinSatisMilyem { get; set; }
    /// <summary>İşçilik payı (milyem): satış milyeminin içindeki, işletmenin kazancı olan kısım. Altın kârı bundan doğar.
    /// İşletmenin iç bilgisi: müşteriye gösterilmez.</summary>
    [Precision(18, 0)] public decimal? AltinIscilikMilyem { get; set; }
    /// <summary>Altın çıkış (gr) = altın gr × satış milyemi / 1000 (aşağı yuvarlanır) — müşterinin altın hesabına borç.</summary>
    [Precision(18, 3)] public decimal? AltinCikis { get; set; }
    [Precision(18, 2)] public decimal? AltinIscilik { get; set; }
    [Precision(18, 2)] public decimal? Cizim { get; set; }

    [MaxLength(2000)]
    public string? Note { get; set; }

    /// <summary>Sipariş düzenlenirken girilen ikinci not (bilgi balonunda ve resim altında ayrıca gösterilir).</summary>
    [MaxLength(2000)]
    public string? EditNote { get; set; }

    /// <summary>Programda görünen fotoğrafın adresi: /foto/{anahtar}; eski fotoğraflarda /uploads/orders/...</summary>
    [MaxLength(260)]
    public string? ImagePath { get; set; }

    /// <summary>Filigranlı kopyanın App_Data/SiparisFotograflari altındaki yolu ("MSB-AD SOYAD/MSB-27013_F.jpg"). Eski fotoğraflarda boş.</summary>
    [MaxLength(260)]
    public string? PhotoFile { get; set; }

    /// <summary>Yüklenen orijinal fotoğrafın aynı klasördeki yolu ("MSB-AD SOYAD/MSB-27013.jpg"). Yalnız yönetici indirebilir.</summary>
    [MaxLength(260)]
    public string? PhotoOriginal { get; set; }

    /// <summary>Harici linkler (Google Drive, Dropbox, WeTransfer…; 📎 kartı). Müşteri ekranlarında dosyaların altında kendi adlarıyla görünür.</summary>
    public List<OrderLink> Links { get; set; } = new();

    /// <summary>Siparişe yüklenen dosyalar (📎 kartı). Diskte App_Data/SiparisDosyalari altında.</summary>
    public List<OrderFile> Files { get; set; } = new();

    // ---- Siparişe özel link (şifresiz, yalnız bu sipariş): /s/{ShareToken} ----
    /// <summary>Link anahtarı; boşsa link kapalı. "Yeni link" ile değişir, eski link çalışmaz olur.</summary>
    [MaxLength(32)]
    public string? ShareToken { get; set; }
    public DateTime? ShareCreatedAt { get; set; }
    /// <summary>Seçilen geçerlilik süresi (gün); boşsa süresiz. "Yeni link" aynı süreyi baştan başlatır.</summary>
    public int? ShareDays { get; set; }
    /// <summary>Linkin biteceği an (UTC); boşsa süresiz.</summary>
    public DateTime? ShareExpiresAt { get; set; }
    /// <summary>Link var ama süresi dolmuş.</summary>
    public bool ShareExpired => ShareToken != null && ShareExpiresAt is { } e && e <= DateTime.UtcNow;
    /// <summary>Linkte fiyat görünsün.</summary>
    public bool SharePrice { get; set; }
    /// <summary>Linkte dosyalar indirilebilsin (önizleme her zaman açık).</summary>
    public bool ShareDownload { get; set; } = true;
    public int ShareViews { get; set; }
    public DateTime? ShareLastView { get; set; }

    // Fiyat ayarlarının kayıt anındaki kopyası (HTML'deki r.calc)
    [Precision(18, 4)] public decimal? SnapMumGrFiyat { get; set; }
    [Precision(18, 4)] public decimal? SnapGumusGrFiyat { get; set; }
    [Precision(18, 4)] public decimal? SnapAltinGrFiyat { get; set; }
    [Precision(18, 4)] public decimal? SnapUsdTry { get; set; }
    [Precision(18, 2)] public decimal? SnapGramAltinTl { get; set; }
    public DateOnly? SnapDate { get; set; }

    /// <summary>Yıl arşivlemede yazılan devir kaydı ise o yıl.</summary>
    public int? ArchDevirYear { get; set; }

    [MaxLength(40)]
    public string? LegacyId { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? EditedAt { get; set; }
    /// <summary>Kasa sıralaması için: düzenlemede "en üste taşı" seçildiği an (yoksa CreatedAt kullanılır).</summary>
    public DateTime? UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }

    public List<OrderExpense> Expenses { get; set; } = new();
}

/// <summary>Siparişe yüklenen dosya. İçerik diskte (StoredName), burada yalnız bilgisi.</summary>
public class OrderFile
{
    public int Id { get; set; }
    public int OrderRecordId { get; set; }
    public OrderRecord? OrderRecord { get; set; }

    /// <summary>Özgün dosya adı (ekranda görünen; 3B dosya model kodlu adıyla iner).</summary>
    [Required, MaxLength(260)]
    public string FileName { get; set; } = "";

    /// <summary>App_Data/SiparisDosyalari altındaki yer: 3B dosyada "MSB-AD SOYAD_3B/MSB-27011_yzk.stl", diğerlerinde sipariş klasöründeki ad (guid + uzantı).</summary>
    [Required, MaxLength(260)]
    public string StoredName { get; set; } = "";

    public long Size { get; set; }

    /// <summary>3B dosya (STL, OBJ, 3MF, STEP…).</summary>
    public bool Is3D { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Müşterinin dosyayı ilk indirdiği / önizlediği an (UTC). Boşsa portalda "Yeni" rozeti.</summary>
    public DateTime? CustomerSeenAt { get; set; }

    /// <summary>Yüklendi ama müşteriye e-postayla bildirilip bildirilmeyeceğine henüz karar verilmedi (📎 kartındaki şerit).</summary>
    public bool NotifyPending { get; set; }
}

/// <summary>Siparişe eklenen harici link; sipariş başına birden fazla olabilir.</summary>
public class OrderLink
{
    public int Id { get; set; }
    public int OrderRecordId { get; set; }
    public OrderRecord? OrderRecord { get; set; }

    /// <summary>Yalnız http / https adresi.</summary>
    [Required, MaxLength(1000)]
    public string Url { get; set; } = "";

    /// <summary>Dosyanın adı. Yalnız linkinde ad yazmayan Google Drive dosyalarında dolar (LinkPreviewService.Label gösterir).</summary>
    [MaxLength(260)]
    public string? Name { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Eklendi ama müşteriye bildirilip bildirilmeyeceğine henüz karar verilmedi (bkz. OrderFile.NotifyPending).</summary>
    public bool NotifyPending { get; set; }
}

/// <summary>Siparişe ait masraf satırı (cila, kaplama, taş mıhlama, dış atölye…).</summary>
public class OrderExpense
{
    public int Id { get; set; }
    public int OrderRecordId { get; set; }
    public OrderRecord? OrderRecord { get; set; }

    [MaxLength(160)]
    public string Description { get; set; } = "";

    [Precision(18, 2)] public decimal Amount { get; set; }
}

public class Payment : ISoftDelete
{
    public int Id { get; set; }

    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }

    public DateOnly Date { get; set; }

    /// <summary>Tutar ($).</summary>
    [Precision(18, 2)] public decimal Amount { get; set; }

    /// <summary>Boş: nakit hesabına işlenen $/₺/€ ödeme (HTML'de etiket "Nakit-$/₺/€").</summary>
    public IslemTuru? Kind { get; set; } = IslemTuru.Altin;

    public OdemeTuru PayType { get; set; } = OdemeTuru.Yok;

    /// <summary>Nakit ya da Hurda altın. (Havale kullanılmıyor; yedekten gelen havale kayıtları Nakit'e çevrilir.)</summary>
    [MaxLength(40)]
    public string Method { get; set; } = "Nakit";

    /// <summary>Has altın (gr) — PayType = Gram ise altın hesabından düşer.</summary>
    [Precision(18, 3)] public decimal? Gram { get; set; }
    /// <summary>Altın fiyatı ($/gr).</summary>
    [Precision(18, 2)] public decimal? GoldPrice { get; set; }
    [Precision(18, 2)] public decimal? Tl { get; set; }
    /// <summary>Dolar kuru (₺).</summary>
    [Precision(18, 4)] public decimal? Rate { get; set; }
    /// <summary>Euro tutarı (€) ve €/$ paritesi — PayType = Eur.</summary>
    [Precision(18, 2)] public decimal? Eur { get; set; }
    [Precision(18, 4)] public decimal? EurRate { get; set; }

    [Precision(18, 2)] public decimal? HurdaGr { get; set; }
    [Precision(18, 0)] public decimal? HurdaMil { get; set; }
    [Precision(18, 3)] public decimal? HurdaHas { get; set; }

    /// <summary>Nakit ödemenin altın borcuna sayılan kısmı (gr) ve kullanılan fiyat ($/gr).</summary>
    [Precision(18, 3)] public decimal? GoldEq { get; set; }
    [Precision(18, 2)] public decimal? GoldEqPrice { get; set; }

    [MaxLength(1000)]
    public string? Note { get; set; }

    public int? ArchDevirYear { get; set; }

    [MaxLength(40)]
    public string? LegacyId { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
}

public class ExpenseTag
{
    public int Id { get; set; }

    [Required, MaxLength(60)]
    public string Name { get; set; } = "";

    public int SortOrder { get; set; }
}

/// <summary>Gider (TL). Dolar karşılığı = Amount ÷ Rate.</summary>
public class Expense : ISoftDelete
{
    public int Id { get; set; }

    public int? ExpenseTagId { get; set; }
    public ExpenseTag? Tag { get; set; }

    /// <summary>Etiket silinse bile eski adı görünsün diye tutulur.</summary>
    [MaxLength(60)]
    public string? TagName { get; set; }

    [MaxLength(160)]
    public string? Name { get; set; }

    [MaxLength(500)]
    public string? Note { get; set; }

    /// <summary>Tutar (₺).</summary>
    [Precision(18, 2)] public decimal Amount { get; set; }

    /// <summary>Dolar kuru (₺).</summary>
    [Precision(18, 4)] public decimal? Rate { get; set; }

    public DateOnly Date { get; set; }

    [MaxLength(40)]
    public string? LegacyId { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
}

/// <summary>Kapatılan yılın Yıl Sonu Raporu, kapanış anındaki haliyle. Devir geri alınırsa silinir.</summary>
public class YearReport
{
    public int Year { get; set; }
    /// <summary>YearEndVm (JSON).</summary>
    [Required]
    public string Json { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>Müşterinin klasörüne kaydedilmiş hesap ekstresi (indirilen ya da gönderilen PDF / JPG). İçerik diskte, burada yalnız bilgisi.</summary>
public class StatementArchive
{
    public int Id { get; set; }
    public int CustomerId { get; set; }

    /// <summary>App_Data/HesapEkstreleri altındaki yol: "MSB-AD SOYAD Hesap Ekstresi/MSB-AD SOYAD-31.12.2026-20.45.pdf".</summary>
    [Required, MaxLength(400)]
    public string File { get; set; } = "";

    /// <summary>Ekstreyle yapılanlar, virgülle: "indir", "whatsapp", "mail" (StatementArchiveService.Labels).</summary>
    [Required(AllowEmptyStrings = true), MaxLength(60)]
    public string Actions { get; set; } = "";

    public long Size { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Hareket kaydı: programa yapılan girişler ve programda yapılan işlemler (Müşteri Yönetimi → Hareket kayıtları).</summary>
public class ActivityLog
{
    public long Id { get; set; }

    /// <summary>İşlemin yapıldığı an (UTC).</summary>
    public DateTime At { get; set; }

    /// <summary>Kim yaptı: "admin" (yönetici), "customer" (müşteri) ya da "system" (giriş yapılmamış / otomatik).</summary>
    [Required, MaxLength(12)]
    public string Who { get; set; } = ActivityWho.System;

    /// <summary>Yönetici ya da müşteri adı; giriş denemelerinde yazılan kullanıcı adı.</summary>
    [MaxLength(120)]
    public string? UserName { get; set; }

    /// <summary>İlgili müşteri (varsa).</summary>
    public int? CustomerId { get; set; }

    /// <summary>Tür: login, view, order, payment, expense, file, account, customer, other.</summary>
    [Required, MaxLength(16)]
    public string Category { get; set; } = ActivityCat.Other;

    [Required, MaxLength(500)]
    public string Text { get; set; } = "";

    /// <summary>Uyarı gerektiren kayıt (hatalı giriş, engellenen indirme…): kırmızı gösterilir.</summary>
    public bool Bad { get; set; }
}

public static class ActivityWho
{
    public const string Admin = "admin";
    public const string Customer = "customer";
    public const string System = "system";
}

public static class ActivityCat
{
    public const string Login = "login";
    public const string View = "view";
    public const string Order = "order";
    public const string Payment = "payment";
    public const string Expense = "expense";
    public const string File = "file";
    public const string Account = "account";
    public const string Customer = "customer";
    public const string Other = "other";

    /// <summary>Süzgeçte ve listede görünen adlar (sırasıyla).</summary>
    public static readonly (string Key, string Label, string Short)[] All =
    {
        (Login, "Girişler / çıkışlar", "Giriş"),
        (View, "Müşteri ekranı", "Müşteri ekranı"),
        (Order, "Siparişler", "Sipariş"),
        (Payment, "Ödemeler", "Ödeme"),
        (Expense, "Giderler", "Gider"),
        (File, "Dosyalar", "Dosya"),
        (Account, "Hesap değişiklikleri", "Hesap"),
        (Customer, "Müşteri bilgileri", "Müşteri"),
        (Other, "Diğer", "Diğer")
    };

    public static string ShortOf(string? key) => All.FirstOrDefault(x => x.Key == key).Short ?? "Diğer";
}

/// <summary>Genel ayarlar (tek satır, Id = 1).</summary>
public class AppSetting
{
    public int Id { get; set; }

    /// <summary>Mum gr fiyatı ($).</summary>
    [Precision(18, 4)] public decimal? MumGrFiyat { get; set; }
    /// <summary>Gümüş gr fiyatı ($).</summary>
    [Precision(18, 4)] public decimal? GumusGrFiyat { get; set; }
    /// <summary>Eski "Altın işçilik ($/gr)" ayarı. Artık kullanılmıyor (Altın $ siparişte elle girilir); sütun veritabanında duruyor.</summary>
    [Precision(18, 4)] public decimal? AltinGrFiyat { get; set; }
    /// <summary>Fire (milyem): satış milyemi = gerçek milyem + fire + işçilik (sipariş formunda otomatik). Kâr değildir.</summary>
    [Precision(18, 0)] public decimal? AltinFirePayi { get; set; }

    /// <summary>Üst başlıkta ve ekstrelerde görünen işyeri adı.</summary>
    [MaxLength(60)]
    public string? ShopName { get; set; }

    /// <summary>Filigranda model kodunun üstüne yazılan marka.</summary>
    [MaxLength(40)]
    public string? WatermarkBrand { get; set; }

    // ---- E-posta yedeği (Ayarlar → Yedekleme). Sunucu tarafında tutulur: tarayıcı kapalıyken de gönderilebilsin ----

    /// <summary>Yedeğin gönderileceği adres.</summary>
    [MaxLength(120)]
    public string? BackupMailTo { get; set; }
    /// <summary>Her gün kendiliğinden gönderilsin mi?</summary>
    public bool BackupMailAuto { get; set; }
    /// <summary>Günlük gönderim saati ("HH:mm", sunucunun yerel saati).</summary>
    [MaxLength(5)]
    public string? BackupMailTime { get; set; }
    /// <summary>Otomatik gönderim açıldığı an (UTC): açılmadan önceki saatler için hemen gönderilmesin.</summary>
    public DateTime? BackupMailSince { get; set; }
    /// <summary>Son başarılı gönderim (UTC).</summary>
    public DateTime? BackupMailOkAt { get; set; }
    /// <summary>Son deneme (UTC) — başarısız denemeden sonra hemen tekrar denenmesin.</summary>
    public DateTime? BackupMailTryAt { get; set; }
    /// <summary>Son denemenin hatası; son deneme başarılıysa boş.</summary>
    [MaxLength(500)]
    public string? BackupMailError { get; set; }

    /// <summary>"Yıl sonu devri" ile kapatılan son yıl. Tablolar varsayılan olarak bu yıldan sonrasını (açık dönem) gösterir;
    /// önceki yıllardan kalan bakiyeler devir satırı olarak hesaplanır. Boşsa hiçbir yıl kapatılmamıştır.</summary>
    public int? ClosedYear { get; set; }
    /// <summary>Son devirden önce kapalı olan yıl ("Devri geri al" buna döner).</summary>
    public int? PrevClosedYear { get; set; }
}
