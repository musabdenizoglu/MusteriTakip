using System.ComponentModel.DataAnnotations;
using MusteriTakip.Services;

namespace MusteriTakip.Models.ViewModels;

// ---------------- Giriş ----------------
public class LoginVm
{
    [Required(ErrorMessage = "Kullanıcı adı gerekli.")]
    public string UserName { get; set; } = "";
    [Required(ErrorMessage = "Şifre gerekli.")]
    public string Password { get; set; } = "";
    public string? ReturnUrl { get; set; }
}

/// <summary>Müşterinin ilk girişte ("1234" ile girdikten sonra) kendi şifresini oluşturması.</summary>
public class CustomerSetupVm
{
    /// <summary>Girişte verilen, süreli ve şifreli müşteri kimliği.</summary>
    public string? Token { get; set; }
    /// <summary>Müşterinin girişte yazdığı ad / telefon / e-posta (hata olursa giriş kutusunda kalsın).</summary>
    public string? UserName { get; set; }
    [Required(ErrorMessage = "Şifre gerekli."), MinLength(4, ErrorMessage = "Şifre en az 4 karakter olmalı."), MaxLength(100)]
    public string Password { get; set; } = "";
    [Compare(nameof(Password), ErrorMessage = "Şifreler aynı değil.")]
    public string Password2 { get; set; } = "";
}

// ---------------- Müşteri Yönetimi (Admin Paneli) ----------------

/// <summary>Hesaplar listesindeki bir satır.</summary>
public class AccessRow
{
    public Customer C { get; set; } = null!;
    public decimal RestUsd { get; set; }
    public decimal RestGold { get; set; }
    public bool Locked { get; set; }
}

public class AccessListVm
{
    public List<AccessRow> Rows { get; set; } = new();
    /// <summary>Süzgeç: "" (tümü), on, off, over, never.</summary>
    public string Filter { get; set; } = "";
    public string? Q { get; set; }
    public int Page { get; set; } = 1;
    public int Pages { get; set; } = 1;
    public int Shown { get; set; }
    public int FirstIndex { get; set; }
    public int CountAll { get; set; }
    public int CountOn { get; set; }
    public int CountOff { get; set; }
    public int CountOver { get; set; }
    public int CountNever { get; set; }
    public bool MailReady { get; set; }
    /// <summary>Sayfa açılınca paneli açılacak müşteri.</summary>
    public int? Open { get; set; }
}

/// <summary>Sağdan açılan müşteri hesap paneli.</summary>
public class AccessPanelVm
{
    public Customer C { get; set; } = null!;
    public decimal RestUsd { get; set; }
    public decimal RestGold { get; set; }
    public bool Locked { get; set; }
    public bool MailReady { get; set; }
    public List<ActivityLog> Logs { get; set; } = new();
    public int LogCount { get; set; }
    public string ReturnUrl { get; set; } = "";
    public string? Tab { get; set; }
}

/// <summary>"Müşteri neleri yapabilsin ?" seçenekleri: müşteri kartı ve Müşteri Yönetimi paneli ortak (AccessController.ApplyPerms).</summary>
public interface IPermsVm
{
    /// <summary>Sipariş geçmişi sayfası.</summary>
    bool Records { get; }
    /// <summary>Model adı / açıklama (kapalıysa sipariş geçmişi sınırlı görünür).</summary>
    bool ModelName { get; }
    /// <summary>Model fotosu tıklamayla açılsın (PortalNoZoom'un tersi).</summary>
    bool Zoom { get; }
    bool Prices { get; }
    /// <summary>Nakit ve altın bakiyesi (PortalBalance + PortalGold birlikte).</summary>
    bool Balance { get; }
    /// <summary>Ödemelerim sayfası.</summary>
    bool Movements { get; }
    bool Download { get; }
    /// <summary>"3B dosyaları tarayıcıda önizleyebilsin" → dosyaları görüntüleme (PortalFiles).</summary>
    bool Files { get; }
    bool Mail { get; }
}

/// <summary>Panelden kaydedilen hesap ayarları.</summary>
public class AccessSaveVm : IPermsVm
{
    public bool Enabled { get; set; }
    [MaxLength(60)] public string? UserName { get; set; }
    [MaxLength(120)] public string? Email { get; set; }
    public bool Records { get; set; }
    public bool ModelName { get; set; }
    public bool Zoom { get; set; }
    public bool Prices { get; set; }
    public bool Balance { get; set; }
    public bool Movements { get; set; }
    public bool Download { get; set; }
    public bool Files { get; set; }
    public bool Mail { get; set; }
    public decimal? LimitUsd { get; set; }
    public decimal? LimitGold { get; set; }
    public string? ReturnUrl { get; set; }
}

