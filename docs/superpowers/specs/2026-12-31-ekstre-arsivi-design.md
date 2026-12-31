# Ekstre arşivi: tasarım (onaylandı, 31.12.2026)

**Amaç:** İndirilen ya da müşteriye gönderilen hesap ekstreleri (PDF / JPG) müşterinin klasöründe saklansın ve
müşteri sayfasından yeniden açılabilsin. Ekstre yalnız oluşturulunca (önizlemede kalınca) **kaydedilmez**.

## Kararlar
- Klasör: `App_Data/HesapEkstreleri/{KOD}-{AD} Hesap Ekstresi/`; dosya: `{KOD}-{AD}-gg.aa.yyyy-SS.dd.pdf|jpg`
  (Windows ":" kabul etmez). Aynı dakikada ikinci dosya: ` (2)`.
- Kaydeden işlemler: Kaydet (İndirildi), WhatsApp'ta paylaş, Mail ile gönder. Telefonda paylaşım iptal edilirse,
  mail gönderilemezse kayıt olmaz. WhatsApp'ta gerçek gönderim anlaşılamaz; düğmeye basılması gönderim sayılır.
- PDF artık yazdırma penceresiyle değil sunucuda üretilir ve JPG gibi önce önizlemede açılır.
- İşlemler → Ekstre Arşivi: aynı sayfada kart; tarih, saat, tür, işlem; tıklayınca dosya açılır.
- Müşteri adı / kodu değişince klasör ve dosyalar yeniden adlandırılır; birleştirmede hedefe taşınır.
- Kasa'daki tek müşterili ekstre arşive girer, çok müşterili girmez. Müşterinin kendi girişinden aldığı girmez.
- Program yedeğine dahil değildir; klasör ayrıca saklanır.

## Yaklaşımlar
1. **Sunucuda QuestPDF (seçilen):** yazı net ve seçilebilir, Linux sunucuda da çalışır.
2. Resimden PDF: kütüphane gerekmez; yazı bulanık olur, seçilemez.
3. Yazdırma penceresinde kalmak: program dosyaya erişemez, indirildiğini bilemez; elendi.
