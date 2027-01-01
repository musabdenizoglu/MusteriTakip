# Dosya bildirimi onayı: tasarım (onaylandı, 01.01.2027)

**Amaç:** Siparişe dosya yüklenince müşteriye hemen e-posta gitmesin; yanlış dosya fark edilip silinebilsin, gönderme kararını kullanıcı versin.

## Kararlar
- Yükleme e-posta göndermez; bildirimi açık müşteride dosya `OrderFiles.NotifyPending = 1` olur.
- Kartta şerit: "N dosya müşteriye bildirilmedi" + Şimdi gönder / Gönderme. Bekleyenler tek e-postada gider; silinen dosya listeden düşer.
- Karar verilmeden kart kapatılır ya da başka menüye geçilirse sorulur: gönder / gönderme / karta dön. E-posta gönderilemezse kart açık kalır, dosyalar beklemede kalır.
- Sekme / tarayıcı kapatılırken yalnız tarayıcının standart uyarısı çıkar (özel metin verilemez). Yine de kapatılırsa e-posta gitmez, şerit sonraki açılışta durur.
- Yükleme sürerken çıkılırsa ayrıca sorulur; çıkılırsa yükleme iptal edilir.
- Bütün dosya türlerini ve harici linkleri (`OrderLinks.NotifyPending`) kapsar; ikisi tek şeritte ve tek e-postadadır. E-postada linkin adresi değil adı yazar. Link yalnız indirme izni açıksa bildirilir. Bildirimi kapalı ya da e-postası olmayan müşteride sorulmaz.
- Bildirim seçeneği açık ama gönderilemiyorsa (giriş kapalı, dosya izinleri kapalı, e-posta yok, SMTP ayarı yok) kartta nedeni yazar.
- WhatsApp: telefonu kayıtlı müşteride hazır mesajla açılır (wa.me), gönder tuşuna kullanıcı basar. Dönünce "Mesajı gönderdiniz mi?" sorulur; "Evet" denmedikçe dosyalar beklemede kalır. E-postası olmayan müşteride tek seçenektir. Tam otomatik gönderim (WhatsApp Business API) sunucuya taşındıktan sonra değerlendirilecek.
- **Değişmeyen:** dosya müşteri sayfasında yüklendiği anda görünür.

## Yaklaşımlar
1. **Sunucuda bekleyen işareti + şerit + çıkışta soru (seçilen):** tarayıcı kapansa da bildirim unutulmaz.
2. Yalnız çıkışta soru: tarayıcı kapanınca bildirim kaybolur.
3. Gecikmeli otomatik e-posta: yanlış dosya fark edilmezse yine gider.