/// <summary>Müşteri sayfasındaki "Müşteri Erişimi" kartının kaydı.</summary>
public class CustAccessSaveVm : IPermsVm
{
    public bool Enabled { get; set; }
    [MaxLength(60)] public string? UserName { get; set; }
    [MaxLength(100)] public string? NewPassword { get; set; }
    [MaxLength(120)] public string? Email { get; set; }
    public bool NotifyFiles { get; set; }
    /// <summary>Bakiye limitleri (metin: "1500", "1500,50" ya da "1500.50"; boş = sınır yok).</summary>
    [MaxLength(30)] public string? LimitUsd { get; set; }
    [MaxLength(30)] public string? LimitGold { get; set; }
    /// <summary>Sipariş geçmişi sayfası.</summary>
    public bool Records { get; set; }
    /// <summary>Model adı / açıklama (kapalıysa sipariş geçmişi sınırlı görünür).</summary>
    public bool ModelName { get; set; }
    /// <summary>Model fotosu tıklamayla açılsın (PortalNoZoom'un tersi).</summary>
    public bool Zoom { get; set; }
    public bool Prices { get; set; }
    /// <summary>Nakit ve altın bakiyesi (PortalBalance + PortalGold birlikte).</summary>
    public bool Balance { get; set; }
    public bool Movements { get; set; }
    public bool Download { get; set; }
    /// <summary>"3B dosyaları tarayıcıda önizleyebilsin" → dosyaları görüntüleme (PortalFiles).</summary>
    public bool Files { get; set; }
    public bool Mail { get; set; }
}

public class LogItem
{
    public ActivityLog L { get; set; } = null!;
    public string? CustomerName { get; set; }
    public DateTime Local => DateTime.SpecifyKind(L.At, DateTimeKind.Utc).ToLocalTime();
}

public class LogsVm
{
    public List<LogItem> Items { get; set; } = new();
    public int Total { get; set; }
    public int Take { get; set; }
    public string? Q { get; set; }
    /// <summary>Kişi: "" (herkes), "@admin", "@customers", "@system" ya da müşteri kimliği.</summary>
    public string? Who { get; set; }
    public string? Cat { get; set; }
    /// <summary>Dönem: today, 7, 30, month, all, custom.</summary>
    public string Range { get; set; } = "7";
    public string? From { get; set; }
    public string? To { get; set; }
    public List<(int Id, string Name)> People { get; set; } = new();
    public int TodayCount { get; set; }
    public int TodayLogins { get; set; }
    public int TodayDownloads { get; set; }
    public int TodayFails { get; set; }
}

/// <summary>Müşteri girişi ana sayfası (salt okunur).</summary>
public class PortalVm
{
    public Customer Customer { get; set; } = null!;
    public string ShopName { get; set; } = "";
    public Totals Totals { get; set; } = new();
    public List<OrderRecord> Records { get; set; } = new();
    /// <summary>Hesap hareketleri (yönetici müşteri sayfasındaki listeyle aynı).</summary>
    public List<Movement> History { get; set; } = new();
    /// <summary>İşlem türü süzgeci: null / "Altın" / "Kalıp".</summary>
    public string? KindFilter { get; set; }
    public string Tab { get; set; } = "records";
    /// <summary>Bakiye limitine ulaşıldı: sayfa görünür, dosya indirme ve link gönderme kapalı.</summary>
    public bool DownloadLocked { get; set; }
    public PeriodSel Period { get; set; } = PeriodSel.None;
}

public class RegisterVm
{
    [Required(ErrorMessage = "Kullanıcı adı gerekli."), MaxLength(60)]
    public string UserName { get; set; } = "";
    [Required(ErrorMessage = "Şifre gerekli."), MinLength(4, ErrorMessage = "Şifre en az 4 karakter olmalı.")]
    public string Password { get; set; } = "";
    [Compare(nameof(Password), ErrorMessage = "Şifreler aynı değil.")]
    public string Password2 { get; set; } = "";
}

// ---------------- Ana sayfa ----------------
public class MonthStat
{
    public int Jobs { get; set; }
    public decimal Ciro { get; set; }
    public decimal Tahsilat { get; set; }
    public decimal GiderUsd { get; set; }
}

