// Yıl Sonu Raporu (Views/YearEnd): yıl seçimi, yazdırma, yılı kapatma. Sayfa yenilenmez; yalnız #yeBody tazelenir.
(function () {
    'use strict';
    var page = document.getElementById('yePage'); if (!page) return;
    var body = document.getElementById('yeBody'), msg = document.getElementById('yeMsg'), seq = 0;

    function say(text, bad) { msg.textContent = text || ''; msg.hidden = !text; msg.classList.toggle('bad', !!bad); if (text) msg.scrollIntoView({ block: 'center', behavior: 'smooth' }); }

    async function load(year, live) {
        var my = ++seq, q = '?year=' + encodeURIComponent(year) + (live ? '&live=true' : '');
        try {
            var r = await fetch(page.dataset.bodyUrl + q, { credentials: 'same-origin', cache: 'no-store' });
            if (!r.ok || r.redirected) throw 0;
            var html = await r.text();
            if (my !== seq) return;
            body.innerHTML = html;
            history.replaceState(history.state, '', location.pathname + q);
        } catch (e) { if (my === seq) say('Rapor yüklenemedi. Sayfayı yenileyip tekrar deneyin.', true); }
    }

    page.addEventListener('change', function (e) { if (e.target.id === 'yeYear') { say(''); load(e.target.value); } });
    page.addEventListener('click', function (e) {
        var live = e.target.closest('[data-live]');
        if (live) { load(body.firstElementChild.dataset.year, live.dataset.live === '1'); return; }
        if (e.target.closest('#yePrint')) { window.print(); return; }
        var b = e.target.closest('#yeClose'); if (!b || b.disabled) return;
        var y = body.firstElementChild.dataset.year, days = +b.dataset.days, issues = +b.dataset.issues;
        window.mtAsk((days > 0 ? 'DİKKAT: ' + y + ' yılının bitmesine ' + days + ' gün var. Kapattıktan sonra ' + y + ' tarihiyle girilen kayıtlar açık dönemde görünmez (devir tutarı yine de güncellenir). ' : '')
            + (issues > 0 ? 'Raporda düzeltilmemiş ' + issues + ' konu var. ' : '')
            + y + ' yılı kapatılacak: tablolar ' + b.dataset.next + ' için boş başlar, kalan bakiyeler devreder, hiçbir kayıt silinmez. Devam edilsin mi?',
            { okLabel: y + ' yılını kapat', onOk: function () { close(b, y); } });
    });

    async function close(b, y) {
        var text = b.textContent;
        b.disabled = true; b.textContent = 'Yedek alınıyor, yıl kapatılıyor…';
        var fd = new FormData(); fd.append('year', y);
        fd.append('__RequestVerificationToken', page.querySelector('input[name="__RequestVerificationToken"]').value);
        try {
            var r = await fetch(page.dataset.closeUrl, { method: 'POST', body: fd, credentials: 'same-origin' });
            if (r.ok && !r.redirected) { var d = await r.json(); await load(y); say(d.msg); return; }
            var t = r.redirected ? '' : await r.text();
            say(t && t.length < 600 && t.charAt(0) !== '<' ? t : 'Yıl kapatılamadı. Sayfayı yenileyip tekrar deneyin.', true);
        } catch (e) { say('Bağlantı kesildi. Yılın kapanıp kapanmadığını görmek için sayfayı yenileyin.', true); }
        b.disabled = false; b.textContent = text;
    }

    // Uygulamanın yazdırma kuralı yalnız #printArea'yı basar (site.css): rapor oraya kopyalanır.
    // A4: beş bölüm tek sayfaya sığdırılır; müşteri listesi sona alınır, yer yoksa yeni sayfadan başlar.
    window.addEventListener('beforeprint', function () {
        var old = document.getElementById('printArea'); if (old) old.remove();
        var a = document.createElement('div'); a.id = 'printArea';
        var c = body.firstElementChild.cloneNode(true);
        c.classList.remove('card');   // temanın kart çerçevesi ve arka planı kâğıda basılmasın
        c.querySelectorAll('.ye-tools, .ye-close, .ye-link, .ye-fix').forEach(function (x) { x.remove(); });
        c.querySelectorAll('[id]').forEach(function (x) { x.removeAttribute('id'); });
        var d = c.querySelector('.ye-more'), list = null;
        if (d) {
            list = document.createElement('section'); list.className = 'ye-plist';
            var h = document.createElement('h2'); h.textContent = 'Müşteri Listesi'; list.appendChild(h);
            d.querySelectorAll('h3, table').forEach(function (x) { list.appendChild(x); });
            d.remove();
        }
        a.appendChild(c); document.body.appendChild(a);
        // Yazdırma alanı 186 × 273 mm (A4 − 12 mm kenar). En / boy oranı ölçülür: ekran yakınlaştırmasından etkilenmez
        a.style.cssText = 'display:block;position:absolute;left:0;top:0;width:186mm;visibility:hidden';
        var fits = function () { var r = c.getBoundingClientRect(); return r.height / r.width <= 266 / 186; };
        var shrink = function (min) {
            for (var k = 100; k >= min; k -= 3) { c.style.setProperty('--k', k / 100); if (fits()) return true; }
            c.style.setProperty('--k', 1); return false;
        };
        if (list) c.appendChild(list);
        if (!shrink(88) && list) {
            list.remove(); shrink(76);
            list.classList.add('new-page'); c.appendChild(list);
        } else if (!list && !fits()) shrink(76);
        a.style.cssText = '';
    });
    window.addEventListener('afterprint', function () { var a = document.getElementById('printArea'); if (a) a.remove(); });
})();
