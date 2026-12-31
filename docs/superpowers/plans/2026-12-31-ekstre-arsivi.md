# Ekstre Arşivi: uygulama planı

**Hedef:** İndirilen / gönderilen ekstreler müşteri klasöründe saklanır, İşlemler → Ekstre Arşivi kartında listelenir.
**Tasarım:** ../specs/2026-12-31-ekstre-arsivi-design.md · **Teknoloji:** ASP.NET Core MVC, EF Core, QuestPDF

1. **Veri + dosya:** `StatementArchive` (CustomerId, File, Actions, Size, CreatedAt), `Services/StatementArchiveService.cs`
   (SaveAsync, AddActionAsync, SyncCustomerAsync, DeleteForCustomerAsync, DeleteAll, RelinkAsync, Open), Program.cs tablo betiği.
2. **PDF:** `Services/StatementPdf.cs` (`byte[] Build(StatementVm)`), `Customers/StatementPdf`, `Kasa/StatementPdf`.
3. **Uçlar:** `StatementsController` (Save, Mail, List, Open).
4. **Arayüz:** `wwwroot/js/statement.js` (ortak önizleme + arşiv kartı); iki eski önizleme kopyası kaldırılır.
5. **Bağlantılar:** ad / kod değişimi, birleştirme, kalıcı silme, sıfırlama, yedek (yalnız işlem bilgisi), Ayarlar notu.

**Denetlenecekler:** oluşturunca kayıt yok · aynı dakikada iki dosya · aynı önizlemede iki işlem tek dosya ·
ad değişimi / birleştirme · Türkçe harfler ve uzun ekstre · hatalı mailde kayıt yok · klasör dışına çıkan yol.