public class DashboardVm
{
    public string MonthTitle { get; set; } = "";
    public MonthStat This { get; set; } = new();
    public MonthStat Prev { get; set; } = new();
    public MonthStat Today { get; set; } = new();
    /// <summary>Tüm zamanlar toplamı (ana sayfa Ciro / Gider / Tahsilat kartları — Kasa sayfasıyla aynı).</summary>
    public MonthStat All { get; set; } = new();
    public decimal KasaBakiye { get; set; }
    public decimal TotalRest { get; set; }
    public decimal TotalGoldRest { get; set; }
    public int CustomerCount { get; set; }
    public int DebtorCount { get; set; }
    public List<(Customer c, decimal rest)> TopDebtors { get; set; } = new();
    public List<Movement> Timeline { get; set; } = new();
    public string? Search { get; set; }
    /// <summary>Ana sayfa "Son Eklenen Kayıtlar" (sipariş + ödeme + gider, en yeni üstte).</summary>
    public List<RecentItem> Recent { get; set; } = new();
    /// <summary>Sene sonu devri yapıldıysa açık dönemin ilk yılı (All toplamları ve listeler bu dönemi gösterir).</summary>
    public int? OpenYear { get; set; }
}

/// <summary>Ana sayfa listesindeki bir satır (HTML: homeRecentAllItems).</summary>
public class RecentItem
{
    /// <summary>"rec" sipariş/borç, "pay" ödeme, "exp" gider.</summary>
    public string Ev { get; set; } = "rec";
    public int? CustomerId { get; set; }
    public int? RecordId { get; set; }
    /// <summary>Sipariş satırında ayrıntı penceresi için kaydın kendisi.</summary>
    public OrderRecord? Rec { get; set; }
    public string CustName { get; set; } = "";
    public DateOnly Date { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? EditedAt { get; set; }
    /// <summary>Liste sırası: eklenme anı; "en üste taşı" seçildiyse daha yeni olan o an.</summary>
    public DateTime SortAt { get; set; }
    public string? Image { get; set; }
    public string? Note { get; set; }
    public string? EditNote { get; set; }
    public string Code { get; set; } = "";
    public string CodeCls { get; set; } = "";
    public string CustCode { get; set; } = "";
    public string Model { get; set; } = "";
    public string Kind { get; set; } = "";
    public string KindCls { get; set; } = "";
    public string Badge { get; set; } = "";
    // Zaman çizgisi görünümü
    public string TlTag { get; set; } = "";
    public string TlAmt { get; set; } = "";
    public string? TlAmtSub { get; set; }
}

// ---------------- Müşteriler ----------------
public class CustomerListItem
{
    public Customer Customer { get; set; } = null!;
    public decimal Rest { get; set; }
    public decimal GoldRest { get; set; }
    public DateOnly? LastDate { get; set; }

    /// <summary>Müşteriler listesi araması için metin: ad, kod, telefon (boşluklu/boşluksuz), e-posta,
    /// son işlem tarihi (gg.aa.yyyy ve yyyy-aa-gg). Türkçe küçük harf; Türkçe karakterler korunur.</summary>
    public static string SearchText(CustomerListItem it)
    {
        var c = it.Customer;
        var parts = new[]
        {
            c.Name, c.Code, c.Phone, c.Phone?.Replace(" ", ""), c.Email,
            it.LastDate is { } d ? d.ToString("dd.MM.yyyy") : null,
            it.LastDate is { } d2 ? d2.ToString("yyyy-MM-dd") : null,
            // Düzenlenmiş siparişi olan müşteri: "düzenlenen / değiştirilen" yazınca listelenir
            c.Records.Any(r => r.EditedAt != null) ? "düzenlenen düzenlenmiş düzenlendi değiştirilen değiştirilmiş değiştirildi" : null,
        };
        return string.Join(" ", parts.Where(s => !string.IsNullOrWhiteSpace(s))).ToLower(Helpers.Fmt.Tr);
    }

    /// <summary>Virgülle ayrılmış terimlerin hepsi metinde geçiyor mu (boşluksuz hali de denenir).</summary>
    public static bool MatchesAll(string text, string? query)
    {
        var terms = (query ?? "").ToLower(Helpers.Fmt.Tr).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return terms.All(t => text.Contains(t) || text.Contains(t.Replace(" ", "")));
    }
}

public class CustomerListVm
{
    public List<CustomerListItem> Items { get; set; } = new();
    public string? Search { get; set; }
    public string? Sort { get; set; }
    public int TrashCount { get; set; }
    /// <summary>Aramadan bağımsız toplam müşteri sayısı ("henüz müşteri yok" / "bulunamadı" ayrımı için).</summary>
    public int TotalCount { get; set; }
}

public class CustomerFormVm
{
    public int? Id { get; set; }

