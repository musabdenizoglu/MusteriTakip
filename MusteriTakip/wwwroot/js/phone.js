/* Müşteri Takip — telefonda uygulama davranışı (yalnız telefon görünümünde yüklenir, bkz. _PhoneAssets.cshtml).
   Yakınlaştırmayı kapatma, pencere açıkken arkayı sabitleme, klavye, tema rengi, fotoğrafta iki parmakla büyütme, aşağı çekince yenileme,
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

    // ---- Admin Paneli: sayfa parmak değdiği anda istenir, tıklama parmak kalkınca olur; aradaki süre bekleme olmaktan çıkar ----
    // Kopya yalnız 5 sn geçerlidir (SettingsController.Index); her dokunuşta yeniden istenir. Yetişmezse sayfa her zamanki gibi açılır.
    d.addEventListener('touchstart', function (e) {
        var a = e.target.closest && e.target.closest('.mb-tabbar a[href], .m-tabbar a[href]');
        if (!a || e.touches.length > 1 || !/^\/settings(\/index)?\/?$/i.test(a.pathname) || a.pathname === location.pathname) return;
        fetch(a.href, { credentials: 'same-origin', cache: 'reload', headers: { 'X-On-Hazirlik': '1' } }).then(function (r) { return r.text(); }).catch(function () { });
    }, { passive: true });

    // ---- Yakınlaştırma ve arkadaki sayfa ----
    // iPhone Safari user-scalable=no ayarını dikkate almaz. Dokunuşlar (touchend / click) hiç engellenmez: art arda dokunma yutulmaz.
    // 3B önizleme ve fotoğraf penceresi kendi yakınlaştırmasını kendisi yapar, tarayıcınınkine ihtiyaç duymaz.
    var LAYER = '.confirm-modal.open, .mb-sheet.open, .img-modal.open, .lock-screen.open, .v3-ov, .setup-ov';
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

    // ---- Aşağı çekince kapanan pencereler: fotoğraf ve bütün açılır kartlar (.confirm-modal). Kutu parmağı izler;
    // far pikseli geçince bırakılınca kapanır, geçmezse yerine döner. İçerik kaydırılmışsa önce o başa döner. ----
    var PULL_IMG = 110, PULL_CARD = 250, PULL_SHEET = 90;
    function pullClose(m, boxSel, closeSel, far, dim, skip) {
        if (!m || m.__pull) return; m.__pull = true;
        var box = null, pull = null, leaving = 0, tidy = 0;
        var css = function (el, k, v) { if (v) el.style.setProperty(k, v, 'important'); else el.style.removeProperty(k); };
        var place = function (y, ms) {
            if (!box) return;
            clearTimeout(tidy);
            css(box, 'transition', ms ? 'transform ' + ms + 'ms ease-out' : 'none');
            css(m, 'transition', ms ? 'background-color ' + ms + 'ms ease-out' : 'none');
            css(box, 'transform', y ? 'translateY(' + y + 'px)' : '');
            css(m, 'background-color', y ? 'rgba(0,0,0,' + (dim * Math.max(0, 1 - y / 450)).toFixed(3) + ')' : '');
            if (!y) tidy = setTimeout(function () { css(box, 'transition', ''); css(m, 'transition', ''); }, ms);   // kartın kendi geçişleri (yükseklik vb.) geri gelsin
        };
        m.addEventListener('touchstart', function (e) {
            if (pull && pull.on) place(0, 180);   // ikinci parmak değdi: çekme bırakılır (fotoğrafta büyütme çalışır)
            pull = null;
            if (leaving || e.touches.length !== 1 || e.target.closest(closeSel) || skip(e.target)) return;
            for (var el = e.target; el && el !== m; el = el.parentElement) if (el.scrollTop > 0) return;
            box = m.querySelector(boxSel); if (!box) return;   // kartın içi yenilenmiş olabilir (ödemede müşteri seçilince): her seferinde bulunur
            pull = { x: e.touches[0].clientX, y: e.touches[0].clientY, dy: 0, on: false };
        }, { passive: true });
        m.addEventListener('touchmove', function (e) {
            if (!pull || e.touches.length !== 1) return;
            var dx = e.touches[0].clientX - pull.x, dy = e.touches[0].clientY - pull.y;
            if (!pull.on) {
                if (!e.cancelable) { pull = null; return; }   // tarayıcı kaydırmaya başladı
                if (Math.abs(dx) + Math.abs(dy) < 6) { if (dy > Math.abs(dx)) e.preventDefault(); return; }   // iPhone ilk harekette karar verir: kart esnemesin
                if (dy <= Math.abs(dx)) { pull = null; return; }   // yana ya da yukarı hareket
                pull.on = true;
            }
            if (e.cancelable) e.preventDefault();
            pull.dy = Math.max(0, dy); place(pull.dy, 0);
        }, NP);
        m.addEventListener('touchend', function () {
            var p = pull; pull = null;
            if (!p || !p.on) return;
            if (p.dy < far) { place(0, 180); return; }
            place(window.innerHeight, 180);
            leaving = setTimeout(function () {
                leaving = 0; (m.querySelector(closeSel) || m).click();   // ✕ yoksa (soru kartı, dönem raporu) boş alana dokunulmuş gibi kapanır
                if (!m.classList.contains('open')) place(0, 0);
                else if (!m.hasAttribute('data-standalone') || d.querySelector('#mtAskModal.open')) place(0, 180);   // kapanmadı (kaydedilmemiş değişiklik soruldu): kart yerine döner
                // ayrı sayfa olarak açılan kart, önceki sayfaya dönerken yeniden görünmesin
            }, 180);
        });
        m.addEventListener('touchcancel', function () { if (pull && pull.on) place(0, 180); pull = null; });
        window.addEventListener('pageshow', function (e) { if (e.persisted) place(0, 0); });   // geri / ileri ile dönülünce kart yerinde olsun
    }
    // Büyütülmüş fotoğrafta çalışmaz: orada tek parmak resmin içinde gezdirir
    var im = $('imgModal');
    if (stage && im) pullClose(im, '.modal-inner', '.modal-close', PULL_IMG, 0.72, function () { return stage.classList.contains('zoomed'); });
    // Büyütülmüş ekstre önizlemesinde (statement.js .stmt-zoomed) de tek parmak gezdirir.
    // Kartlar sayfaya sonradan eklenir (site.js mountModal). Yazılan kutuda imleç, açılan listede liste kaydırılır.
    var busy = function (t) {
        var a = d.activeElement;
        return !!t.closest('[role=listbox], .stmt-zoomed') || (!!a && a.matches('input, textarea, select, [contenteditable=true]') && a.contains(t));
    };
    var wirePull = function () {
        d.querySelectorAll('.confirm-modal').forEach(function (m) { pullClose(m, '.confirm-card', '.x-close', PULL_CARD, 0.55, busy); });
        d.querySelectorAll('.mb-sheet').forEach(function (m) { pullClose(m, '.mb-sheet-card', '.x-close', PULL_SHEET, 0.5, busy); });   // seçim menüsü (mobile-pick.js)
    };
    wirePull(); new MutationObserver(wirePull).observe(d.body, { childList: true });

    // ---- Sayfayı aşağı çekip bırakınca yenileme (bütün telefon sayfaları) ----
    // Yalnız sayfa en üstteyken ve açık pencere yokken. Tarayıcının kendi çekip yenilemesi kapalıdır (phone.css): ikondan açılınca da aynı çalışsın.
    // Sayfadaki bir formda kaydedilmemiş değişiklik varsa önce sorulur.
    var PULL_PAGE = 130, ptr = d.createElement('div'), tug = null, edited = false, reloading = false;
    ptr.className = 'tel-ptr'; ptr.setAttribute('role', 'status');
    ptr.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M20 12a8 8 0 1 1-2.3-5.6"/><path d="M20 3v4.5h-4.5"/></svg>';
    d.body.appendChild(ptr);
    d.addEventListener('input', function (e) { if (e.isTrusted && e.target.closest('form[method=post]') && !e.target.closest('.confirm-modal, .lock-screen')) edited = true; }, true);
    window.addEventListener('submit', function () { edited = false; }, true);
    var tugTo = function (dy) {   // simge parmağın yarısı kadar iner, sınırda durur
        ptr.style.setProperty('--y', Math.min(dy, PULL_PAGE + 20) / 2 + 'px');
        ptr.style.setProperty('--r', dy / PULL_PAGE * 270 + 'deg');
        ptr.classList.toggle('ready', dy >= PULL_PAGE);
    };
    var tugEnd = function () { tug = null; ptr.classList.remove('on', 'ready'); };
    var refresh = function () {
        reloading = true; tug = null; ptr.classList.add('on', 'spin'); ptr.setAttribute('aria-label', 'Sayfa yenileniyor');
        location.replace(location.href.split('#')[0]);   // reload() değil: hatalı kayıttan sonra açılan sayfada form yeniden gönderilmesin
    };
    d.addEventListener('touchstart', function (e) {
        if (tug && tug.on) tugEnd();   // ikinci parmak değdi: vazgeçilir
        tug = null;
        var t = e.target;
        if (reloading || e.touches.length !== 1 || window.scrollY > 0 || d.querySelector(LAYER) || busy(t) || t.closest('input[type=range]')) return;
        for (var el = t; el && el !== d.body && el !== h; el = el.parentElement) if (el.scrollTop > 0) return;   // önce içteki liste başa döner
        tug = { x: e.touches[0].clientX, y: e.touches[0].clientY, dy: 0, on: false };
    }, { passive: true });
    d.addEventListener('touchmove', function (e) {
        if (!tug || e.touches.length !== 1) return;
        var dx = e.touches[0].clientX - tug.x, dy = e.touches[0].clientY - tug.y;
        if (!tug.on) {
            if (!e.cancelable || String(getSelection())) { tug = null; return; }   // tarayıcı kaydırıyor ya da yazı seçiliyor
            if (Math.abs(dx) + Math.abs(dy) < 6) { if (dy > Math.abs(dx)) e.preventDefault(); return; }
            if (dy <= Math.abs(dx)) { tug = null; return; }   // yana ya da yukarı hareket
            tug.on = true; ptr.classList.add('on');
        }
        if (e.cancelable) e.preventDefault();
        tug.dy = Math.max(0, dy); tugTo(tug.dy);
    }, NP);
    d.addEventListener('touchend', function () {
        var p = tug; if (!p) return;
        tugEnd();
        if (!p.on || p.dy < PULL_PAGE) return;
        if (!edited) { refresh(); return; }
        var q = 'Kaydedilmemiş değişiklikler var. Sayfa yenilensin mi?';
        if (window.mtAsk) window.mtAsk(q, { okLabel: 'Yenile', cancelLabel: 'Vazgeç', onOk: refresh });
        else if (window.confirm(q)) refresh();
    });
    d.addEventListener('touchcancel', tugEnd);
    window.addEventListener('pageshow', function (e) { if (e.persisted) { reloading = false; ptr.classList.remove('spin'); tugEnd(); } });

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
