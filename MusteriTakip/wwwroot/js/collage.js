/* Müşteri Takip — model kolajı: A6 dikey, 300 dpi. Masaüstü müşteri sayfası (Customers/Details) ve telefondaki seçim menüsü
   (mobile-pick.js) ortak kullanır.
   Telefonun belleği dolmasın diye fotoğraflar sırayla açılır; her biri kolajdaki yerine yetecek boya küçültülüp aslı bırakılır. */
window.mtCollage = window.mtCollage || (function () {
    'use strict';
    var W = 1240, H = 1748, PAD = 16;
    var TYPES = { JPG: 'image/jpeg', JPEG: 'image/jpeg', PNG: 'image/png', WEBP: 'image/webp', GIF: 'image/gif', BMP: 'image/bmp', HEIC: 'image/heic', HEIF: 'image/heif', TIF: 'image/tiff', TIFF: 'image/tiff', AVIF: 'image/avif' };

    // Resmi açıp küçültür: { w, h (asıl boyu), cv }. Tarayıcı açamıyorsa null
    async function open(blob, count) {
        var u = URL.createObjectURL(blob);
        try {
            var im = await new Promise(function (ok) { var x = new Image(); x.onload = function () { ok(x); }; x.onerror = function () { ok(null); }; x.src = u; });
            var w = im && im.naturalWidth, h = im && im.naturalHeight; if (!w || !h) return null;
            // Bir hücre en çok sayfanın 1/adet kadarıdır; 1,3 kat pay ile yazılar net kalır
            var k = Math.min(1, 1.3 * Math.sqrt(W * H / count / (w * h))), cv = document.createElement('canvas');
            cv.width = Math.max(1, Math.round(w * k)); cv.height = Math.max(1, Math.round(h * k));
            var g = cv.getContext('2d'); g.imageSmoothingQuality = 'high'; g.drawImage(im, 0, 0, cv.width, cv.height);
            im.src = '';
            return { w: w, h: h, cv: cv };
        } catch (e) { return null; }
        finally { URL.revokeObjectURL(u); }
    }

    /** srcs: [{ url, ext }]. Döner: { items, bad: [{ i, why }] } — why: 'net' indirilemedi, 'auth' oturum kapanmış, 'open' tarayıcı açamıyor.
        step(sıra): her fotoğraftan önce çağrılır. */
    async function load(srcs, step) {
        var items = [], bad = [];
        for (var i = 0; i < srcs.length; i++) {
            if (step) step(i + 1);
            var blob = null, why = 'open';
            try {
                var res = await fetch(srcs[i].url, { credentials: 'same-origin' });
                if (res.redirected || res.status === 401) why = 'auth';
                else if (res.ok) blob = await res.blob();
                else if (res.status !== 404) why = 'net';
            } catch (e) { why = 'net'; }
            var type = TYPES[srcs[i].ext];
            if (blob && type && blob.type !== type) blob = new Blob([blob], { type: type });   // orijinal, türü yazılmadan gönderilir
            var it = blob && await open(blob, srcs.length);
            if (it) items.push(it); else bad.push({ i: i, why: why });
        }
        return { items: items, bad: bad };
    }

    /** Fotoğrafları yerleştirip JPG olarak döndürür (olmazsa null). */
    function draw(items) {
        var n = items.length, best = null;
        // Resimleri sayfaya en büyük sığdıran sütun/satır sayısı seçilir
        for (var cols = 1; cols <= n; cols++) {
            var rows = Math.ceil(n / cols), cw = (W - 2 * PAD) / cols, ch = (H - 2 * PAD) / rows, area = 0;
            items.forEach(function (im) { var k = Math.min((cw - 2.2 * PAD) / im.w, (ch - 2.2 * PAD) / im.h); area += im.w * k * im.h * k; });
            if (!best || area > best.area * 1.02) best = { cols: cols, rows: rows, area: area };
        }
        var C = best.cols, R = best.rows, CW = (W - 2 * PAD) / C, CH = (H - 2 * PAD) / R;
        var cv = document.createElement('canvas'); cv.width = W; cv.height = H;
        var g = cv.getContext('2d'); g.fillStyle = '#fff'; g.fillRect(0, 0, W, H); g.imageSmoothingQuality = 'high';
        items.forEach(function (im, i) {
            var row = Math.floor(i / C), col = i % C, inRow = row === R - 1 ? n - row * C : C; // son satır eksikse ortala
            var x0 = PAD + col * CW + (C - inRow) * CW / 2, y0 = PAD + row * CH;
            g.strokeStyle = '#e3e3e3'; g.lineWidth = 2; g.strokeRect(x0 + PAD / 2, y0 + PAD / 2, CW - PAD, CH - PAD);
            var k = Math.min((CW - 2.2 * PAD) / im.w, (CH - 2.2 * PAD) / im.h), dw = im.w * k, dh = im.h * k;
            g.drawImage(im.cv, x0 + (CW - dw) / 2, y0 + (CH - dh) / 2, dw, dh);
            im.cv.width = im.cv.height = 0;   // iPhone tuval belleğini hemen geri versin
        });
        return new Promise(function (ok) { cv.toBlob(ok, 'image/jpeg', 0.92); });
    }

    /** Kolaj JPG'sini tek sayfalık A6 PDF'e koyar (resim yeniden sıkıştırılmaz). */
    async function pdf(jpg) {
        var enc = new TextEncoder(), img = new Uint8Array(await jpg.arrayBuffer()), parts = [], at = [], len = 0;
        var pw = (W / 300 * 72).toFixed(2), ph = (H / 300 * 72).toFixed(2), page = 'q ' + pw + ' 0 0 ' + ph + ' 0 0 cm /I Do Q';
        function add(x) { if (typeof x === 'string') x = enc.encode(x); parts.push(x); len += x.length; }
        function obj(body) { at.push(len); add(at.length + ' 0 obj\n' + body); }
        add('%PDF-1.4\n%'); add(new Uint8Array([0xE2, 0xE3, 0xCF, 0xD3])); add('\n');
        obj('<< /Type /Catalog /Pages 2 0 R >>\nendobj\n');
        obj('<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n');
        obj('<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ' + pw + ' ' + ph + '] /Resources << /XObject << /I 4 0 R >> >> /Contents 5 0 R >>\nendobj\n');
        obj('<< /Type /XObject /Subtype /Image /Width ' + W + ' /Height ' + H + ' /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ' + img.length + ' >>\nstream\n');
        add(img); add('\nendstream\nendobj\n');
        obj('<< /Length ' + page.length + ' >>\nstream\n' + page + '\nendstream\nendobj\n');
        var x = len;
        add('xref\n0 6\n0000000000 65535 f \n' + at.map(function (o) { return String(o).padStart(10, '0') + ' 00000 n \n'; }).join('') +
            'trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n' + x + '\n%%EOF\n');
        return new Blob(parts, { type: 'application/pdf' });
    }

    return { load: load, draw: draw, pdf: pdf };
})();