    [Required(ErrorMessage = "Ad Soyad gerekli."), MaxLength(120)]
    public string Name { get; set; } = "";
    [MaxLength(40)] public string? Phone { get; set; }
    [MaxLength(120), EmailAddress(ErrorMessage = "Geçerli bir e-posta yazın.")] public string? Email { get; set; }
    [MaxLength(3)] public string? Code { get; set; }
    [MaxLength(2000)] public string? Note { get; set; }

    /// <summary>Açılış bakiyesi / eski borç ($) — sadece yeni müşteride.</summary>
    [Range(0, 100000000)] public decimal? OpeningBalance { get; set; }
    [MaxLength(160)] public string? OpeningDesc { get; set; }

    /// <summary>Tarayıcıda küçültülmüş profil resmi (data URL).</summary>
    public string? ImageData { get; set; }
    public string? ExistingImage { get; set; }
    public bool RemoveImage { get; set; }
}

public class CustomerDetailsVm
{
    public Customer Customer { get; set; } = null!;
    public Totals Totals { get; set; } = new();
    public string? KindFilter { get; set; }
    public string Tab { get; set; } = "records";
    public List<OrderRecord> Records { get; set; } = new();
    public List<Movement> History { get; set; } = new();
    public string WhatsAppText { get; set; } = "";
    /// <summary>Tüm yılların kayıtlarıyla müşteri (özet kartı, borç rozeti ve kur riski için). Customer ise seçilen dönemin görünümüdür.</summary>
    public Customer Full { get; set; } = null!;
    public PeriodSel Period { get; set; } = PeriodSel.None;
}

public class StatementVm
{
    public Customer Customer { get; set; } = null!;
    public string ShopName { get; set; } = "";
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public List<StatementRow> Rows { get; set; } = new();
    public Totals Totals { get; set; } = new();
    /// <summary>Hesap hareketlerinden seçilenlerle hazırlanan ekstre ("price:1,payment:2").</summary>
    public string? Sel { get; set; }
    /// <summary>Sayfa açılınca yazdırma (PDF kaydet) penceresi açılsın.</summary>
    public bool AutoPrint { get; set; }
}

// ---------------- Sipariş ----------------
public class OrderExpenseVm
{
    public string? Desc { get; set; }
    public decimal? Amount { get; set; }
}

public class OrderFormVm
{
    public int? Id { get; set; }
    public int CustomerId { get; set; }
    public string CustomerName { get; set; } = "";

    /// <summary>Müşteri kodu (2-3 harf) ve model no (0001; 2027'den itibaren 27001) → kod "KY-0001" / "KY-27001".</summary>
    public string? CustCode { get; set; }
    public string? ModelNo { get; set; }
    /// <summary>Yeni siparişte tarihe göre önerilen numara (formdan gelmez).</summary>
    public string? AutoNo { get; set; }
    /// <summary>Gönderilen fotoğrafın filigranına basılan kod.</summary>
    public string? StampedCode { get; set; }

    [Required(ErrorMessage = "Model adı gerekli."), MaxLength(160)]
    public string Model { get; set; } = "";
    public string? Date { get; set; }

    public decimal? MumGram { get; set; }
    public decimal? MumIscilik { get; set; }
    public decimal? GumusGram { get; set; }
    public decimal? GumusUsd { get; set; }
    public decimal? AltinGram { get; set; }
    /// <summary>Gerçek milyem.</summary>
    public decimal? AltinMilyem { get; set; }
    /// <summary>Satış milyemi (müşteriye yazılan; boşsa gerçek milyem).</summary>
    public decimal? AltinSatisMilyem { get; set; }
    /// <summary>İşçilik payı (milyem).</summary>
    public decimal? AltinIscilikMilyem { get; set; }
    public decimal? AltinCikis { get; set; }
    public decimal? AltinIscilik { get; set; }
    public decimal? Cizim { get; set; }

    [Required(ErrorMessage = "Fiyat gerekli.")]
    public decimal? Price { get; set; }
    [MaxLength(2000)] public string? Note { get; set; }
    public List<OrderExpenseVm> Expenses { get; set; } = new();

    /// <summary>Düzenleme notu: yalnızca sipariş düzenlenirken girilir.</summary>
    [MaxLength(2000)] public string? EditNote { get; set; }

