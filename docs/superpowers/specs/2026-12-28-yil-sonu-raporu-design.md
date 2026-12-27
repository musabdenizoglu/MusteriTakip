# Yıl Sonu Raporu — kısa tasarım

Tarih: 2026-12-28 · Durum: onaylandı, uygulandı

## Amaç
İşletme sahibi yılını kendisi değerlendirecek, sonucu gördükten sonra aynı yerden hesapları yeni yıla sıfırlayacak.
Muhasebeci ya da ortak yok: sade, anlaşılır, madde madde bir rapor yeterli.

## Kapsam dışı
- Muhasebe / vergi çıktısı, Excel aktarımı, grafik.
- Müşteri borçlarını silmek. "Sıfırlama" mevcut sene sonu devridir: tablolar yeni yıla boş başlar, bakiyeler devreder.

## Yaklaşımlar
- **A) Ayrı sayfa (esas alınan):** devir düğmesi önce raporu açar, yıl raporun altından kapatılır.
- B) Raporlar'da yeni sekme: daha az iş, ama rapor ve sıfırlama iki ayrı sayfada kalır.
- C) Açılır pencere: Dönem Raporu'na benzer, ama bu kadar bilgi telefonda sıkışır.

## Rapor içeriği
1. **Bu yıl ne kazandım?** Ciro (sipariş sayısı), maliyet, gider, net kâr (ciro − maliyet − gider), altın kârı (gr).
   Net kârın **ve altın kârının** yanında geçen yıla göre yüzde kaç fazla / az olduğu yazar.
2. **Elime ne geçti?** Tahsilat ($), gelen has (gr), gelen hurda (has karşılığı, gr).
3. **Yılın öne çıkanları:** en iyi ve en zayıf ay, en çok kazandıran 5 müşteri, en büyük 3 gider türü.
4. **Yeni yıla ne devrediyor?** Bana borçlu olanlar ve benim borçlu olduklarım: müşteri sayısı, $ ve gr.
   Açılır müşteri listesi: yıl başı bakiyesi, yıl içi borç, ödenen, devreden ($ ve gr ayrı).
5. **Sıfırlamadan önce:** kuru girilmemiş gider, boş tutar, mükerrer ödeme, kasa farkı; düzeltme bağlantısıyla.
   Yalnız uyarır, kapatmayı engellemez.

Altta: "Yazdır" ve "2026'yı kapat, 2027'ye başla".

## Kurallar
- Altın kârı dolara çevrilmez, net kâra eklenmez.
- Yüzde: fazla yeşil, az kırmızı. Geçen yıl hiç kayıt yoksa "geçen yıl kaydı yok"; geçen yıl 0 ise ya da yıllardan biri zararsa yüzde yerine geçen yılın tutarı yazar.
- Yıl bitmediyse yüzde, geçen yılın aynı günleriyle hesaplanır ve bu belirtilir (mevcut RepPeriod davranışı).
- Bakiyeler bugüne göre değil, 31 Aralık'a göre hesaplanır (o tarihe kadarki kayıtlar).
- Yıl bitmeden kapatılırsa onayda "yılın bitmesine N gün var" uyarısı çıkar.
- Mevcut devir akışı korunur: önce yedek alınır, yedek alınamazsa devir yapılmaz, devir geri alınabilir.

## Uygulayana bırakılan kararlar (öneri)
- Hesaplar ReportService içinde, mevcut nakit / altın / kontrol hesapları yeniden kullanılarak yapılır.
- Kapanış anındaki rapor veritabanında yıl başına bir kayıt olarak saklanır; devir geri alınırsa silinir.
- Kapanmış yılda saklanan rapor gösterilir. Yıla sonradan kayıt girilip rakam değiştiyse bu belirtilir.
- Devir öncesinden kapanmış, saklı raporu olmayan yıllar kayıtlardan hesaplanır.
- Giriş noktaları: Admin Paneli'ndeki sene sonu devri düğmesi ve Raporlar sayfasındaki bağlantı.
- Kapatma işlemi sayfa yenilenmeden yapılır; sayfa masaüstü ve mobilde çalışır, yazdırma düzeni sadedir.

## Doğrulama
- Rapor rakamları, aynı yıl için Raporlar sayfasındaki "tüm yıl" rakamlarıyla tutmalı.
- Devreden bakiyeler, devirden sonra müşteri sayfalarındaki devir satırlarıyla birebir aynı olmalı.
- Denenecek durumlar: geçen yıl kaydı yok, altın kârı 0, alacaklı müşteri, 31 Aralık'tan sonraki kayıt, devri geri alma.
