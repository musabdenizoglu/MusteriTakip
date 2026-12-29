/* Müşteri Takip — telefonda uygulama davranışı (yalnız telefon görünümünde yüklenir, bkz. _PhoneAssets.cshtml).
   Yakınlaştırmayı kapatma, pencere açıkken arkayı sabitleme, klavye, tema rengi, fotoğrafta iki parmakla büyütme,
   ikondan açılınca (adres çubuğu yokken) geri dönüş ve dosya kaydetme, "Ana ekrana ekle" satırı. */
(function () {
    'use strict';
    var d = document, h = d.documentElement, $ = function (id) { return d.getElementById(id); };
    var NP = { passive: false }, apple = 'ongesturestart' in window;   // iPhone / iPad'deki bütün tarayıcılar
    var standalone = navigator.standalone === true || matchMedia('(display-mode: standalone)').matches;
    if (standalone) h.classList.add('standalone');

    // ---- Durum çubuğu rengi açık / koyu görünüme uyar ----
    var tc = $('mtThemeColor');
    if (tc) new MutationObserver(function () { tc.content = h.getAttribute('data-theme') === 'dark' ? tc.dataset.dark : tc.dataset.light; })
        .observe(h, { attributes: true, attributeFilter: ['data-theme'] });

    // iPhone'da :active (basılma tepkisi) ancak sayfada dokunma dinleyicisi varsa çalışır
    d.addEventListener('touchstart', function () { }, { passive: true });

    // ---- Yakınlaştırma ve arkadaki sayfa ----
    // iPhone Safari user-scalable=no ayarını dikkate almaz. Dokunuşlar (touchend / click) hiç engellenmez: art arda dokunma yutulmaz.
    // 3B önizleme ve fotoğraf penceresi kendi yakınlaştırmasını kendisi yapar, tarayıcınınkine ihtiyaç duymaz.
    var LAYER = '.confirm-modal.open, .img-modal.open, .lock-screen.open, .v3-ov, .setup-ov';
    function scrollable(el) {   // dokunulan yerde kayabilen bir kutu var mı?
        for (; el && el !== d.body && el !== h; el = el.parentElement) {
            if (el.matches('input, textarea, select')) return true;
            var s = getComputedStyle(el);
            if (/auto|scroll/.test(s.overflowY) && el.scrollHeight > el.clientHeight + 1) return true;
            if (/auto|scroll/.test(s.overflowX) && el.scrollWidth > el.clientWidth + 1) return true;
        }
        return false;
    }
    if (apple) {
        var hold = false;
        ['gesturestart', 'gesturechange'].forEach(function (t) { d.addEventListener(t, function (e) { e.preventDefault(); }, NP); });
        d.addEventListener('touchstart', function (e) { hold = !!d.querySelector(LAYER) && !scrollable(e.target); }, { passive: true });
        d.addEventListener('touchmove', function (e) { if ((e.touches.length > 1 || hold) && e.cancelable) e.preventDefault(); }, NP);
    }

    // ---- Fotoğraf penceresi: iki parmakla büyütme. Var olan tekerlek yakınlaştırmasını kullanır (site.js / _PortalScript).
    // Müşteride fotoğraf büyütme kapalıysa (PortalNoZoom) bu pencere hiç açılmaz. ----
    var stage = $('imgStage'), gap = 0;
    if (stage) {
        stage.addEventListener('touchmove', function (e) {
            if (e.touches.length !== 2) { gap = 0; return; }
            if (e.cancelable) e.preventDefault();
            var a = e.touches[0], b = e.touches[1], g = Math.hypot(a.clientX - b.clientX, a.clientY - b.clientY);
            if (gap && g) stage.dispatchEvent(new WheelEvent('wheel', { deltaY: -Math.log(g / gap) / 0.002, clientX: (a.clientX + b.clientX) / 2, clientY: (a.clientY + b.clientY) / 2, bubbles: true, cancelable: true }));
            gap = g;
        }, NP);
        ['touchstart', 'touchend', 'touchcancel'].forEach(function (t) { stage.addEventListener(t, function () { gap = 0; }, { passive: true }); });
    }

    // ---- Fotoğraf penceresi: aşağı çekince kapanır. Resim parmağı izler; PULL pikseli geçince bırakılınca kapanır, geçmezse yerine döner.
    // Büyütülmüş resimde çalışmaz: orada tek parmak resmin içinde gezdirir. ----
    var im = $('imgModal'), inner = im && im.querySelector('.modal-inner'), PULL = 110;
    if (stage && inner) {
        var pull = null, leaving = 0;
        var place = function (y, ms) {
            inner.style.transition = ms ? 'transform ' + ms + 'ms ease-out' : 'none';
            im.style.transition = ms ? 'background-color ' + ms + 'ms ease-out' : 'none';
            inner.style.transform = y ? 'translateY(' + y + 'px)' : '';
            im.style.backgroundColor = y ? 'rgba(0,0,0,' + (0.72 * Math.max(0, 1 - y / 450)).toFixed(3) + ')' : '';
        };
        im.addEventListener('touchstart', function (e) {
            if (pull && pull.on) place(0, 180);   // ikinci parmak değdi: çekme bırakılır, büyütme çalışır
            pull = null;
            if (leaving || e.touches.length !== 1 || stage.classList.contains('zoomed') || e.target.closest('.modal-close')) return;
            for (var el = e.target; el && el !== im; el = el.parentElement) if (el.scrollTop > 0) return;   // uzun not kaydırılmışsa önce o başa döner
            pull = { x: e.touches[0].clientX, y: e.touches[0].clientY, dy: 0, on: false };
        }, { passive: true });
        im.addEventListener('touchmove', function (e) {
            if (!pull || e.touches.length !== 1) return;
            var dx = e.touches[0].clientX - pull.x, dy = e.touches[0].clientY - pull.y;
            if (!pull.on) {
                if (Math.abs(dx) + Math.abs(dy) < 6) return;
                if (dy <= Math.abs(dx)) { pull = null; return; }   // yana ya da yukarı hareket
                pull.on = true;
            }
            if (e.cancelable) e.preventDefault();
            pull.dy = Math.max(0, dy); place(pull.dy, 0);
        }, NP);
        im.addEventListener('touchend', function () {
            var p = pull; pull = null;
            if (!p || !p.on) return;
            if (p.dy < PULL) { place(0, 180); return; }
            place(window.innerHeight, 180);
            leaving = setTimeout(function () { leaving = 0; im.querySelector('.modal-close').click(); place(0, 0); }, 180);
        });
        im.addEventListener('touchcancel', function () { if (pull && pull.on) place(0, 180); pull = null; });
    }

    // ---- Klavye açıkken alt menü çekilir (html.kb) ----
    var vv = window.visualViewport, full = {};
    function typing() { var a = d.activeElement; return !!a && (a.tagName === 'TEXTAREA' || (a.tagName === 'INPUT' && !/^(checkbox|radio|range|file|color|button|submit|reset)$/.test(a.type))); }
    function kb() {
        var w = Math.round(vv.width * vv.scale), H = vv.height * vv.scale;
        full[w] = Math.max(full[w] || 0, H);
        h.classList.toggle('kb', typing() && H < full[w] - 150);   // adres çubuğunun küçülüp büyümesi 150 pikselden azdır
    }
    if (vv) { vv.addEventListener('resize', kb); d.addEventListener('focusin', kb); d.addEventListener('focusout', function () { setTimeout(kb, 60); }); kb(); }

    // ---- Geri tuşu / geri kaydırmada geçiş oynatılmaz (telefonun kendi hareketiyle çakışmasın) ----
    window.addEventListener('pageswap', function (e) {
        if (e.viewTransition && e.activation && e.activation.navigationType === 'traverse') e.viewTransition.skipTransition();
    });

    // ---- Önizlemeyi kapat: ayrı sekmede açıldıysa kapanır; kapanamıyorsa (ikondan açılınca) listeye döner ----
    d.addEventListener('click', function (e) {
        var b = e.target.closest && e.target.closest('[data-pv-close]'); if (!b) return;
        window.close(); setTimeout(function () { location.href = b.dataset.pvClose; }, 250);
    });

    // ---- Ana ekrana ekle (Admin Paneli) ----
    var ask = $('a2hAsk');
    if (ask) {
        var offer = function () { ask.hidden = !window.mtInstall; $('a2hSteps').hidden = !!window.mtInstall; };
        window.addEventListener('mt:install', offer); offer();
        $('a2hBtn').addEventListener('click', function () { var p = window.mtInstall; if (!p) return; window.mtInstall = null; p.prompt(); p.userChoice.then(offer, offer); });
        window.addEventListener('appinstalled', function () { $('a2h').hidden = true; });
    }

    // ---- iPhone'da ikondan açılınca dosya indirme ----
    // Adres çubuğu olmayan görünümde indirilen dosya bütün ekranı kaplayıp geri dönüş bırakmayabiliyor. Dosya arka planda alınır,
    // telefonun Paylaş / Dosyalara Kaydet penceresiyle verilir. Paylaşma yalnız https'te vardır; yoksa tarayıcının kendi indirmesi kalır.
    if (standalone && apple && navigator.canShare && window.File) {
        var bar = null, shut = function () { if (bar) bar.remove(); bar = null; };
        var show = function (text) {
            shut(); bar = d.createElement('div'); bar.className = 'sa-dl'; bar.setAttribute('role', 'status');
            var s = d.createElement('span'); s.textContent = text; bar.appendChild(s); d.body.appendChild(bar); return bar;
        };
        var btn = function (text, cls, fn) { var b = d.createElement('button'); b.type = 'button'; b.className = cls; b.textContent = text; b.addEventListener('click', fn); bar.appendChild(b); };
        var fileName = function (a, res) {
            var cd = res.headers.get('Content-Disposition') || '', m = /filename\*=UTF-8''([^;]+)/i.exec(cd);
            try { if (m) return decodeURIComponent(m[1]); } catch (x) { }
            m = /filename="?([^";]+)"?/i.exec(cd); return a.download || (m ? m[1] : '') || 'dosya';
        };
        d.addEventListener('click', function (e) {
            var a = e.target.closest && e.target.closest('a[download]'); if (!a || e.defaultPrevented || new URL(a.href).origin !== location.origin) return;
            e.preventDefault(); show('Dosya hazırlanıyor…');
            fetch(a.href, { credentials: 'same-origin' }).then(function (res) {
                if (!res.ok || res.redirected) throw 0;
                return res.blob().then(function (bl) {
                    var f = new File([bl], fileName(a, res), { type: bl.type || 'application/octet-stream' });
                    if (!navigator.canShare({ files: [f] })) { shut(); window.open(a.href, '_blank'); return; }
                    show(f.name + ' hazır.');
                    btn('Kaydet / Paylaş', 'btn', function () { navigator.share({ files: [f] }).then(shut, function () { }); });
                    btn('Kapat', 'btn secondary', shut);
                });
            }).catch(function () { show('Dosya indirilemedi. Lütfen tekrar deneyin.'); btn('Kapat', 'btn secondary', shut); });
        });
    }
})();