    /// <summary>Düzenlemede "Evet, en üste taşı" seçildiyse kayıt Kasa listesinde en üste çıkar.</summary>
    public bool Bump { get; set; }

    public string? ImageData { get; set; }
    public string? ExistingImage { get; set; }
    public bool RemoveImage { get; set; }

    /// <summary>Üst bardaki canlı kur / gram altın (kayıt anı kopyası için).</summary>
    public decimal? LiveUsdTry { get; set; }
    public decimal? LiveGramAltinTl { get; set; }

    // Ekrandaki otomatik hesap için ayarlar
    public decimal? SetMum { get; set; }
    public decimal? SetGumus { get; set; }
    /// <summary>Fire (milyem): satış milyemi = gerçek milyem + fire + işçilik.</summary>
    public decimal? SetFire { get; set; }
    public string Brand { get; set; } = "ARTE DESIGN";
}

public class DebtFormVm
{
    public int? Id { get; set; }
    public int CustomerId { get; set; }
    public string CustomerName { get; set; } = "";
    [Required(ErrorMessage = "Açıklama gerekli."), MaxLength(160)]
    public string Description { get; set; } = "Eski borç";
    [Required(ErrorMessage = "Tutar gerekli."), Range(0.01, 100000000, ErrorMessage = "Tutar 0'dan büyük olmalı.")]
    public decimal? Amount { get; set; }
    public string? Date { get; set; }
    [MaxLength(2000)] public string? Note { get; set; }
    /// <summary>"Altın", "Kalıp" ya da boş.</summary>
    public string? Kind { get; set; }
    public string? ReturnUrl { get; set; }
}

// ---------------- Ödeme ----------------
public class PaymentFormVm
{
    public int? Id { get; set; }
    public int? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public List<Customer> Customers { get; set; } = new();
    public bool FromKasa { get; set; }

    /// <summary>"Altın", "Kalıp" ya da boş (nakit hesabına işlenen $/₺/€ ödeme).</summary>
    public string? Kind { get; set; } = "Altın";
    /// <summary>gr (has), hurda, usd, tl — Kalıp'ta kullanılmaz.</summary>
    public string? PayType { get; set; } = "usd";
    public string? Method { get; set; } = "Nakit";

    public decimal? Amount { get; set; }
    public decimal? Gram { get; set; }
    public decimal? GoldPrice { get; set; }
    public decimal? Tl { get; set; }
    public decimal? Rate { get; set; }
    public decimal? Eur { get; set; }
    public decimal? EurRate { get; set; }
    public decimal? HurdaGr { get; set; }
    public decimal? HurdaMil { get; set; }

    /// <summary>Nakit ödemeyi altın borcuna saymak için kullanılacak fiyat ($/gr).</summary>
    public decimal? GoldEqPrice { get; set; }
    /// <summary>İşaretliyse tutar altına çevrilmez, nakit (işçilik) borcuna sayılır.</summary>
    public bool CountAsCash { get; set; } = true;

    public string? Date { get; set; }
    [MaxLength(1000)] public string? Note { get; set; }

    public decimal GoldRemaining { get; set; }
    /// <summary>Bu ödemeden önceki nakit ($) bakiye.</summary>
    public decimal PrevBalance { get; set; }
    public string? ReturnUrl { get; set; }
}

// ---------------- Genel Kasa ----------------
public class KasaVm
{
    public KasaTotals Totals { get; set; } = new();
    public List<Movement> Items { get; set; } = new();
    public string? Search { get; set; }
    public string? Period { get; set; }
    public bool Filtered { get; set; }
    public decimal SumDebt { get; set; }
    public decimal SumPay { get; set; }
    public decimal SumExpense { get; set; }
    public PeriodSel Year { get; set; } = PeriodSel.None;
    /// <summary>Kasa tablosunun en altındaki devir satırları (kasa devri, müşteri alacakları devri).</summary>
    public List<Movement> CarryRows { get; set; } = new();
}

// ---------------- Giderler ----------------
public class ExpenseFormVm
{
    public int? Id { get; set; }
    public int? ExpenseTagId { get; set; }
    [MaxLength(60)] public string? NewTag { get; set; }
    [MaxLength(500)] public string? Note { get; set; }
    [Required(ErrorMessage = "Tutar gerekli."), Range(0, 1000000000)]
    public decimal? Amount { get; set; }
    public decimal? Rate { get; set; }
    public string? Date { get; set; }
}

public class ExpensesVm
{
    public List<Expense> Items { get; set; } = new();
    public List<ExpenseTag> Tags { get; set; } = new();
    public ExpenseFormVm Form { get; set; } = new();
    public decimal TotalTl { get; set; }
    public decimal TotalUsd { get; set; }
    public string? Period { get; set; }
    public PeriodSel Year { get; set; } = PeriodSel.None;
}

// ---------------- Raporlar ----------------
public class MonthRow
{
    public int Month { get; set; }
    public int Jobs { get; set; }
    public decimal Ciro { get; set; }
    public decimal Cost { get; set; }
    public decimal Profit => Ciro - Cost;
    public decimal Tahsilat { get; set; }
    public decimal GiderUsd { get; set; }
    public decimal Net => Tahsilat - GiderUsd;
    public decimal GoldOut { get; set; }
    public decimal GoldIn { get; set; }
    /// <summary>Altın kârı (gr): siparişlerdeki milyem farkı. Dolar kârından ayrı.</summary>
    public decimal GoldProfit { get; set; }
}

public class NameValue
{
    public string Name { get; set; } = "";
    public decimal Value { get; set; }
    public int Count { get; set; }
    public int? Id { get; set; }
    public decimal Extra { get; set; }
    /// <summary>Altın kârı (gr) — kâr gösterilen listelerde.</summary>
    public decimal GoldProfit { get; set; }
}

// Raporlar sayfasının kart modelleri: ReportVms.cs

// ---------------- Ayarlar / Çöp ----------------
public class SettingsVm
{
    public decimal? MumGrFiyat { get; set; }
    public decimal? GumusGrFiyat { get; set; }
    /// <summary>Fire (milyem).</summary>
    public decimal? AltinFirePayi { get; set; }
    [MaxLength(60)] public string? ShopName { get; set; }
    [MaxLength(40)] public string? WatermarkBrand { get; set; }
    public List<ExpenseTag> Tags { get; set; } = new();
    public int CustomerCount { get; set; }
    public int RecordCount { get; set; }
    public int PaymentCount { get; set; }
    public int ExpenseCount { get; set; }

    // Arşiv ve Yedekleme → Depolama (HTML: renderStoreStats)
    public string TotalData { get; set; } = "";
    public string ImageText { get; set; } = "";
    public int EntryCount { get; set; }
    public List<int> ArchiveYears { get; set; } = new();
    /// <summary>"Sene sonu devri" ile kapatılan son yıl (yoksa null) ve düğmeye basılınca kapatılacak yıl.</summary>
    public int? ClosedYear { get; set; }
    public int DevirYear { get; set; }

    // Arşiv ve Yedekleme → E-postayla gönder
    public string? BackupMailTo { get; set; }
    public bool BackupMailAuto { get; set; }
    public string BackupMailTime { get; set; } = "23:00";
    public bool MailConfigured { get; set; }
    /// <summary>Son durum satırı (son gönderim / hata / sonraki gönderim).</summary>
    public string? BackupMailStatus { get; set; }
    public bool BackupMailFailed { get; set; }

    // Çöp Kutusu kartı
    public List<TrashItem> Trash { get; set; } = new();
}

public class TrashItem
{
    public string Type { get; set; } = "";
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTime DeletedAt { get; set; }
}

// ---------------- Sipariş dosyaları (📎 kartı) ----------------
public class OrderFilesVm
{
    /// <summary>Mesaj bir silme bildirimi: kırmızı balonla gösterilir.</summary>
    public bool Del { get; set; }
    public OrderRecord R { get; set; } = null!;
    public Customer C { get; set; } = null!;
    /// <summary>Özel link açıksa tam adresi.</summary>
    public string? ShareUrl { get; set; }
    /// <summary>Diskte bulunamayan dosyaların kimlikleri (yedekten dönüş vb.).</summary>
    public HashSet<int> Missing { get; set; } = new();
    /// <summary>İşlem sonrası gösterilecek mesaj; Err doğruysa hata.</summary>
    public string? Msg { get; set; }
    public bool Err { get; set; }
}

/// <summary>Siparişe özel link sayfası (/s/{anahtar}). Model boşsa sayfa "link geçersiz" (ya da ViewData["Msg"]) gösterir.</summary>
public class ShareVm
{
    public OrderRecord R { get; set; } = null!;
    public Customer C { get; set; } = null!;
    public string Token { get; set; } = "";
    /// <summary>Müşterinin bakiye limiti aşıldı: indirme kapalı (önizleme açık).</summary>
    public bool Locked { get; set; }
    public HashSet<int> Missing { get; set; } = new();
}
