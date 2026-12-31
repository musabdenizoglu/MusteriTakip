/* Müşteri Takip — tarayıcı tarafı: tema, canlı kur, resim sıkıştırma + filigran, form hesapları */

// Liste filtreleri için satır gizle/göster. site.css'te satırlara ID'li seçicilerle "display:grid !important"
// verildiğinden yalnızca hidden yetmez; HTML'deki gibi satır içi display:none !important kullanılır.
window.mtHide = function (el, hide) {
    el.hidden = !!hide;
    if (hide) el.style.setProperty('display', 'none', 'important'); else el.style.removeProperty('display');
};
// ---- periodSel: Dönem kutusu (_PeriodSelect) ----
// "y:2026" / "y:all" seçilince sayfa o yılla yeniden açılır. Hızlı süzme (bu ay, geçen ay, son 3 ay, son 6 ay) yüklü dönemin
// dışındaysa (ör. açık dönemdeyken "Geçen ay" = kapanmış yılın Aralık'ı) sayfa önce o yılla açılır, süzme ?per= ile sonra
// uygulanır; aralık kapanmış yıl ile sonraki yılı birlikte kapsıyorsa tüm yıllar açılır.
// Yüklü dönemin içindeyse sayfanın kendi süzmesi çalışır (bu dinleyici yakalama aşamasında önce çalışır).
window.mtQuickPer = /^(m[0136]|y[01])$/;
window.mtPerRange = function (p) {
    var d = new Date(), y = d.getFullYear(), mo = d.getMonth();
    if (p === 'm0') return [new Date(y, mo, 1), new Date(y, mo + 1, 1)];
    if (p === 'm1') return [new Date(y, mo - 1, 1), new Date(y, mo, 1)];
    if (p === 'm3') return [new Date(y, mo - 2, 1), new Date(y, mo + 1, 1)];
    if (p === 'm6') return [new Date(y, mo - 5, 1), new Date(y, mo + 1, 1)];
    if (p === 'y0') return [new Date(y, 0, 1), new Date(y + 1, 0, 1)];
    return [new Date(y - 1, 0, 1), new Date(y, 0, 1)];
};
(function () {
    // Süzmenin gerektirdiği yüklü dönem: '' açık dönem, '2025' kapanmış yıl, 'all' tüm yıllar
    function targetKey(v, closed) {
        var r = window.mtPerRange(v), sy = r[0].getFullYear(), ey = new Date(r[1] - 1).getFullYear();
        if (sy > closed) return '';
        if (ey <= closed && sy === ey) return String(sy);
        return 'all';
    }
    function go(e, year, per) {
        e.stopImmediatePropagation();
        var u = new URL(location.href);
        if (year) u.searchParams.set('year', year); else u.searchParams.delete('year');
        if (per) u.searchParams.set('per', per); else u.searchParams.delete('per');
        u.searchParams.delete('period');   // kasanın eski sunucu süzmesi (?period=) yeni yılda kalmasın
        location.href = u.toString();
    }
    function remember(per) {
        var u = new URL(location.href);
        if (per) u.searchParams.set('per', per); else u.searchParams.delete('per');
        history.replaceState(history.state, '', u);
    }
    document.addEventListener('change', function (e) {
        var s = e.target;
        if (!s || !s.matches || !s.matches('select[data-period-sel]')) return;
        var v = s.value, key = s.dataset.key || '', closed = parseInt(s.dataset.closed, 10);
        if (v.indexOf('y:') === 0) return go(e, v.slice(2), null);
        if (!v) { if (key) return go(e, '', null); remember(''); return; }
        if (!isNaN(closed) && key !== 'all') {
            var target = targetKey(v, closed);
            if (target !== key) return go(e, target, v);
        }
        remember(v);
    }, true);
    // ?per= ile açıldıysa sayfanın süzmesi de çalışsın
    document.addEventListener('DOMContentLoaded', function () {
        document.querySelectorAll('select[data-period-sel]').forEach(function (s) {
            if (window.mtQuickPer.test(s.value)) s.dispatchEvent(new Event('change', { bubbles: true }));
        });
    });
})();
(function () {
    'use strict';
    var $ = function (s, r) { return (r || document).querySelector(s); };
    var $$ = function (s, r) { return Array.prototype.slice.call((r || document).querySelectorAll(s)); };
    var trNum = function (v, d) { return (Number(v) || 0).toLocaleString('tr-TR', { minimumFractionDigits: d, maximumFractionDigits: d }); };
    var money = function (v) { return trNum(v, 2) + ' $'; };
    var tl = function (v) { return trNum(v, 2) + ' ₺'; };
    var num = function (el) { if (!el) return null; var s = String(el.value).trim().replace(',', '.'); if (s === '') return null; var n = parseFloat(s); return isNaN(n) ? null : n; };
    var store = {
        get: function (k) { try { return localStorage.getItem(k); } catch (e) { return null; } },
        set: function (k, v) { try { localStorage.setItem(k, v); } catch (e) { } }
    };

    // ---------------- Görünüm: koyu mod, menü, tema, yazı boyutu ----------------
    var html = document.documentElement;
    // Koyu / açık görünüm (üst çubuktaki ay/güneş düğmesi)
    var MOON = '<svg viewBox="0 0 24 24"><path d="M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5z"></path></svg>';
    var SUN = '<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"/></svg>';
    var modeBtn = $('#modeBtn'), fmMode = $('#fmMode');
    function syncModeBtn() {
        var dark = html.getAttribute('data-theme') === 'dark';
        if (modeBtn) modeBtn.innerHTML = dark ? SUN : MOON;
        if (fmMode) { fmMode.innerHTML = dark ? SUN : MOON; fmMode.title = dark ? 'Açık görünüme geç' : 'Koyu görünüme geç'; }
    }
    function toggleMode() {
        var dark = html.getAttribute('data-theme') !== 'dark';
        html.setAttribute('data-theme', dark ? 'dark' : 'light');
        store.set('mt_mode', dark ? 'dark' : 'light');
        syncModeBtn();
    }
    syncModeBtn();
    if (modeBtn) modeBtn.addEventListener('click', toggleMode);
    if (fmMode) fmMode.addEventListener('click', toggleMode);

    // Sol menü: daralt / genişlet (HTML: fmBurger, mt_fmcol)
    var burger = $('#fmBurger');
    if (burger) {
        burger.title = html.classList.contains('fm-col') ? 'Menüyü aç' : 'Menüyü daralt';
        burger.addEventListener('click', function () {
            var c = html.classList.toggle('fm-col');
            burger.title = c ? 'Menüyü aç' : 'Menüyü daralt';
            store.set('mt_fmcol', c ? '1' : '0');
        });
    }
    // ---- Sol menü geçişleri (HTML: fmLayoutJs) ----
    // HTML tek sayfadır: menüye tıklayınca sadece sınıflar değişir, CSS geçişleri ve nabız boşta olan sayfada
    // akıcı oynar. Burada tıklama yeni sayfa açar; animasyon yeni sayfa yüklenirken oynarsa tarayıcı meşgul
    // olduğundan kare atlar (takılır). Bu yüzden: menünün yeni durumu HTML'deki gibi HEMEN bu sayfada uygulanır,
    // hedef sayfa aynı anda arka planda hazırlanır (destekleyen tarayıcılarda önceden çizilir) ve animasyon
    // bitince açılır — yeni sayfa menüyü zaten son hâliyle gösterir.
    var FM_PULSE_MS = 420, FM_KID_MS = 220;
    var fmSideEl = $('#fmSide'), fmLeaving = false, fmReady = {};
    var fmMarks = $$('#fmSide .fm-item[data-k], #fmSide .fm-kid'), fmGrps = $$('#fmSide .fm-grp');
    var fmOrig = fmMarks.concat(fmGrps).map(function (el) { return [el, el.className]; });
    function fmPrepare(url) {
        if (!url || fmReady[url]) return; fmReady[url] = 1;
        try {
            if (window.HTMLScriptElement && HTMLScriptElement.supports && HTMLScriptElement.supports('speculationrules')) {
                var s = document.createElement('script'); s.type = 'speculationrules';
                s.textContent = JSON.stringify({ prerender: [{ source: 'list', urls: [url] }] });
                document.head.appendChild(s);
            } else {
                var l = document.createElement('link'); l.rel = 'prefetch'; l.href = url; document.head.appendChild(l);
            }
        } catch (e) { }
    }
    // Form gönderilince önceden hazırlanan sayfalar eskir (yeni kayıt onlarda yok): atılır, yoksa kayıttan sonra
    // tarayıcı güncel sayfa yerine eski kopyayı açabiliyor.
    window.addEventListener('submit', function () {
        $$('script[type="speculationrules"], link[rel="prefetch"]', document.head).forEach(function (x) { x.remove(); });
        fmReady = {};
    }, true);
    function fmSetState(onKey, openGrp) {
        fmMarks.forEach(function (el) { el.classList.toggle('on', el.dataset.k === onKey); });
        fmGrps.forEach(function (g) { g.classList.toggle('open', g === openGrp); });
    }
    function fmGo(url, onKey, openGrp, wait) {
        if (fmLeaving) return; fmLeaving = true;
        fmPrepare(url);
        // Yeni sayfa ilk çizildiğinde tarayıcı farenin nerede olduğunu henüz bilmez; üzerine gelinmiş (sağa kaymış)
        // buton önce eski yerine döner, sonra tekrar kayar (yazı git-gel yapar). Bu yüzden farenin altındaki öğe
        // saklanır, yeni sayfa onu ilk kareden "üzerine gelinmiş" çizer (bkz. _Layout.cshtml "fmHoverKeep").
        try {
            var hovEls = $$('#fmSide .fm-item, #fmSide .fm-ghead, #fmSide .fm-kid');
            var hi = hovEls.findIndex(function (el) { return el.matches(':hover'); });
            if (hi >= 0) sessionStorage.setItem('mt_fmhov', JSON.stringify({ i: hi, t: Date.now() }));
        } catch (e) { }
        fmSetState(onKey, openGrp);
        setTimeout(function () { location.href = url; }, wait);
    }
    function fmPulse(t) {
        var el = t.classList.contains('fm-ghead') ? t.parentNode : t;
        el.classList.remove('pulse'); void el.offsetWidth; el.classList.add('pulse');
        setTimeout(function () { el.classList.remove('pulse'); }, 520);
    }
    function fmPlainClick(e) { return e.button === 0 && !e.ctrlKey && !e.metaKey && !e.shiftKey && !e.altKey; }
    if (fmSideEl) {
        // Hedef sayfayı fareyle üzerine gelince / basınca hazırlamaya başla
        var fmHrefOf = function (t) { if (t.classList.contains('fm-ghead')) return html.classList.contains('fm-col') ? t.dataset.href : ''; return t.dataset.href || (t.tagName === 'A' && !t.hasAttribute('data-modal') ? t.href : ''); };
        ['pointerdown', 'mouseover'].forEach(function (ev) {
            fmSideEl.addEventListener(ev, function (e) {
                var t = e.target.closest('.fm-item, .fm-ghead, .fm-kid, .fm-logo'); if (!t) return;
                var u = fmHrefOf(t);
                if (ev === 'mouseover') { clearTimeout(t._fmHov); t._fmHov = setTimeout(function () { if (t.matches(':hover')) fmPrepare(u); }, 120); }
                else fmPrepare(u);
            });
        });
        fmSideEl.addEventListener('click', function (e) {
            var t = e.target.closest('.fm-item, .fm-ghead, .fm-kid, .fm-logo'); if (!t) return;
            if (fmLeaving) { e.preventDefault(); return; }
            if (t.classList.contains('fm-ghead')) {
                // Grup başlığı: sayfa değiştirmez, yalnızca alt menüyü aç/kapat; sayfaya alt menüden seçilerek gidilir.
                // Menü daraltılmışsa alt menü görünmediğinden grubun ilk sayfasına gidilir.
                var g = t.parentNode, col = html.classList.contains('fm-col');
                fmPulse(t);
                if (col) {
                    var first = g.querySelector('.fm-kid');
                    fmGo(t.dataset.href, first ? first.dataset.k : null, null, FM_PULSE_MS);
                } else g.classList.toggle('open');
                return;
            }
            if (t.tagName !== 'A' || !fmPlainClick(e)) { if (t.classList.contains('fm-item')) fmPulse(t); return; }
            if (t.hasAttribute('data-modal')) { fmPulse(t); return; } // Yeni Sipariş: pencere açılır, sayfa değişmez
            e.preventDefault();
            if (t.classList.contains('fm-kid')) { fmGo(t.href, t.dataset.k, t.closest('.fm-grp'), FM_KID_MS); return; }
            if (t.classList.contains('fm-logo')) { fmGo(t.href, 'home', null, FM_KID_MS); return; }
            fmPulse(t);
            fmGo(t.href, t.dataset.k || null, null, FM_PULSE_MS);
        });
        // Geri tuşuyla bu sayfaya dönülürse (tarayıcı önbelleği) menüyü sayfanın asıl durumuna döndür
        window.addEventListener('pageshow', function (e) {
            if (!e.persisted) return;
            fmLeaving = false;
            fmOrig.forEach(function (x) { x[0].className = x[1]; });
        });
    }
    // Düzenlenip kaydedilen siparişin satırı kısa süre yeşil yanar.
    // Renk satırın kendi arka planına satır içi !important olarak yazılır (bazı tablolarda arka plan
    // stil dosyasında !important). Satırın asıl zemini (renk/geçiş) yeşilin altında korunur.
    // Söndürme adım adım JS ile yapılır; CSS'teki hareket azaltma kuralı geçiş/animasyonları sıfırlıyor.
    // Başarı mesajı ve satır vurgusu tek bir zamanlayıcıyla birlikte söner: aynı anda başlar, aynı anda biter.
    var OPEN_AFTER = 450;   // yeni müşteri: Yeni Sipariş kartı kayıttan bu kadar (ms) sonra açılır, vurgu arkada sönmeye devam eder
    var OK_DUR = 2200, OK_HOLD = 0.45;   // toplam süre; ilk %45 tam görünür, sonra söner
    function okAlpha(p) { return p < OK_HOLD ? 1 : 1 - Math.pow((p - OK_HOLD) / (1 - OK_HOLD), 2); }   // yumuşak sönüş
    function okRun(dur, frame, end) {
        var t0 = performance.now();
        (function step(now) {
            var p = Math.min(1, ((now || t0) - t0) / dur);
            if (p >= 1) { end(); return; }
            frame(okAlpha(p)); requestAnimationFrame(step);
        })();
    }
    // Satır tamamen görünüyor mu: hem ekranda hem de içinde kaydığı liste kutusunda (ör. Kasa, Müşteriler)
    function rowInView(r) {
        var b = r.getBoundingClientRect();
        if (b.top < 0 || b.bottom > window.innerHeight) return false;
        for (var p = r.parentElement; p && p !== document.body; p = p.parentElement) {
            if (p.scrollHeight <= p.clientHeight || !/auto|scroll/.test(getComputedStyle(p).overflowY)) continue;
            var pb = p.getBoundingClientRect();
            if (b.top < pb.top - 1 || b.bottom > pb.bottom + 1) return false;
        }
        return true;
    }
    // Balon "Ana Sayfaya Dön" butonuyla aynı hizada: yüksekliği butona eşitlenir, dikeyde ortalanır
    function placeTop(el) {
        var back = $$('.back-pair, #backHomeBtn, .panel-back').filter(function (b) { return b.offsetParent !== null; })[0];
        if (!back) return;
        var br = back.getBoundingClientRect();
        if (br.top < 0 || br.bottom > window.innerHeight) { el.style.minHeight = el.style.top = ''; return; }   // düğme ekranda değil: standart yer
        el.style.minHeight = br.height + 'px';
        el.style.top = Math.round(br.top + (br.height - el.offsetHeight) / 2) + 'px';
    }
    // "Geri al" balonu ile diğer balonlar aynı yerde açılır: yenisi gelince eskisi kalkar
    function dropUndo() { var u = document.getElementById('undoBar'); if (u) u.remove(); }
    // Betikten balon açar. kind: 'ok' (yeşil, varsayılan) | 'del' (silindi, kırmızı) | 'err' (hata, kırmızı)
    // rec: balonla birlikte yeşil yanacak satır(lar) — data-rec değeri ya da dizisi (isteğe bağlı)
    window.mtFlash = function (msg, kind, rec) {
        $$('.flash.ok, .flash.err').forEach(function (x) { x.remove(); });
        var bad = kind === 'err', f = document.createElement('div');
        f.className = 'flash ' + (bad ? 'err' : kind === 'del' ? 'ok del' : 'ok');
        f.setAttribute('role', bad ? 'alert' : 'status'); f.textContent = msg;
        document.body.appendChild(f);   // açık pencerelerin de üstünde görünsün
        if (bad) window.mtErrPulse(f); else window.mtOkPulse(f, rec);
    };
    // id: tek data-rec değeri ya da dizi (toplu işlem: birden çok satır birlikte yanar)
    // done: vurgu başladıktan OPEN_AFTER ms sonra çağrılır (isteğe bağlı)
    window.mtOkPulse = function (flash, id, done) {
        var parts = [];
        // Satır(lar): renk satırın kendi arka planına satır içi !important olarak yazılır (bazı tablolarda
        // arka plan stil dosyasında !important); satırın asıl zemini yeşilin altında korunur.
        var ids = [].concat(id || []);
        var rows = ids.length ? $$(ids.map(function (x) { return '[data-rec="' + x + '"]'; }).join(',')) : [];
        var vis = rows.filter(function (r) { return r.offsetParent !== null; });
        function show() { if (vis[0] && vis[0].isConnected && !vis.some(rowInView)) vis[0].scrollIntoView({ block: 'center' }); }
        show();
        // Kapanan pencere odağı düğmeye geri verirken sayfayı oraya kaydırabiliyor: hemen ardından yeniden bakılır
        setTimeout(function () { show(); if (flash && flash.isConnected) placeTop(flash); }, 30);
        // Renk "Sipariş güncellendi" mesajının zemininden (mvc.css --ok-rgb / --ok-a) alınır
        var rs = getComputedStyle(document.documentElement);
        var rgb = rs.getPropertyValue('--ok-rgb').trim() || '200, 234, 214', A = parseFloat(rs.getPropertyValue('--ok-a')) || 1;
        rows.forEach(function (r) {
            r.style.removeProperty('background-image');
            var img = getComputedStyle(r).backgroundImage, base = img && img !== 'none' ? ', ' + img : '';
            parts.push({
                frame: function (a) { var c = 'rgba(' + rgb + ',' + (A * a).toFixed(3) + ')'; r.style.setProperty('background-image', 'linear-gradient(' + c + ',' + c + ')' + base, 'important'); },
                end: function () { r.style.removeProperty('background-image'); }
            });
        });
        // Mesaj: ekranın üstünde balon (mvc.css .flash.ok); yer kaplamaz, satırla birlikte solup hafif yukarı kayar
        if (flash) {
            dropUndo(); placeTop(flash);
            parts.push({
                frame: function (a) { flash.style.opacity = a; flash.style.transform = 'translate(-50%,' + (-8 * (1 - a)).toFixed(1) + 'px)'; },
                end: function () { flash.remove(); }
            });
        }
        if (done) setTimeout(done, parts.length ? OPEN_AFTER : 0);
        if (!parts.length) return;
        // Satırla eşleşmeyen mesajlar (ör. "Fiyatlar kaydedildi") okunabilsin diye daha uzun kalır
        okRun(rows.length ? OK_DUR : 4000, function (a) { parts.forEach(function (x) { x.frame(a); }); }, function () { parts.forEach(function (x) { x.end(); }); });
    };
    window.mtOkPulse(document.querySelector('.flash.ok'), document.body.dataset.editedRec, openAfter);
    // Yeni müşteri: vurgu başladıktan kısa süre sonra Yeni Sipariş penceresi açılır (bu arada başka pencere açıldıysa açılmaz)
    function openAfter() {
        var a = document.querySelector('a[data-open-after]'); if (!a) return;
        if (!document.querySelector('.confirm-modal.open')) a.click();
        a.remove();
    }

    // Klasik silme sonrası sayfayla gelen "Geri al" balonu
    if (document.getElementById('undoBar')) placeTop(document.getElementById('undoBar'));

    // Hata balonu (mvc.css .flash.err): yukarıdan kayarak açılır, metnin uzunluğuna göre birkaç saniye kalır,
    // sonra solup yukarı kayarak kapanır. Tıklayınca hemen kapanır. Sayfayı kaydırmaz, yer kaplamaz.
    window.mtErrPulse = function (flash) {
        if (!flash || flash.dataset.pulse) return;
        flash.dataset.pulse = '1';
        dropUndo();
        var IN = 260, OUT = 420, hold = Math.min(6000, 3000 + 30 * (flash.textContent || '').trim().length);
        var t0 = performance.now(), closing = 0, done = false;
        function set(a, y) { flash.style.opacity = a.toFixed(3); flash.style.transform = 'translate(-50%,' + y.toFixed(1) + 'px)'; }
        function ease(p) { return 1 - Math.pow(1 - p, 3); }
        set(0, -14);
        flash.addEventListener('click', function () { if (!closing) closing = performance.now(); });
        (function step(now) {
            if (done) return;
            now = now || t0;
            if (!closing && now - t0 >= IN + hold) closing = now;
            if (closing) {
                var q = Math.min(1, (now - closing) / OUT);
                set(1 - q * q, -10 * q);
                if (q >= 1) { done = true; flash.remove(); return; }
            } else {
                var p = Math.min(1, (now - t0) / IN), e = ease(p);
                set(e, -14 * (1 - e));
            }
            requestAnimationFrame(step);
        })();
    };
    window.mtErrPulse(document.querySelector('.home-content > .flash.err'));
    // Kullanıcı menüsü (sağ üst)
    var fmUser = $('#fmUser');
    if (fmUser) {
        fmUser.addEventListener('click', function (e) { if (e.target.closest('form')) return; fmUser.classList.toggle('open'); });
        document.addEventListener('click', function (e) { if (!fmUser.contains(e.target)) fmUser.classList.remove('open'); });
    }
    // Yedek durumu çipi (HTML: renderBkChip) — bu tarayıcıda ya da programda (sunucu: data-last) alınan son yedek
    var bk = $('#bkChip');
    function lastBackup() { return Math.max(Number(store.get('mt_last_backup')) || 0, bk ? Number(bk.dataset.last) || 0 : 0); }
    window.mtLastBackup = lastBackup;
    function renderBkChip() {
        if (!bk) return;
        var last = lastBackup(), age = Date.now() - last, days = Math.floor(age / 86400000), t, cls = '';
        if (!last) { t = 'hiç alınmadı'; cls = 'bad'; }
        else if (age < 3600000) t = 'az önce';
        else if (age < 86400000) t = 'bugün';
        else { t = days + ' gün önce'; cls = days >= 4 ? 'bad' : 'warn'; }
        $('#bkChipT').textContent = t; bk.className = 'bk-chip ' + cls;
        bk.title = last ? 'Son yedek: ' + new Date(last).toLocaleString('tr-TR') + ' — tıklayınca şimdi yedek alır' : 'Henüz yedek alınmadı — tıklayınca şimdi yedek alır';
    }
    $$('a[href*="/Backup/Export"]').forEach(function (a) { if (a !== bk) a.addEventListener('click', function () { if (window.mtBackup) window.mtBackup.markDone(); else store.set('mt_last_backup', String(Date.now())); setTimeout(renderBkChip, 50); }); });
    window.mtRenderBkChip = renderBkChip;
    renderBkChip();
    // Yedek onay penceresi (HTML: bk-pop) — çipe tıklayınca çipin altında açılır; açılış/kapanış site.css'teki
    // .bk-pop → .bk-pop.open geçişiyle olur (yukarıdan 14px kayarak belirme, 0,18 sn).
    if (bk) (function () {
        var pop = null;
        function close() { if (!pop) return; var x = pop; pop = null; x.classList.remove('open'); setTimeout(function () { x.remove(); }, 200); }
        function open() {
            if (pop) { close(); return; }
            var last = lastBackup();
            pop = document.createElement('div'); pop.className = 'bk-pop'; pop.setAttribute('role', 'dialog'); pop.setAttribute('aria-label', 'Yedek onayı');
            pop.innerHTML = '<div class="bk-pop-t">Şimdi yedek alınsın mı?</div><div class="bk-pop-s">' + (last ? 'Son yedek: ' + new Date(last).toLocaleString('tr-TR') : 'Henüz yedek alınmadı.') + '</div><div class="bk-pop-a"><button type="button" class="btn secondary" id="bkPopNo">Vazgeç</button><button type="button" class="btn" id="bkPopYes" aria-expanded="false" aria-controls="bkPopPick">Yedek Al</button></div>' +
                // "Yedek al"a basınca aşağı doğru açılan seçim: resimli / resimsiz
                '<div class="bk-pop-pick" id="bkPopPick" aria-hidden="true"><div class="bk-pop-pick-in">' +
                '<button type="button" class="btn" data-bk-img="true" tabindex="-1">Fotoğraflarla</button>' +
                '<button type="button" class="btn" data-bk-img="false" tabindex="-1">Fotoğrafsız, küçük dosya</button></div></div>';
            document.body.appendChild(pop);
            var r = bk.getBoundingClientRect(), w = Math.min(290, window.innerWidth - 24);
            pop.style.width = w + 'px';
            pop.style.top = (r.bottom + 8) + 'px';
            pop.style.left = Math.max(12, Math.min(r.right - w, window.innerWidth - w - 12)) + 'px';
            requestAnimationFrame(function () { if (pop) pop.classList.add('open'); });
            $('#bkPopNo').addEventListener('click', close);
            var pick = $('#bkPopPick', pop), yes = $('#bkPopYes', pop);
            yes.addEventListener('click', function () {
                var on = !pick.classList.contains('open'), inner = pick.firstElementChild;
                pick.classList.toggle('open', on); pick.setAttribute('aria-hidden', on ? 'false' : 'true');
                yes.setAttribute('aria-expanded', on ? 'true' : 'false');
                $$('button', pick).forEach(function (b) { b.tabIndex = on ? 0 : -1; });
                // Odak animasyon bittikten sonra verilir (ortada verilince akış takılıyordu)
                if (on) inner.addEventListener('transitionend', function te(ev) {
                    if (ev.target !== inner || ev.propertyName !== 'transform') return;
                    inner.removeEventListener('transitionend', te);
                    var f = $('button', pick); if (f && pop && pick.classList.contains('open')) f.focus({ preventScroll: true });
                });
            });
            pick.addEventListener('click', function (e) {
                var b = e.target.closest('[data-bk-img]'); if (!b) return;
                var noImg = b.dataset.bkImg === 'false';
                close();
                // Ayarlar → Yedekleme'de klasör seçildiyse oraya yazılır, yoksa İndirilenler'e iner (sayfa değişmez)
                if (window.mtBackup) { window.mtBackup.now(false, noImg); return; }
                store.set('mt_last_backup', String(Date.now())); setTimeout(renderBkChip, 50);
                location.href = bk.href + (noImg ? (bk.href.indexOf('?') < 0 ? '?' : '&') + 'images=false' : '');
            });
            $('#bkPopYes').focus();
        }
        bk.addEventListener('click', function (e) { e.preventDefault(); e.stopPropagation(); open(); });
        document.addEventListener('mousedown', function (e) { if (pop && !e.target.closest('.bk-pop') && !e.target.closest('#bkChip')) close(); });
        document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && pop) { e.stopPropagation(); close(); } }, true);
        window.addEventListener('resize', close);
    })();
    // Sayfaya giden düğmeler (✎ düzenle vb.): <button data-href="..."> — HTML'deki düğme görünümü korunur
    document.addEventListener('click', function (e) {
        var b = e.target.closest('button[data-href]');
        if (b && !b.closest('#fmSide') && !b.hasAttribute('data-modal')) { e.preventDefault(); e.stopPropagation(); location.href = b.dataset.href; }
    }, true);
    // İçerik alanı pencereyi doldursun, yalnızca liste kaysın (HTML: fitKasaHeight)
    function fitKasaHeight() {
        var hc = $('.home-content'); if (!hc) return;
        if (window.innerWidth <= 760) { hc.style.height = ''; hc.style.maxHeight = ''; return; }
        var avail = Math.max(420, window.innerHeight - hc.getBoundingClientRect().top - window.scrollY - 16) + 'px';
        hc.style.maxHeight = avail;
        hc.style.height = (hc.classList.contains('kasa-mode') || hc.classList.contains('exp-mode') || hc.classList.contains('cust-mode')) ? avail : '';
    }
    // Özet kutuları: rakamlar sığmazsa sütun sayısını azalt (HTML: fitStats)
    function fitStats() {
        $$('.kasa-stats').forEach(function (box) {
            if (!box.offsetParent) return;
            var full = box.classList.contains('cust-stats') ? [null, 'cols-1'] : [null, 'cols-2', 'cols-1'];
            for (var i = 0; i < full.length; i++) {
                box.classList.remove('cols-2', 'cols-1');
                if (full[i]) box.classList.add(full[i]);
                var overflow = $$('.amount', box).some(function (a) {
                    var cell = a.parentElement, cs = getComputedStyle(cell);
                    return a.scrollWidth > cell.clientWidth - (parseFloat(cs.paddingLeft) + parseFloat(cs.paddingRight)) + 0.5;
                });
                if (!overflow) break;
            }
        });
    }
    // Özet kutularının sol simgesi (HTML'de JS ile eklenir): Ciro, Tahsilat, Gider, diğerleri cüzdan
    (function () {
        var I = ['<path d="M3 17l6-6 4 4 8-8"/><path d="M15 7h6v6"/>', '<rect x="2" y="6" width="20" height="13" rx="2"/><circle cx="12" cy="12.5" r="2.5"/>', '<path d="M3 7l6 6 4-4 8 8"/><path d="M15 17h6v-6"/>', '<path d="M3 7h16a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/><path d="M3 7l12-4v4"/>'];
        var BY = { 'Ciro': 0, 'Tahsilat': 1, 'Gider': 2 };
        $$('.kasa-stat').forEach(function (el) {
            if ($('.kt-ico', el)) return;
            var lb = ($('.label', el) || {}).textContent || '';
            var grp = el.closest('.kasa-gold-stats') || el.classList.contains('result') ? 3 : (BY[lb.trim()] !== undefined ? BY[lb.trim()] : 3);
            var sp = document.createElement('span'); sp.className = 'kt-ico';
            sp.innerHTML = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">' + I[grp] + '</svg>';
            el.insertBefore(sp, el.firstChild);
        });
    })();
    // ---- Liste sütun genişlikleri (HTML: measureRec, fitKasaCust, fitHistDesc, gider --tw) ----
    var cvs = document.createElement('canvas').getContext('2d');
    function textW(el) { var r = document.createRange(); r.selectNodeContents(el); return r.getBoundingClientRect().width; }
    function measureRec() {
        var wrap = $('#recordsList'); if (!wrap) return;
        wrap.style.removeProperty('--rmw'); wrap.style.removeProperty('--pw');
        var names = $$('.rec-model .mname', wrap);
        if (!names.length || !names[0].offsetParent) return;
        var cs = getComputedStyle(names[0]); cvs.font = cs.fontWeight + ' ' + cs.fontSize + ' ' + cs.fontFamily;
        var mw = 0; names.forEach(function (n) { mw = Math.max(mw, cvs.measureText((n.textContent || '').trim()).width); });
        wrap.style.setProperty('--rmw', Math.max(60, Math.min(300, Math.ceil(mw) + 4)) + 'px');
        var pw = 0; $$('.pc-in', wrap).forEach(function (el) { pw = Math.max(pw, el.offsetWidth); });
        if (pw) wrap.style.setProperty('--pw', pw + 'px');
    }
    function fitKasaCust() {
        var wrap = $('#kasaList'); if (!wrap || !wrap.offsetParent) return;
        wrap.style.removeProperty('--kcust');
        var w = 0; $$('.hist-row .cust', wrap).forEach(function (el) { var s = el.style, ws = s.getPropertyValue('white-space'), wp = s.getPropertyPriority('white-space'); s.setProperty('white-space', 'nowrap', 'important'); w = Math.max(w, textW(el)); if (ws) s.setProperty('white-space', ws, wp); else s.removeProperty('white-space'); });
        if (w) wrap.style.setProperty('--kcust', Math.min(Math.ceil(w) + 20, 280) + 'px');
        wrap.style.removeProperty('--kdesc');
        var dw = 0; $$('.hist-row .hist-desc', wrap).forEach(function (el) { dw = Math.max(dw, textW(el)); });
        wrap.style.removeProperty('--kamt');
        var aw = 0, amts = $$('.hist-row .hist-amount .amt-wrap', wrap);
        amts.forEach(function (el) { el.style.width = 'auto'; aw = Math.max(aw, el.scrollWidth, textW(el)); });
        amts.forEach(function (el) { el.style.removeProperty('width'); });
        if (aw) wrap.style.setProperty('--kamt', Math.ceil(aw) + 'px');
        wrap.style.setProperty('--kdesc', Math.max(60, Math.min(Math.ceil(dw) + 7, 420)) + 'px');
    }
    function fitHistDesc() {
        var hl = $('#historyList'), ds = hl ? $$('.hist-desc', hl) : [];
        if (ds.length && ds[0].offsetParent) {
            var cs = getComputedStyle(ds[0]); cvs.font = (cs.fontWeight || '600') + ' ' + cs.fontSize + ' ' + cs.fontFamily;
            var mw = 0;
            ds.forEach(function (d) {
                var dm = $('.desc-main', d), ps = dm ? [dm.textContent, ($('.desc-sub', d) || {}).textContent || ''] : [d.textContent || ''];
                ps.forEach(function (t, i) { mw = Math.max(mw, cvs.measureText(t.trim()).width * (i ? 0.82 : 1)); });
            });
            hl.style.setProperty('--dw', Math.max(60, Math.min(340, Math.ceil(mw) + 13)) + 'px');
        }
        $$('#historyList .hist-desc, #kasaList .hist-desc').forEach(function (el) {
            if (!el.offsetParent) return;
            el.style.fontSize = ''; el.style.whiteSpace = ''; el.style.lineHeight = ''; el.style.textOverflow = '';
            if ($('.desc-main', el)) { el.title = el.innerText.trim(); return; }
            var size = parseFloat(getComputedStyle(el).fontSize);
            while (el.scrollWidth > el.clientWidth + 0.5 && size > 11) { size -= 0.5; el.style.fontSize = size + 'px'; }
            if (el.scrollWidth > el.clientWidth + 0.5 && el.closest('#kasaList')) {
                el.style.whiteSpace = 'normal'; el.style.lineHeight = '1.15'; el.style.textOverflow = 'clip'; el.style.fontSize = '12px';
                if (el.scrollWidth > el.clientWidth + 0.5) el.style.fontSize = '11px';
            }
            el.title = el.textContent.trim();
        });
    }
    function fitExpType() {
        var wrap = $('#expenseList'); if (!wrap) return;
        var mw = 0; $$('.exp-type-in', wrap).forEach(function (el) { mw = Math.max(mw, el.offsetWidth); });
        wrap.style.setProperty('--tw', (mw ? mw + 2 : 0) + 'px');
    }
    function fitLists() { try { measureRec(); fitKasaCust(); fitHistDesc(); fitExpType(); } catch (e) { } }
    window.mtFitLists = fitLists;
    window.addEventListener('resize', function () { requestAnimationFrame(fitLists); });
    fitLists();
    if (document.fonts && document.fonts.ready) document.fonts.ready.then(fitLists);
    window.mtFit = function () { fitKasaHeight(); fitStats(); fitLists(); };
    window.addEventListener('resize', window.mtFit);
    window.mtFit();
    if (document.fonts && document.fonts.ready) document.fonts.ready.then(fitStats);
    // Kart küçültme (−) — HTML: "PANEL TASARIMI: kart küçültme"
    // Kimliği olan kartların (rapor kartları: id="rep-…") daraltma durumu tarayıcıda hatırlanır (mt_cardcol).
    // Raporlar sayfasında kart sunucudan yeniden çizilince reports.js mtCardMin(kart) ile düğmeyi yeniden ekler.
    function cardColSet() { try { return JSON.parse(localStorage.getItem('mt_cardcol') || '{}') || {}; } catch (e) { return {}; } }
    function cardMin(c) {
        if (c.querySelector(':scope > .card-min, :scope > .report-head > .card-min, :scope > .records-head > .card-min')) return;
        var key = c.id || null;
        var b = document.createElement('button'); b.type = 'button'; b.className = 'card-min';
        function paint() {
            var col = c.classList.contains('collapsed');
            b.textContent = col ? '+' : '−';
            b.title = col ? 'Kartı aç' : 'Kartı küçült';
            b.setAttribute('aria-expanded', col ? 'false' : 'true');
        }
        if (key && cardColSet()[key]) c.classList.add('collapsed');
        paint();
        b.addEventListener('click', function () {
            c.classList.toggle('collapsed'); paint();
            if (!key) return;
            var s = cardColSet();
            if (c.classList.contains('collapsed')) s[key] = 1; else delete s[key];
            try { localStorage.setItem('mt_cardcol', JSON.stringify(s)); } catch (e) { }
        });
        var hd = c.querySelector(':scope > .report-head, :scope > .records-head');
        if (hd) hd.insertBefore(b, hd.firstChild); else c.appendChild(b);
    }
    window.mtCardMin = cardMin;
    $$('.home-recent, .report-card').forEach(cardMin);
    // Ctrl+K: genel arama kutusuna odaklan
    document.addEventListener('keydown', function (e) {
        if ((e.ctrlKey || e.metaKey) && (e.key === 'k' || e.key === 'K')) { var g = $('#gsInput'); if (g) { e.preventDefault(); g.focus(); g.select(); } }
    });
    // ---------- GENEL ARAMA (HTML: "GENEL ARAMA" — yazdıkça açılan müşteri/sipariş listesi) ----------
    (function () {
        var inp = document.getElementById('gsInput'), pop = document.getElementById('gsPop'), form = document.getElementById('gSearch');
        if (!inp || !pop || !form) return;
        var data = null, loading = null, items = [], cur = -1;
        var detailsUrl = (form.getAttribute('action') || '/Customers').replace(/\/(Index)?$/, '') + '/Details/';
        function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
        // Türkçe küçük harf; Türkçe karakterler korunur ("sms" yazınca "ŞMS" bulunmaz)
        function norm(t) { return String(t == null ? '' : t).toLocaleLowerCase('tr-TR'); }
        // Virgülle ayrılmış terimler; kaydın hepsini içermesi gerekir
        function terms(v) { return norm(v).split(',').map(function (s) { return s.trim(); }).filter(Boolean); }
        function hl(text, qs) {
            var t = String(text == null ? '' : text), n = norm(t);
            if (n.length !== t.length) return esc(t);
            for (var k = 0; k < qs.length; k++) {
                var q = qs[k], i = n.indexOf(q);
                if (i >= 0) return esc(t.slice(0, i)) + '<mark>' + esc(t.slice(i, i + q.length)) + '</mark>' + esc(t.slice(i + q.length));
            }
            return esc(t);
        }
        function fdate(d) { var m = /^(\d{4})-(\d{2})-(\d{2})/.exec(d || ''); return m ? m[3] + '.' + m[2] + '.' + m[1] : ''; }
        function hasAll(hay, qs) { return qs.every(function (q) { return hay.indexOf(q) >= 0 || hay.indexOf(q.replace(/\s/g, '')) >= 0; }); }
        function money(v) { return (Number(v) || 0).toLocaleString('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + ' $'; }
        function load() {
            if (data) return Promise.resolve(data);
            if (!loading) loading = fetch(detailsUrl.replace(/Details\/$/, 'SearchData'), { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' })
                .then(function (r) { if (!r.ok) throw new Error(r.status); return r.json(); })
                .then(function (j) { var byId = {}; j.customers.forEach(function (c) { byId[c.id] = c; }); j.records.forEach(function (r) { r.c = byId[r.cid]; }); data = j; return j; })
                .catch(function (e) { loading = null; throw e; });
            return loading;
        }
        // Avatar rengi ve baş harfler: Helpers/Ui.cs AvColor / Initials ile aynı
        var AV = ['#2E6F5E', '#96661A', '#3A6EA5', '#9B4F96', '#B54E34', '#437833', '#6250D6', '#B23B6B', '#237582', '#7F6334'];
        function avColor(n) { var h = 0; n = String(n || ''); for (var k = 0; k < n.length; k++) h = (Math.imul(h, 31) + n.charCodeAt(k)) >>> 0; return AV[h % AV.length]; }
        function initials(n) { var p = String(n || '').trim().split(' ').filter(Boolean); return ((p[0] ? p[0].charAt(0) : '?') + (p.length > 1 ? p[p.length - 1].charAt(0) : '')).toLocaleUpperCase('tr'); }
        var RING = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true"><path d="M9 2.5h6l2 3-5 4-5-4z"/><circle cx="12" cy="15.5" r="6"/></svg>';
        function search(qs) {
            var cs = [], rs = [];
            data.customers.forEach(function (c) {
                // ad, kod, telefon (boşluklu/boşluksuz)
                var hay = norm([c.name, c.code, c.phone, String(c.phone || '').replace(/\s/g, '')].join(' '));
                if (hasAll(hay, qs)) cs.push({ type: 'c', c: c });
            });
            data.records.forEach(function (r) {
                if (!r.c) return;
                // model, sipariş kodu, not, müşteri adı/kodu, tarih ve değiştirme tarihi (gg.aa.yyyy ve yyyy-aa-gg)
                var hay = norm([r.model, r.code, r.note, r.c.name, r.c.code, fdate(r.date), r.date, r.edited].join(' '));
                if (hasAll(hay, qs)) rs.push({ type: 'r', c: r.c, r: r });
            });
            rs.sort(function (a, b) { return (b.r.date || '').localeCompare(a.r.date || '') || b.r.id - a.r.id; });
            return cs.slice(0, 8).concat(rs.slice(0, 14));
        }
        function render() {
            var q = terms(inp.value);
            if (!q.length) { pop.hidden = true; items = []; return; }
            if (!data) { load().then(render, function () { pop.innerHTML = '<div class="gs-empty">Arama verisi yüklenemedi.</div>'; pop.hidden = false; }); return; }
            items = search(q); cur = items.length ? 0 : -1;
            if (!items.length) { pop.innerHTML = '<div class="gs-empty">Sonuç bulunamadı.</div>'; pop.hidden = false; return; }
            var h = '', lastT = '';
            items.forEach(function (it, i) {
                if (it.type !== lastT) { h += '<div class="gs-h">' + (it.type === 'c' ? 'Müşteriler' : 'Siparişler') + '</div>'; lastT = it.type; }
                if (it.type === 'c') {
                    var sub = [it.c.code ? hl(it.c.code, q) : '', it.c.phone ? hl(it.c.phone, q) : ''].filter(Boolean).join(' · ') || 'Müşteri';
                    h += '<div class="gs-it" data-i="' + i + '"><span class="gs-ph gs-av" style="background:' + avColor(it.c.name) + '">' + esc(initials(it.c.name)) + '</span><span class="gs-t"><b>' + hl(it.c.name, q) + '</b><small>' + sub + '</small></span></div>';
                } else {
                    var r = it.r;
                    h += '<div class="gs-it" data-i="' + i + '">' + (r.image ? '<img src="' + esc(r.image) + '" alt="">' : '<span class="gs-ph">' + RING + '</span>') +
                        '<span class="gs-t"><b>' + hl(r.model || '(isimsiz)', q) + (r.code ? ' · ' + hl(r.code, q) : '') + '</b><small>' + hl(it.c.name, q) + ' · ' + hl(fdate(r.date), q) + (r.price != null ? ' · ' + money(r.price) : '') + '</small></span></div>';
                }
            });
            pop.innerHTML = h; pop.hidden = false; mark();
        }
        function mark() { pop.querySelectorAll('.gs-it').forEach(function (el) { el.classList.toggle('on', +el.dataset.i === cur); }); var on = pop.querySelector('.gs-it.on'); if (on) on.scrollIntoView({ block: 'nearest' }); }
        function go(i) {
            var it = items[i]; if (!it) return;
            pop.hidden = true; inp.value = ''; inp.blur();
            location.href = detailsUrl + it.c.id + (it.type === 'r' ? '#rec-' + it.r.id : '');
        }
        inp.addEventListener('input', render);
        inp.addEventListener('focus', function () { load().catch(function () { }); if (inp.value.trim()) render(); });
        inp.addEventListener('keydown', function (e) {
            if (e.key === 'ArrowDown') { e.preventDefault(); if (items.length) { cur = (cur + 1) % items.length; mark(); } }
            else if (e.key === 'ArrowUp') { e.preventDefault(); if (items.length) { cur = (cur - 1 + items.length) % items.length; mark(); } }
            else if (e.key === 'Enter') { e.preventDefault(); if (items.length) go(cur); }
            else if (e.key === 'Escape') { e.stopPropagation(); pop.hidden = true; inp.value = ''; inp.blur(); }
        });
        form.addEventListener('submit', function (e) { e.preventDefault(); });
        pop.addEventListener('mousedown', function (e) { var el = e.target.closest('.gs-it'); if (el) { e.preventDefault(); go(+el.dataset.i); } });
        document.addEventListener('mousedown', function (e) { if (!e.target.closest('#gSearch')) pop.hidden = true; });
    })();
    $$('[data-fs]').forEach(function (b) {
        if (b.tagName !== 'BUTTON') return;
        var cur = store.get('mt_fs') || 'n';
        b.classList.toggle('active', b.dataset.fs === cur);
        b.addEventListener('click', function () {
            var f = b.dataset.fs;
            if (f === 'n') html.removeAttribute('data-fs'); else html.setAttribute('data-fs', f);
            store.set('mt_fs', f);
            $$('button[data-fs]').forEach(function (x) { x.classList.toggle('active', x === b); });
        });
    });

    // ---------------- Soru kartı (HTML: showConfirm / #confirmModal) ----------------
    // mtAsk(mesaj, { okLabel, cancelLabel, danger, onOk, onCancel }) — danger: geri alınamayan / silen işlem, onay düğmesi kırmızı; boş alana tıklama / Esc yalnızca kartı kapatır.
    window.mtAsk = function (msg, o) {
        o = o || {};
        var m = document.getElementById('mtAskModal');
        if (!m) {
            m = document.createElement('div'); m.className = 'confirm-modal'; m.id = 'mtAskModal';
            m.innerHTML = '<div class="confirm-card" role="dialog" aria-modal="true"><p id="mtAskMsg"></p><div class="confirm-actions">'
                + '<button class="btn secondary" id="mtAskNo" type="button"></button><button class="btn save-record" id="mtAskOk" type="button"></button></div></div>';
            m.addEventListener('click', function (e) { if (e.target === m) m.__close(); });
            window.addEventListener('keydown', function (e) {
                if (e.key === 'Escape' && m.classList.contains('open')) { e.preventDefault(); e.stopImmediatePropagation(); m.__close(); }
            }, true);
        }
        document.body.appendChild(m); // açık pencerelerin üstünde dursun
        m.querySelector('#mtAskMsg').textContent = msg;
        var ok = m.querySelector('#mtAskOk'), no = m.querySelector('#mtAskNo');
        ok.textContent = o.okLabel || 'Tamam';
        ok.className = o.danger || /(^|\s)sil$|boşalt$|kaldır$/i.test(ok.textContent) ? 'btn danger' : 'btn save-record';
        no.textContent = o.cancelLabel || 'Vazgeç';
        m.__close = function () { m.classList.remove('open'); };
        ok.onclick = function () { m.__close(); if (o.onOk) o.onOk(); };
        no.onclick = function () { m.__close(); if (o.onCancel) o.onCancel(); };
        m.classList.add('open');
        setTimeout(function () { ok.focus(); }, 30);
    };

    // Sayfa içi pencerelerin ✕ düğmesi: data-x-for ile gösterilen Vazgeç / Kapat düğmesiyle aynı işi yapar
    document.addEventListener('click', function (e) {
        var x = e.target.closest && e.target.closest('[data-x-for]'), b = x && document.getElementById(x.getAttribute('data-x-for'));
        if (b) b.click();
    });

    // Sipariş düzenlemesi kaydedilirken: Kasa listesinde en üste taşınsın mı?
    document.addEventListener('submit', function (e) {
        var f = e.target;
        if (!f.dataset || !f.dataset.bumpAsk || f.__bumpAsked) return;
        e.preventDefault(); e.stopPropagation();
        var go = function (v) { f.querySelector('[name="Bump"]').value = v ? 'true' : 'false'; f.__bumpAsked = true; f.requestSubmit(); };
        mtAsk('Güncellenen kayıt Kasa listesinde en üste taşınsın mı?', {
            okLabel: 'Evet, en üste taşı', cancelLabel: 'Hayır, yerinde kalsın',
            onOk: function () { go(true); }, onCancel: function () { go(false); }
        });
    }, true);

    // ---------------- Seçilenlerle ekstre: PDF (yazdırma penceresi) / JPG (önizleme) ----------------
    // HTML: runStatementPdf / drawStatementImage / showStmtPreview. Kasa sayfası kullanır.
    window.mtStmt = (function () {
        var toastT = 0;
        function el(id) { return document.getElementById(id); }
        function toast(msg) {
            var t = el('mtToast');
            if (!t) {
                t = document.createElement('div'); t.id = 'mtToast'; t.setAttribute('role', 'status'); t.setAttribute('aria-live', 'polite');
                t.style.cssText = 'position:fixed;left:50%;bottom:26px;transform:translateX(-50%);z-index:3000;background:#222;color:#fff;padding:12px 18px;border-radius:6px;font-size:.92rem;box-shadow:0 6px 20px rgba(0,0,0,.25);max-width:90vw;display:none';
                document.body.appendChild(t);
            }
            t.textContent = msg; t.style.display = ''; clearTimeout(toastT); toastT = setTimeout(function () { t.style.display = 'none'; }, 4500);
        }
        function today() { var d = new Date(), p = function (v) { return (v < 10 ? '0' : '') + v; }; return d.getFullYear() + '-' + p(d.getMonth() + 1) + '-' + p(d.getDate()); }
        function saveBlob(name, blob) { var a = document.createElement('a'), u = URL.createObjectURL(blob); a.href = u; a.download = name; document.body.appendChild(a); a.click(); a.remove(); setTimeout(function () { URL.revokeObjectURL(u); }, 4000); }
        function money(v) { return (Number(v) || 0).toLocaleString('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + ' $'; }

        // PDF: ekstre görünmez bir çerçevede hazırlanır, aynı sayfada yazdırma penceresi açılır (yeni sekme yok)
        function pdf(url, btn) {
            var fr = el('mtStmtFrame');
            if (!fr) {
                fr = document.createElement('iframe'); fr.id = 'mtStmtFrame'; fr.title = 'Ekstre yazdırma'; fr.setAttribute('aria-hidden', 'true'); fr.tabIndex = -1;
                fr.style.cssText = 'position:fixed;width:0;height:0;border:0;left:-9999px;top:0;visibility:hidden';
                document.body.appendChild(fr);
            }
            if (btn) btn.disabled = true;
            fr.onload = function () {
                fr.onload = null; if (btn) btn.disabled = false;
                var old = document.title;
                try { document.title = fr.contentDocument.title; } catch (e) { }   // PDF dosya adı bu başlıktan gelir
                toast('Yazdır penceresinde “Hedef: PDF olarak kaydet” seçerek PDF alabilirsiniz.');
                setTimeout(function () {
                    try { fr.contentWindow.focus(); fr.contentWindow.print(); } catch (e) { toast('Yazdırma bu pencerede açılamadı.'); }
                    document.title = old;
                }, 60);
            };
            fr.src = url + (url.indexOf('?') >= 0 ? '&' : '?') + '_=' + Date.now();
        }

        function preview() {
            var m = el('stmtPrev');
            if (m) return m;
            m = document.createElement('div'); m.className = 'confirm-modal'; m.id = 'stmtPrev';
            m.innerHTML = '<div class="confirm-card" role="dialog" aria-label="Ekstre Önizleme" style="max-width:760px;width:94vw;max-height:92vh;display:flex;flex-direction:column;gap:10px;"><div class="pay-head"><h2>Ekstre Önizleme (JPG)</h2><button type="button" class="x-close" data-x-for="stmtPrevClose" aria-label="Kapat">✕</button></div><p class="field-hint" style="margin:0;">Kaydetmek için aşağıdaki Kaydet düğmesine basın.</p><div style="overflow:auto;flex:1 1 auto;border:1px solid var(--line);border-radius:8px;background:#fff;"><img id="stmtPrevImg" alt="Hesap ekstresi" style="display:block;width:100%;height:auto;"></div><div class="confirm-actions"><button class="btn secondary" id="stmtPrevClose" type="button">Kapat</button><button class="btn secondary" id="stmtPrevShare" type="button">WhatsApp\'ta paylaş</button><button class="btn" id="stmtPrevSave" type="button">Kaydet</button></div></div>';
            document.body.appendChild(m);
            function close() { m.classList.remove('open'); if (m._url) { URL.revokeObjectURL(m._url); m._url = null; } el('stmtPrevImg').removeAttribute('src'); }
            function save() { if (!m._blob) return; saveBlob(m._name, m._blob); toast('Ekstre JPG olarak kaydedildi.'); }
            el('stmtPrevClose').addEventListener('click', close);
            m.addEventListener('click', function (e) { if (e.target === m) close(); });
            el('stmtPrevSave').addEventListener('click', save);
            el('stmtPrevShare').addEventListener('click', async function () {
                if (!m._blob) return;
                var text = (m._single ? 'Merhaba ' + m._cust + ', ' : '') + 'hesap ekstreniz ektedir.';
                try {
                    var file = new File([m._blob], m._name, { type: 'image/jpeg' });
                    if (navigator.canShare && navigator.canShare({ files: [file] })) { await navigator.share({ files: [file], text: text }); return; }
                } catch (e) { if (e && e.name === 'AbortError') return; }
                saveBlob(m._name, m._blob);
                window.open('https://wa.me/' + (m._phone || '') + '?text=' + encodeURIComponent(text), '_blank');
                toast('Resim kaydedildi. WhatsApp sohbetinde ataç (📎) ile ekleyip gönderin.');
            });
            document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && m.classList.contains('open')) close(); });
            return m;
        }

        function draw(d) {
            var rows = d.rows, W = 980, pad = 36, rowH = 34, S = 2;
            var tD = 0, tP = 0; rows.forEach(function (r) { tD += r.debt; tP += r.pay; });
            var tR = rows[rows.length - 1].bal;
            var headH = 176, H = headH + 44 + rows.length * rowH + 64 + 40;
            var cv = document.createElement('canvas'); cv.width = W * S; cv.height = H * S;
            var g = cv.getContext('2d'); g.scale(S, S);
            var ink = '#1C2B26', soft = '#5B655F', teal = '#2E6F5E', red = '#A63A38';
            var F = 'system-ui, "Segoe UI", Roboto, Arial, sans-serif';
            g.fillStyle = '#FFFFFF'; g.fillRect(0, 0, W, H);
            g.fillStyle = teal; g.fillRect(0, 0, W, 8);
            g.fillStyle = ink; g.font = '700 28px ' + F; g.textAlign = 'left'; g.textBaseline = 'alphabetic';
            g.fillText('Hesap Ekstresi', pad, 56);
            g.font = '500 15px ' + F; g.fillStyle = soft; g.fillText(d.shop || 'Müşteri Takip', pad, 80);
            var now = new Date(); g.textAlign = 'right';
            g.fillText('Düzenlenme: ' + now.toLocaleDateString('tr-TR') + ' ' + now.toLocaleTimeString('tr-TR', { hour: '2-digit', minute: '2-digit' }), W - pad, 56);
            g.textAlign = 'left'; g.fillStyle = ink; g.font = '700 22px ' + F;
            g.fillText(fit(d.name + (d.code ? '  ·  ' + d.code : ''), W - 2 * pad), pad, 122);
            g.font = '500 15px ' + F; g.fillStyle = soft;
            g.fillText([d.phone ? 'Tel: ' + d.phone : '', 'Seçili kayıtlar (' + rows.length + ')'].filter(Boolean).join('   ·   '), pad, 148);
            var cx = { date: pad, desc: pad + 110, debt: W - pad - 300, pay: W - pad - 150, bal: W - pad };
            var y = headH;
            g.fillStyle = '#F4F1E8'; g.fillRect(pad - 8, y, W - 2 * pad + 16, 36);
            g.fillStyle = soft; g.font = '700 13px ' + F; g.textBaseline = 'middle';
            g.textAlign = 'left'; g.fillText('TARİH', cx.date, y + 18); g.fillText('AÇIKLAMA', cx.desc, y + 18);
            g.textAlign = 'right'; g.fillText('BORÇ', cx.debt, y + 18); g.fillText('ÖDEME', cx.pay, y + 18); g.fillText('BAKİYE', cx.bal, y + 18);
            y += 44;
            function fit(t, w) { if (g.measureText(t).width <= w) return t; while (t.length > 1 && g.measureText(t + '…').width > w) t = t.slice(0, -1); return t + '…'; }
            rows.forEach(function (r, i) {
                if (i % 2) { g.fillStyle = '#FBF9F4'; g.fillRect(pad - 8, y, W - 2 * pad + 16, rowH); }
                g.textBaseline = 'middle'; g.font = '500 15px ' + F; g.fillStyle = ink; g.textAlign = 'left';
                g.fillText(r.date, cx.date, y + rowH / 2);
                g.fillText(fit(r.desc, cx.debt - cx.desc - 90), cx.desc, y + rowH / 2);
                g.font = '600 15px ' + F; g.textAlign = 'right';
                if (r.debt) { g.fillStyle = red; g.fillText(money(r.debt), cx.debt, y + rowH / 2); }
                if (r.pay) { g.fillStyle = teal; g.fillText(money(r.pay), cx.pay, y + rowH / 2); }
                g.fillStyle = ink; g.fillText(money(r.bal), cx.bal, y + rowH / 2);
                y += rowH;
            });
            g.strokeStyle = ink; g.lineWidth = 1.5; g.beginPath(); g.moveTo(pad - 8, y + 4); g.lineTo(W - pad + 8, y + 4); g.stroke();
            y += 34; g.font = '700 17px ' + F; g.textAlign = 'left'; g.fillStyle = ink; g.fillText('Seçilenlerin toplamı', cx.date, y);
            g.textAlign = 'right'; g.fillStyle = red; g.fillText(money(tD), cx.debt, y); g.fillStyle = teal; g.fillText(money(tP), cx.pay, y); g.fillStyle = ink; g.fillText(money(tR), cx.bal, y);
            g.font = '500 12px ' + F; g.fillStyle = soft; g.textAlign = 'left'; g.fillText('Tutarlar ABD doları ($) cinsindendir.', pad, H - 18);
            cv.toBlob(function (blob) {
                if (!blob) { toast('Resim oluşturulamadı.'); return; }
                var m = preview();
                if (m._url) URL.revokeObjectURL(m._url);
                m._blob = blob; m._name = 'Hesap Ekstresi ' + d.name + ' ' + today() + '.jpg'; m._url = URL.createObjectURL(blob);
                m._single = !!d.single; m._cust = d.name; m._phone = (d.waPhone || '');
                el('stmtPrevImg').src = m._url; m.classList.add('open');
            }, 'image/jpeg', 0.92);
        }

        // JPG: seçilen hareketler sunucudan (JSON) alınır ve resme çizilir
        async function jpg(url, btn) {
            if (btn) btn.disabled = true;
            try {
                var res = await fetch(url, { credentials: 'same-origin' });
                if (!res.ok) throw 0;
                var d = await res.json();
                if (!d.rows || !d.rows.length) toast('Seçili kayıt yok.'); else draw(d);
            } catch (e) { toast('Resim oluşturulamadı.'); }
            if (btn) btn.disabled = false;
        }
        return { pdf: pdf, jpg: jpg, toast: toast };
    })();

    // ---------------- Onay soran formlar ----------------
    // Tarayıcının kendi confirm penceresi yerine sitenin soru kartı (mtAsk) açılır.
    document.addEventListener('submit', function (e) {
        var f = e.target;
        if (f.__confirmed) { f.__confirmed = false; return; }
        var msg = null, okLabel = 'Sil', danger = false;
        if (f.dataset.confirm) msg = f.dataset.confirm;
        else if (f.dataset.confirmIf) {
            var cb = document.getElementById(f.dataset.confirmIf);
            if (cb && cb.checked) { msg = f.dataset.confirmText || 'Emin misiniz?'; okLabel = 'Devam et'; danger = true; }
        }
        if (!msg) return;
        e.preventDefault(); e.stopImmediatePropagation();
        var submitter = e.submitter;
        mtAsk(msg, {
            okLabel: f.dataset.confirmOk || okLabel, cancelLabel: 'Vazgeç', danger: danger,
            onOk: function () {
                f.__confirmed = true;
                if (f.requestSubmit) f.requestSubmit(submitter && submitter.form === f ? submitter : undefined); else f.submit();
            }
        });
    }, true);

    // Düzenleme notu: başlık + metin (ikinci balon / resim altındaki ikinci not)
    function mtNote2(el, text) {
        el.innerHTML = '';
        var h = document.createElement('b'); h.className = 'n2-h'; h.textContent = '✎ Düzenleme notu';
        var t = document.createElement('div'); t.textContent = text;
        el.appendChild(h); el.appendChild(t);
    }

    // ---------------- Resim büyütme ----------------
    // Ortada açılır; altında sipariş notu. Tekerlek = yakınlaştır/uzaklaştır, sol tuşla sürükle = gezin, çift tık = sıfırla
    var modal = $('#imgModal');
    if (modal) {
        var mImg = $('#imgModalImg'), stage = $('#imgStage'), cap = $('#imgModalCap');
        var imgZoom = 1, imgBase = 1, drag = null;
        function fitBase() {
            var nw = mImg.naturalWidth || 1, nh = mImg.naturalHeight || 1;
            return Math.min(window.innerWidth * 0.94 / nw, window.innerHeight * 0.78 / nh, 2.5);
        }
        function applyZoom(ax, ay) {
            var nw = mImg.naturalWidth || 1, nh = mImg.naturalHeight || 1;
            var rx = 0.5, ry = 0.5, r = stage.getBoundingClientRect();
            if (ax !== undefined && mImg.offsetWidth) {   // imlecin altındaki nokta yerinde kalsın
                rx = (stage.scrollLeft + ax - r.left) / mImg.offsetWidth;
                ry = (stage.scrollTop + ay - r.top) / mImg.offsetHeight;
            }
            mImg.style.width = (nw * imgBase * imgZoom).toFixed(2) + 'px';
            mImg.style.height = (nh * imgBase * imgZoom).toFixed(2) + 'px';
            stage.classList.toggle('zoomed', imgZoom > 1.001);
            r = stage.getBoundingClientRect();
            var px = ax !== undefined ? ax - r.left : stage.clientWidth / 2;
            var py = ay !== undefined ? ay - r.top : stage.clientHeight / 2;
            stage.scrollLeft = rx * mImg.offsetWidth - px;
            stage.scrollTop = ry * mImg.offsetHeight - py;
        }
        // Akıcı yakınlaştırma: hedef büyütmeye her karede yumuşakça yaklaşır, imlecin altındaki nokta sabit kalır
        var tZoom = 1, zAnim = 0, zAx, zAy;
        function stopAnim() { if (zAnim) cancelAnimationFrame(zAnim); zAnim = 0; }
        function zoomStep() {
            var d = tZoom - imgZoom;
            if (Math.abs(d) < 0.002) { imgZoom = tZoom; applyZoom(zAx, zAy); zAnim = 0; return; }
            imgZoom += d * 0.2;
            applyZoom(zAx, zAy);
            zAnim = requestAnimationFrame(zoomStep);
        }
        function zoomTo(z, x, y) {
            tZoom = Math.min(Math.max(z, 1), 6); zAx = x; zAy = y;
            if (!zAnim) zAnim = requestAnimationFrame(zoomStep);
        }
        function openImg(src, note, note2) {
            cap.innerHTML = '';
            if (note) { var d = document.createElement('div'); d.className = 'mc-note'; d.textContent = note; cap.appendChild(d); }
            if (note2) { var d2 = document.createElement('div'); d2.className = 'mc-note mc-note2'; mtNote2(d2, note2); cap.appendChild(d2); }
            stopAnim(); imgZoom = tZoom = 1; mImg.style.width = ''; mImg.style.height = '';
            mImg.onload = function () { imgBase = fitBase(); imgZoom = 1; applyZoom(); };
            mImg.src = src;
            modal.classList.add('open');
            if (mImg.complete && mImg.naturalWidth) { imgBase = fitBase(); applyZoom(); }
        }
        function closeImg() {
            if (!modal.classList.contains('open')) return;
            modal.classList.remove('open'); mImg.onload = null; mImg.removeAttribute('src'); stopAnim(); imgZoom = tZoom = 1; drag = null;
        }
        document.addEventListener('click', function (e) {
            var img = e.target.closest('[data-zoom]');
            if (!img) return;
            var th = img.closest('.thumb, .rd-img');
            openImg(img.src, (th && th.dataset.note || '').trim(), (th && th.dataset.note2 || '').trim());
        });
        modal.addEventListener('click', function (e) {
            if (e.target === modal || e.target.classList.contains('modal-inner') || e.target.closest('.modal-close')) closeImg();
        });
        document.addEventListener('keydown', function (e) { if (e.key === 'Escape') closeImg(); });
        stage.addEventListener('wheel', function (e) {
            e.preventDefault();
            // Tekerlek/touchpad kaydırma miktarıyla orantılı, kademesiz büyütme (bir tekerlek çentiği ≈ %22)
            var dy = e.deltaMode === 1 ? e.deltaY * 33 : (e.deltaMode === 2 ? e.deltaY * 400 : e.deltaY);
            dy = Math.max(-150, Math.min(150, dy));
            zoomTo(tZoom * Math.exp(-dy * 0.002), e.clientX, e.clientY);
        }, { passive: false });
        // Tek tık: tıklanan nokta 1,75 kat büyür / tekrar tıkla sıfırla (sürükleme sonrası bırakılan tık sayılmaz)
        var dragMoved = false;
        stage.addEventListener('click', function (e) {
            if (dragMoved) { dragMoved = false; return; }
            zoomTo(tZoom > 1.001 ? 1 : 1.75, e.clientX, e.clientY);
        });
        stage.addEventListener('mousedown', function (e) {
            dragMoved = false;
            if (e.button !== 0 || imgZoom <= 1.001) return;
            e.preventDefault();
            drag = { x: e.clientX, y: e.clientY, sl: stage.scrollLeft, st: stage.scrollTop };
            stage.classList.add('dragging');
        });
        window.addEventListener('mousemove', function (e) {
            if (!drag) return;
            if (Math.abs(e.clientX - drag.x) + Math.abs(e.clientY - drag.y) > 4) dragMoved = true;
            stage.scrollLeft = drag.sl - (e.clientX - drag.x);
            stage.scrollTop = drag.st - (e.clientY - drag.y);
        });
        window.addEventListener('mouseup', function () { if (drag) { drag = null; stage.classList.remove('dragging'); } });
        window.addEventListener('resize', function () { if (modal.classList.contains('open')) { imgBase = fitBase(); applyZoom(); } });
    }

    // ---------------- Sipariş notu balonu ----------------
    // (i) işaretine tıklanınca hemen altında açılır; ✕, Esc, kaydırma ya da boş yere tıklayınca kapanır
    var notePop = $('#notePop');
    if (notePop) {
        var npBtn = null, notePop2 = $('#notePop2');
        function hideNote() { notePop.hidden = true; if (notePop2) notePop2.hidden = true; if (npBtn) npBtn.classList.remove('on'); npBtn = null; }
        function showNote(btn) {
            if (npBtn && npBtn !== btn) npBtn.classList.remove('on');
            npBtn = btn; btn.classList.add('on');
            var n1 = (btn.dataset.note || '').trim(), n2 = (btn.dataset.note2 || '').trim();
            // Yalnız düzenleme notu varsa ilk balonda o gösterilir; ikisi de varsa ikinci balon altında açılır
            if (n1) $('#notePopText').textContent = n1; else mtNote2($('#notePopText'), n2);
            if (notePop2) notePop2.hidden = true;
            notePop.classList.add('pinned');
            notePop.hidden = false; notePop.classList.remove('up');
            var r = btn.getBoundingClientRect(), pw = notePop.offsetWidth, ph = notePop.offsetHeight;
            var left = Math.min(Math.max(8, r.left + r.width / 2 - 20), window.innerWidth - pw - 8);
            var top = r.bottom + 10;
            if (top + ph > window.innerHeight - 8) { top = r.top - ph - 10; notePop.classList.add('up'); }
            notePop.style.left = left + 'px'; notePop.style.top = top + 'px';
            notePop.style.setProperty('--ax', Math.max(10, Math.min(pw - 22, r.left + r.width / 2 - left - 6)) + 'px');
            if (n1 && n2 && notePop2) {
                mtNote2(notePop2, n2); notePop2.hidden = false;
                var p2h = notePop2.offsetHeight, p2w = notePop2.offsetWidth;
                var t2 = notePop.classList.contains('up') ? top - p2h - 8 : top + ph + 8;
                notePop2.style.left = Math.min(left, window.innerWidth - p2w - 8) + 'px'; notePop2.style.top = Math.max(8, t2) + 'px';
            }
        }
        document.addEventListener('click', function (e) {
            var b = e.target.closest('.note-info');
            if (b) { e.preventDefault(); e.stopPropagation(); if (npBtn === b && !notePop.hidden) hideNote(); else showNote(b); return; }
            if (e.target.closest('#notePop, #notePop2') && !e.target.closest('#notePopX')) return;
            if (!notePop.hidden) hideNote();
        }, true);
        document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && !notePop.hidden) hideNote(); });
        document.addEventListener('scroll', function () { if (!notePop.hidden) hideNote(); }, true);
        window.addEventListener('resize', function () { if (!notePop.hidden) hideNote(); });
    }

    // Model resminin üzerinde: not, fare imlecinin altında balonda belirir ve imleçle hareket eder; resimden çıkınca kaybolur
    var noteFollow = $('#noteFollow');
    if (noteFollow) {
        var NF_SEL = ':is(#recordsList, #homeRecentList) .thumb:is([data-note], [data-note2])', nf2 = $('#noteFollow2');
        var n1Of = function (t) { return (t.dataset.note || '').trim(); }, n2Of = function (t) { return (t.dataset.note2 || '').trim(); };
        function nfThumb(el) { var t = el && el.closest && el.closest(NF_SEL); return t && (n1Of(t) || n2Of(t)) ? t : null; }
        function nfHide() { noteFollow.hidden = true; if (nf2) nf2.hidden = true; }
        document.addEventListener('mousemove', function (e) {
            var t = nfThumb(e.target);
            if (!t || modal && modal.classList.contains('open')) { if (!noteFollow.hidden) nfHide(); return; }
            var a = n1Of(t), b = n2Of(t), key = a + '\u0001' + b;
            if (noteFollow.hidden || noteFollow.dataset.for !== key) {
                // Not yoksa ilk balonda düzenleme notu; ikisi de varsa düzenleme notu ikinci balonda
                if (a) noteFollow.textContent = a; else mtNote2(noteFollow, b);
                noteFollow.dataset.for = key; noteFollow.hidden = false;
                if (nf2) { if (a && b) { mtNote2(nf2, b); nf2.hidden = false; } else nf2.hidden = true; }
            }
            var two = nf2 && !nf2.hidden;
            var w = Math.max(noteFollow.offsetWidth, two ? nf2.offsetWidth : 0), h1 = noteFollow.offsetHeight, h = h1 + (two ? nf2.offsetHeight + 6 : 0);
            var x = e.clientX + 14, y = e.clientY + 18;
            if (x + w > window.innerWidth - 8) x = e.clientX - w - 10;
            if (y + h > window.innerHeight - 8) y = e.clientY - h - 12;
            noteFollow.style.left = x + 'px'; noteFollow.style.top = y + 'px';
            if (two) { nf2.style.left = x + 'px'; nf2.style.top = (y + h1 + 6) + 'px'; }
        });
        document.addEventListener('mouseout', function (e) { if (nfThumb(e.target) && !nfThumb(e.relatedTarget)) nfHide(); });
        document.addEventListener('scroll', nfHide, true);
        document.addEventListener('click', function (e) { if (nfThumb(e.target)) nfHide(); }, true);
    }

    // ---------------- Canlı Dolar / Gram Altın ----------------
    var LT_KEY = 'mt_live_ticker';
    async function fetchJson(url, ms) {
        var ctrl = new AbortController();
        var t = setTimeout(function () { ctrl.abort(); }, ms || 8000);
        try {
            var res = await fetch(url, { signal: ctrl.signal, cache: 'no-store' });
            if (!res.ok) throw new Error('HTTP ' + res.status);
            return await res.json();
        } finally { clearTimeout(t); }
    }
    function ltNum(v) { if (v === undefined || v === null) return null; if (typeof v === 'number') return v; var s = String(v).replace(/[^0-9.,]/g, ''); if (s.indexOf(',') >= 0) s = s.replace(/\./g, '').replace(',', '.'); var n = parseFloat(s); return isNaN(n) ? null : n; }
    function ltPair(o) { return o ? [ltNum(o.Buying !== undefined ? o.Buying : o['Alış']), ltNum(o.Selling !== undefined ? o.Selling : o['Satış'])] : [null, null]; }
    async function fetchLiveTicker() {
        var ok = function (q) { return q && q[0] > 0 && q[1] > 0; };
        var sources = [
            async function () { var j = await fetchJson('https://finans.truncgil.com/today.json'); return { usd: ltPair(j.USD), eur: ltPair(j.EUR), gold: ltPair(j['gram-altin'] || j.GRA) }; },
            async function () { var j = await fetchJson('https://finans.truncgil.com/v4/today.json'); return { usd: ltPair(j.USD), eur: ltPair(j.EUR), gold: ltPair(j.GRA || j['gram-altin']) }; },
            async function () {
                var j = await fetchJson('https://data-api.binance.vision/api/v3/ticker/bookTicker?symbols=' + encodeURIComponent('["USDTTRY","PAXGUSDT","EURUSDT"]'));
                var u = j.find(function (x) { return x.symbol === 'USDTTRY'; }), g = j.find(function (x) { return x.symbol === 'PAXGUSDT'; });
                var ub = Number(u.bidPrice), ua = Number(u.askPrice), gb = Number(g.bidPrice), ga = Number(g.askPrice), OZ = 31.1034768;
                var e = j.find(function (x) { return x.symbol === 'EURUSDT'; });
                return { usd: [ub, ua], eur: e ? [Number(e.bidPrice) * ub, Number(e.askPrice) * ua] : [null, null], gold: [gb * ub / OZ, ga * ua / OZ] };
            }
        ];
        for (var i = 0; i < sources.length; i++) {
            try { var r = await sources[i](); if (ok(r.usd) && ok(r.gold)) { r.at = Date.now(); return r; } } catch (e) { }
        }
        return null;
    }
    function setLt(id, v, prev) {
        var el = document.getElementById(id); if (!el) return;
        el.textContent = v > 0 ? trNum(v, id.indexOf('Gold') >= 0 ? 2 : 4) : '—';
        el.classList.remove('up', 'down');
        if (prev > 0 && v > 0 && v !== prev) el.classList.add(v > prev ? 'up' : 'down');
    }
    // Kalan altının bugünkü karşılığı
    function renderGoldVals(d) {
        if (!d || !d.gold || !d.usd) return;
        $$('[data-gold-value]').forEach(function (el) {
            var gr = parseFloat(el.dataset.goldValue) || 0;
            if (Math.abs(gr) < 0.0005 || !(d.gold[0] > 0)) { el.textContent = ''; return; }
            var t = gr * d.gold[0], usd = d.usd[1] > 0 ? t / d.usd[1] : null;
            el.textContent = '≈ ' + (usd !== null ? money(usd) + ' · ' : '') + tl(t);
        });
    }
    window.mtGoldVals = function () { renderGoldVals(window.__mtLT); };
    function renderTicker(d, stale) {
        var p = window.__mtLT;
        setLt('ltUsdBuy', d.usd[0], p && p.usd[0]); setLt('ltUsdSell', d.usd[1], p && p.usd[1]);
        var pe = (p && p.eur) || [];
        if (d.eur) { setLt('ltEurBuy', d.eur[0], pe[0]); setLt('ltEurSell', d.eur[1], pe[1]); }
        setLt('ltGoldBuy', d.gold[0], p && p.gold[0]); setLt('ltGoldSell', d.gold[1], p && p.gold[1]);
        var box = $('#liveTicker'); if (box) box.classList.toggle('stale', !!stale);
        window.__mtLT = d;
        // Sipariş formundaki gizli alanlar (kayıt anındaki kur/altın)
        $$('[data-live="usd"]').forEach(function (i) { if (!i.value) i.value = (Math.round(d.usd[1] * 10000) / 10000).toString(); });
        $$('[data-live="gold"]').forEach(function (i) { if (!i.value) i.value = (Math.round(d.gold[1] * 100) / 100).toString(); });
        renderGoldVals(d);
        document.dispatchEvent(new CustomEvent('mt:ticker'));
    }
    async function refreshTicker() {
        var d = await fetchLiveTicker();
        if (d) { renderTicker(d, false); store.set(LT_KEY, JSON.stringify(d)); store.set('mt_last_rate', JSON.stringify({ rate: d.usd[1], at: d.at })); }
        return d;
    }
    try { var cached = JSON.parse(store.get(LT_KEY) || 'null'); if (cached && cached.usd) renderTicker(cached, true); } catch (e) { }
    if ($('#liveTicker')) { refreshTicker(); setInterval(function () { if (!document.hidden) refreshTicker(); }, 60000); }

    async function liveData() {
        var d = window.__mtLT;
        if (!(d && d.at && Date.now() - d.at < 90000)) d = (await refreshTicker()) || window.__mtLT;
        return d;
    }
    // ---------------- Resim: sıkıştır, (sipariş resminde) filigran ekle ----------------
    function readFile(file) { return new Promise(function (res, rej) { var r = new FileReader(); r.onload = function () { res(r.result); }; r.onerror = rej; r.readAsDataURL(file); }); }
    function compressImage(dataUrl, maxSide, quality) {
        return new Promise(function (resolve) {
            var img = new Image();
            img.onload = function () {
                var scale = Math.min(1, maxSide / Math.max(img.naturalWidth, img.naturalHeight));
                var w = Math.max(1, Math.round(img.naturalWidth * scale)), h = Math.max(1, Math.round(img.naturalHeight * scale));
                try {
                    var c = document.createElement('canvas'); c.width = w; c.height = h;
                    var g = c.getContext('2d'); g.fillStyle = '#fff'; g.fillRect(0, 0, w, h); g.drawImage(img, 0, 0, w, h);
                    var out = c.toDataURL('image/jpeg', quality || 0.9);
                    resolve(out.length < dataUrl.length || scale < 1 ? out : dataUrl);
                } catch (e) { resolve(dataUrl); }
            };
            img.onerror = function () { resolve(dataUrl); };
            img.src = dataUrl;
        });
    }

    // HTML sürümündeki filigran: marka + model kodu, 25° eğik, fotoğrafa dağılmış, parlaklığa göre koyu/açık renk
    function watermarkImage(dataUrl, wmText, brand) {
        return new Promise(function (resolve) {
            wmText = String(wmText || '').trim();
            if (!wmText || !/^data:image\//i.test(dataUrl || '')) { resolve(dataUrl); return; }
            var img = new Image();
            img.onload = function () {
                try {
                    var w = img.naturalWidth, h = img.naturalHeight;
                    if (!w || !h) { resolve(dataUrl); return; }
                    var BR = brand || 'ARTE DESIGN', SER = 'Georgia,"Times New Roman",serif';
                    var rad = 25 * Math.PI / 180, cs = Math.cos(rad), sn = Math.sin(rad);
                    var M = Math.max(6, Math.round(Math.min(w, h) * 0.008));
                    var base = document.createElement('canvas'); base.width = w; base.height = h;
                    var bg = base.getContext('2d'); bg.drawImage(img, 0, 0, w, h);
                    // yerel (bulanık) parlaklık haritası
                    var sw = Math.max(8, Math.round(w / 24)), sh = Math.max(8, Math.round(h / 24));
                    var sm = document.createElement('canvas'); sm.width = sw; sm.height = sh;
                    var sg = sm.getContext('2d'); sg.imageSmoothingQuality = 'high'; sg.drawImage(img, 0, 0, sw, sh);
                    var mid = document.createElement('canvas'); mid.width = sw * 2; mid.height = sh * 2;
                    var mg = mid.getContext('2d'); mg.imageSmoothingQuality = 'high'; mg.drawImage(sm, 0, 0, sw * 2, sh * 2);
                    var lc = document.createElement('canvas'); lc.width = w; lc.height = h;
                    var lg = lc.getContext('2d'); lg.imageSmoothingQuality = 'high'; lg.drawImage(mid, 0, 0, w, h);
                    var L = lg.getImageData(0, 0, w, h).data;
                    // yazı maskesi
                    var mk = document.createElement('canvas'); mk.width = w; mk.height = h;
                    var x = mk.getContext('2d');
                    x.fillStyle = '#000'; x.strokeStyle = '#000'; x.textAlign = 'center'; x.textBaseline = 'middle';
                    var measure = function (K) {
                        var u = w * 0.034 * K; x.font = '700 ' + u + 'px ' + SER; var tw = x.measureText(BR).width;
                        return { u: u, hw: (tw * cs + u * 0.8 * sn) / 2 + w * 0.012 * K, hh: (tw * sn + u * 0.8 * cs) / 2 + w * 0.02 * K };
                    };
                    var K = 1.45, mm = measure(K);
                    for (var n = 0; n < 40; n++) {
                        var rx = w / 2 - M - mm.hw, ry = h / 2 - M - mm.hh;
                        if (rx >= 1.55 * mm.hw && ry >= 1.7 * mm.hh) break;
                        K *= 0.96; mm = measure(K);
                    }
                    var u = mm.u, hw = mm.hw, hh = mm.hh;
                    var fBR = '700 ' + u + 'px ' + SER, fCD = '600 ' + (w * 0.02 * K) + 'px ' + SER;
                    var cx = w / 2, cy = h / 2;
                    var roomX = Math.max(0, w / 2 - M - hw), roomY = Math.max(0, h / 2 - M - hh);
                    var kx = Math.max(1, Math.floor(roomX / Math.max(1.55 * hw, roomY * 1.0)));
                    var ky = Math.max(1, Math.floor(roomY / Math.max(1.7 * hh, roomX * 1.0)));
                    var dx = roomX > 0 ? roomX / kx : w, dy = roomY > 0 ? roomY / ky : h;
                    var lw = Math.max(1.2, w / 900), L2 = w * 0.08 * K;
                    var put = function (px, py) {
                        x.save(); x.translate(px, py); x.rotate(-rad);
                        x.lineWidth = lw; x.beginPath();
                        x.moveTo(-L2, -w * 0.03 * K); x.lineTo(L2, -w * 0.03 * K); x.moveTo(-L2, w * 0.032 * K); x.lineTo(L2, w * 0.032 * K); x.stroke();
                        x.font = fBR; x.fillText(BR, 0, -w * 0.004 * K);
                        x.font = fCD; x.fillText(wmText, w * 0.008 * K, w * 0.02 * K);
                        x.restore();
                    };
                    for (var j = -ky; j <= ky; j++) {
                        var py = cy + j * dy; if (py - hh < M - 1 || py + hh > h - M + 1) continue;
                        for (var i = -kx; i <= kx; i++) {
                            var px = cx + i * dx;
                            if (px - hw < M - 1 || px + hw > w - M + 1) continue;
                            put(px, py);
                        }
                    }
                    var A = x.getImageData(0, 0, w, h).data;
                    var im = bg.getImageData(0, 0, w, h), D = im.data;
                    for (var k = 0; k < D.length; k += 4) {
                        var a = A[k + 3]; if (!a) continue;
                        var lum = L[k] / 255 * 0.2126 + L[k + 1] / 255 * 0.7152 + L[k + 2] / 255 * 0.0722;
                        var t = (lum - 0.45) / 0.08; t = t < 0 ? 0 : t > 1 ? 1 : t; t = t * t * (3 - 2 * t);
                        var cr = 255 + (50 - 255) * t; // parlakta koyu gri, koyuda beyaz
                        var boost = 1 + 0.7 * Math.max(0, 1 - Math.abs(lum - 0.5) / 0.3);
                        var op = Math.min(0.30, (0.10 + 0.08 * t) * boost) * (a / 255);
                        D[k] += (cr - D[k]) * op; D[k + 1] += (cr - D[k + 1]) * op; D[k + 2] += (cr - D[k + 2]) * op;
                    }
                    bg.putImageData(im, 0, 0);
                    resolve(base.toDataURL('image/jpeg', 0.9));
                } catch (e) { resolve(dataUrl); }
            };
            img.onerror = function () { resolve(dataUrl); };
            img.src = dataUrl;
        });
    }

    // ---------------- Formlar (sayfa açılışında ve pencerede yüklenen formlarda çalışır) ----------------
    function initForms(root) {
        root = root || document;
        // Yazılan metin büyük harfe (Türkçe kurala göre) — HTML: modelUpperJs
        $$('[data-upper]', root).forEach(function (el) {
            el.addEventListener('input', function () { var p = el.selectionStart, u = el.value.toLocaleUpperCase('tr-TR'); if (u !== el.value) { el.value = u; try { el.setSelectionRange(p, p); } catch (e) { } } });
        });
        // "Güncel kur" düğmeleri: data-live-rate="hedefId" (boşsa aynı alandaki number input)
        $$('[data-live-rate]', root).forEach(function (b) {
            b.addEventListener('click', async function () {
                // Hedef önce aynı formda aranır (Giderler sayfasında yan kart ile düzenleme penceresi aynı kimlikleri taşır)
                var bf = b.closest('form');
                var target = b.dataset.liveRate ? ((bf && bf.querySelector('#' + b.dataset.liveRate)) || document.getElementById(b.dataset.liveRate)) : b.parentElement.querySelector('input[type=number]');
                b.disabled = true; var old = b.textContent; b.textContent = '…';
                var d = await liveData();
                b.disabled = false; b.textContent = old;
                if (d && d.usd[1] > 0 && target) { target.value = (Math.round(d.usd[1] * 10000) / 10000).toString(); target.dispatchEvent(new Event('input', { bubbles: true })); }
                else mtFlash('Güncel kur alınamadı. Kuru elle yazın.', 'err');
            });
        });
        // "Canlı gr/$" düğmeleri: gram altın (TL) ÷ dolar = $/gr
        $$('[data-live-gold-usd]', root).forEach(function (b) {
            b.addEventListener('click', async function () {
                var target = b.dataset.liveGoldUsd ? document.getElementById(b.dataset.liveGoldUsd) : b.parentElement.querySelector('input[type=number]');
                var d = await liveData();
                if (d && d.gold[0] > 0 && d.usd[1] > 0 && target) { target.value = (Math.round(d.gold[0] / d.usd[1] * 100) / 100).toString(); target.dispatchEvent(new Event('input', { bubbles: true })); }
                else mtFlash('Canlı altın fiyatı alınamadı. Fiyatı elle yazın.', 'err');
            });
        });


        $$('[data-image-input]', root).forEach(function (inp) {
            inp.addEventListener('change', async function () {
                var f = inp.files && inp.files[0]; if (!f) return;
                var form = inp.closest('form');
                var hidden = form.querySelector('[name="' + inp.dataset.imageInput + '"]');
                var raw = await compressImage(await readFile(f), parseInt(inp.dataset.max, 10) || 1600, 0.9);
                if (inp.hasAttribute('data-watermark')) { form.__rawImage = raw; form.__origFile = f; hidden.value = ''; }
                else hidden.value = raw;
                var thumb = form.querySelector('[data-thumb]');
                if (thumb) {   // önizlemeyi değiştir; "resmi kaldır" (×) düğmesi yerinde kalsın
                    var tx = thumb.querySelector('.thumb-x');
                    // .ph: yer tutucu simge (CSS ile resim varken gizlenir, resim silinince geri gelir)
                    Array.prototype.slice.call(thumb.childNodes).forEach(function (n) { if (n !== tx && !(n.classList && n.classList.contains('ph'))) n.remove(); });
                    var im = document.createElement('img'); im.src = raw; im.alt = '';
                    thumb.insertBefore(im, tx || null);
                }
                var rm = form.querySelector('[name="RemoveImage"][type=checkbox]'); if (rm) rm.checked = false;
            });
        });

        // ---------------- Sipariş formu: otomatik hesap (HTML'deki recalcForm) ----------------
        var of = $('[data-order-form]', root);
        if (of) {
            var F = {}; $$('[data-calc]', of).forEach(function (el) { if (el.dataset.calc !== 'exp') F[el.dataset.calc] = el; });
            var setMum = parseFloat(of.dataset.setMum) || 0, setGumus = parseFloat(of.dataset.setGumus) || 0, setFire = parseFloat(of.dataset.setFire) || 0;
            var autoPrice = false;
            var setMoney = function (el, v) { el.value = v === null ? '' : (Math.round(v * 100) / 100).toFixed(2); };
            var expSum = function () { return $$('.rx-a', of).reduce(function (t, i) { return t + (num(i) || 0); }, 0); };
            // Satış milyemi = gerçek milyem + fire (Admin Paneli) + işçilik payı; elle değiştirildiyse otomatik ezilmez (fiyattaki autoPrice gibi).
            // Düzenlemede kayıtlı satış milyemi otomatik değerden farklıysa elle girilmiş sayılır.
            var saleAuto = function () { var m = num(F.milyem); return m === null ? null : m + setFire + ((F.iscilikMilyem && num(F.iscilikMilyem)) || 0); };
            var manualSale = !!(F.satisMilyem && num(F.satisMilyem) !== null && num(F.satisMilyem) !== saleAuto());
            var recalc = function (changed) {
                if (changed === 'mumGr' && setMum > 0) setMoney(F.mumUsd, num(F.mumGr) === null ? null : num(F.mumGr) * setMum);
                if (changed === 'gumusGr' && setGumus > 0) setMoney(F.gumusUsd, num(F.gumusGr) === null ? null : num(F.gumusGr) * setGumus);
                if ((changed === 'milyem' || changed === 'iscilikMilyem') && F.satisMilyem && !manualSale) { var sa = saleAuto(); F.satisMilyem.value = sa === null ? '' : String(sa); }
                // Altın çıkış satış milyemiyle hesaplanır (boşsa gerçek milyem): ⌊ gr × milyem ⌋ ÷ 1000
                if (changed === 'altinGr' || changed === 'milyem' || changed === 'iscilikMilyem' || changed === 'satisMilyem') {
                    var g = num(F.altinGr), m = F.satisMilyem && num(F.satisMilyem) !== null ? num(F.satisMilyem) : num(F.milyem);
                    F.cikis.value = (g === null || m === null) ? '' : (Math.floor(g * m + 1e-9) / 1000).toFixed(3);
                }
                var hint = $('#kindHint');
                if (hint) hint.innerHTML = (num(F.altinGr) !== null && num(F.milyem) !== null) ? 'Bu sipariş <b>Altın</b> olarak kaydedilecek.' : 'Altın gr ve milyem girilmediği için <b>Kalıp</b> olarak kaydedilecek.';
                if (changed === 'price') return;
                // Altın gr / milyem / çıkış fiyata girmez: elle yazılmış fiyatı ezmesin
                if (['altinGr', 'milyem', 'iscilikMilyem', 'satisMilyem', 'cikis'].indexOf(changed) >= 0) return;
                var parts = [F.cizim, F.altinUsd, F.mumUsd, F.gumusUsd].map(num);
                var ex = expSum();
                var any = parts.some(function (v) { return v !== null; }) || ex > 0;
                var sum = Math.round((parts.reduce(function (t, v) { return t + (v || 0); }, 0) + ex) * 100) / 100;
                var note = $('#calcNote');
                // Açılışta kayıtlı (elle girilmiş olabilecek) fiyat korunur; hesap yalnız alanlar değişince yazılır
                if (changed === 'init' && num(F.price) !== null) { autoPrice = num(F.price) === sum; return; }
                // Fiyat = parçalar + masraflar, 2 ondalık (yuvarlama yok: 146,25 → 146,25)
                if (any) { F.price.value = sum.toFixed(2); autoPrice = true; if (note) note.textContent = 'Parçalar + masraflar = ' + money(sum); }
                else if (autoPrice) { F.price.value = ''; autoPrice = false; if (note) note.textContent = ''; }
            };
            of.addEventListener('input', function (e) {
                var k = e.target.dataset ? e.target.dataset.calc : null;
                if (!k) return;
                if (k === 'price') { autoPrice = false; return; }
                if (k === 'satisMilyem') manualSale = num(F.satisMilyem) !== null;   // silinirse yeniden otomatik
                recalc(k === 'exp' ? 'exp' : k);
            });
            ['mumGr', 'gumusGr'].forEach(function (k) {
                if (F[k]) F[k].addEventListener('blur', function () { var v = num(F[k]); if (v !== null) F[k].value = (Math.floor(v * 1000 + 1e-9) / 1000).toFixed(3); });
            });
            recalc('init');

            // masraf satırları
            var box = $('#recExps', of);
            var rowHtml = function () { return '<div class="rec-exp-row"><input type="text" class="rx-d" spellcheck="true" lang="tr" placeholder="Masraf açıklaması" aria-label="Masraf açıklaması"><input type="number" class="rx-a" min="0" step="0.01" placeholder="0,00 $" aria-label="Masraf tutarı ($)" data-calc="exp"><button type="button" class="rx-x" title="Satırı sil" aria-label="Satırı sil">✕</button></div>'; };
            $('#recExpAdd', of).addEventListener('click', function () { box.insertAdjacentHTML('beforeend', rowHtml()); var d = $$('.rx-d', box); d[d.length - 1].focus(); });
            box.addEventListener('click', function (e) {
                var b = e.target.closest('.rx-x'); if (!b) return;
                b.parentElement.remove();
                if (!box.children.length) box.insertAdjacentHTML('beforeend', rowHtml());
                recalc('exp');
            });

            // Yeni sipariş: tarihin yılı değişince model numarası o yıla göre yeniden önerilir (2026 → 0025, 2027 → 27001).
            // Elle yazılan numaranın üzerine yazılmaz; kutu boşaltılırsa yeniden otomatik olur.
            var noBox = $('[data-code-no]', of), ccBox = $('[data-code-cust]', of), dateBox = $('[name="Date"]', of);
            if (of.dataset.nextUrl && noBox && dateBox) {
                var autoNo = noBox.dataset.autoNo || '', noYear = dateBox.value.slice(0, 4), noReq = 0;
                var isManual = function () { var v = noBox.value.trim(); return v !== '' && v !== autoNo; };
                of.__nextNo = Promise.resolve();
                dateBox.addEventListener('change', function () {
                    var y = dateBox.value.slice(0, 4), req = ++noReq;
                    if (y === noYear || !ccBox.value.trim()) return;
                    of.__nextNo = fetch(of.dataset.nextUrl + '&date=' + encodeURIComponent(dateBox.value), { credentials: 'same-origin', cache: 'no-store' })
                        .then(function (r) { if (!r.ok || r.redirected) throw 0; return r.json(); })
                        .then(function (d) {
                            if (req !== noReq) return;   // bu arada tarih yeniden değişti
                            var man = isManual(); noYear = y; autoNo = d.no;
                            if (man) return;
                            noBox.value = d.no;
                            if (document.activeElement === noBox) noBox.select();   // o an yazmaya başlıyorsa yazdığı bunun yerine geçsin
                            if (window.__fitCode) window.__fitCode();
                        }).catch(function () { });   // alınamazsa kayıtta sunucu denetler
                });
            }

            // kaydederken: masraf adlarını sırala, resme filigran ekle
            of.addEventListener('submit', async function (e) {
                $$('.rec-exp-row', box).forEach(function (r, i) {
                    r.querySelector('.rx-d').name = 'Expenses[' + i + '].Desc';
                    r.querySelector('.rx-a').name = 'Expenses[' + i + '].Amount';
                });
                if (of.__rawImage && !of.__done) {
                    e.preventDefault();
                    if (of.__stamping) return; of.__stamping = true;
                    // Filigrana basılacak kod sunucudan alınır: veritabanına kaydedilenle her zaman aynı olsun
                    var chk = null;
                    try {
                        if (of.__nextNo) await of.__nextNo;
                        var fd = new FormData(of); fd.delete('ImageData'); fd.delete('StampedCode'); fd.delete('OriginalPhoto');
                        var cr = await fetch(of.dataset.checkUrl, { method: 'POST', body: fd, credentials: 'same-origin' });
                        if (cr.ok && !cr.redirected) chk = await cr.json();
                    } catch (err) { }
                    if (!chk || !chk.ok) {
                        of.__stamping = false;
                        mtFlash(chk ? chk.msg : 'Model kodu sunucudan alınamadı. Bağlantıyı kontrol edip tekrar deneyin.', 'err');
                        return;
                    }
                    if (chk.no) { ccBox.value = chk.cust; noBox.value = chk.no; }
                    var data = chk.code ? await watermarkImage(of.__rawImage, chk.code, of.dataset.brand) : of.__rawImage;
                    of.querySelector('[name="ImageData"]').value = data;
                    of.querySelector('[name="StampedCode"]').value = chk.code || '';
                    // Fotoğrafın orijinali de olduğu gibi gönderilir (müşteri klasöründe filigransız saklanır)
                    var dt = new DataTransfer(); dt.items.add(of.__origFile);
                    of.querySelector('[name="OriginalPhoto"]').files = dt.files;
                    of.__stamping = false;
                    of.__done = true;
                    of.submit();
                }
            });
        }

        // ---------------- Ödeme formu (HTML #payModal → #dnFields: tür seçimsiz ödeme kartı) ----------------
        // Aynı anda tek ödeme türü dolu olur ($, ₺, €, altın gr, hurda); tür kutudan anlaşılır.
        // Gizli alanlar (PayType, Amount, CountAsCash) sunucuya gider; sağdaki "Hesap Sonucu" canlı hesaplanır.
        var pf = $('[data-dn-pay]', root);
        if (pf && $('#dnUsd', pf)) {   // kasada müşteri seçilmeden ödeme kutuları yok
            var D = {}; $$('[data-dn]', pf).forEach(function (el) { (D[el.dataset.dn] = D[el.dataset.dn] || []).push(el); });
            var hType = $('[data-dn-type]', pf), hAmt = $('[data-dn-amount]', pf), hCash = $('[data-dn-cash]', pf);
            var gP = $('#dnGoldP', pf), rT = $('#dnRate', pf), eR = $('#dnEurRate', pf), eqP = $('#pmGoldEqPriceIn', pf), chk = $('#dnGoldChk', pf);
            var prevB = parseFloat(pf.dataset.prev) || 0, remG = parseFloat(pf.dataset.goldRemaining) || 0;
            var r2 = function (v) { return Math.round(v * 100) / 100; }, r3 = function (v) { return Math.round(v * 1000) / 1000; };
            var lt = function () { return window.__mtLT || null; };
            var liveRate = function () { var d = lt(); return d && d.usd && d.usd[1] > 0 ? Math.round(d.usd[1] * 10000) / 10000 : 0; };
            var liveGold = function () { var d = lt(); return d && d.gold && d.gold[1] > 0 && d.usd[1] > 0 ? r2(d.gold[1] / d.usd[1]) : 0; };
            var liveParity = function () { var d = lt(); return d && d.eur && d.eur[1] > 0 && d.usd[1] > 0 ? Math.round(d.eur[1] / d.usd[1] * 10000) / 10000 : 0; };
            var filled = function (k) { return (D[k] || []).some(function (i) { return i.value.trim() !== ''; }); };
            var dnType = function () { return filled('gr') ? 'gr' : filled('hurda') ? 'hurda' : filled('tl') ? 'tl' : filled('eur') ? 'eur' : 'usd'; };
            var v = function (k, i) { return num(D[k][i || 0]) || 0; };
            var paint = function () {
                var type = dnType(), act = document.activeElement;
                if (!num(gP) && liveGold()) gP.value = liveGold();
                if (!num(rT) && liveRate()) rT.value = liveRate();
                if (eqP && !num(eqP) && liveGold()) eqP.value = liveGold();
                if (!num(eR) && liveParity()) eR.value = liveParity();
                var gp = num(gP) || 0, rt = num(rT) || 0, par = num(eR) || liveParity();
                $('#dnGoldPWrap', pf).hidden = !((type === 'gr' || type === 'hurda') && (!gp || act === gP));
                $('#dnRateWrap', pf).hidden = !(type === 'tl' && (!rt || act === rT));
                $('#dnEurRateWrap', pf).hidden = !(type === 'eur' && (!par || act === eR));
                // Has karşılığı ve dolar tutarı
                var has = 0, usd = 0;
                if (type === 'gr') { has = v('gr'); usd = has * gp; }
                else if (type === 'hurda') { var hg = v('hurda', 0), hm = v('hurda', 1); has = hg > 0 && hm > 0 ? Math.floor(hg * hm + 1e-9) / 1000 : 0; usd = has * gp; }
                else {
                    usd = type === 'tl' ? (rt > 0 ? v('tl') / rt : 0) : type === 'eur' ? v('eur') * par : v('usd');
                    var pr = (eqP && num(eqP)) || liveGold(); has = usd > 0 && pr > 0 ? usd / pr : 0;
                }
                usd = r2(usd);
                $('#dnHas', pf).value = has > 0 ? trNum(r3(has), 3) + ' gr' : '';
                hType.value = type;
                hAmt.value = usd > 0 ? usd.toFixed(2) : '';
                // Altın borcu kutusu (yalnız nakit ödemelerde)
                var cashPay = type !== 'gr' && type !== 'hurda';
                var gc = $('#pmGoldClose', pf); if (gc) gc.hidden = !cashPay;
                var toGold = !!(chk && chk.checked && cashPay && remG > 0.0005);
                hCash.value = toGold ? 'false' : 'true';
                var gq = eqP ? (num(eqP) || 0) : 0, payU = 0, payG = 0;
                if (!cashPay) payG = r3(has);
                else if (toGold && gq > 0) { payG = Math.min(r3(usd / gq), remG); var left = usd - payG * gq; payU = left < gq * 0.001 ? 0 : r2(left); }
                else payU = usd;
                if (gc) {
                    var pNow = gq || liveGold();
                    $('#pmGoldCloseInfo', pf).innerHTML = 'Kalan altın borcu: <b>' + trNum(remG, 3) + ' gr</b>' + (pNow > 0 ? ' ≈ <b>' + money(remG * pNow) + '</b> <span class="gc-p">(bugün ' + trNum(pNow, 2) + ' $/gr)</span>' : '');
                    $('#dnGoldText', pf).textContent = 'Bu ödeme altın borcuna sayılsın' + (toGold && payG > 0 ? ' → ' + trNum(payG, 3) + ' gr' + (payU > 0.005 ? ' (altın borcu kapanıyor, artan ' + money(payU) + ' nakit borcundan düşer)' : '') : '');
                    $('#pmGoldCloseBtn', pf).disabled = !(pNow > 0);
                }
                // Hesap Sonucu
                var restU = r2(prevB - payU);
                $('#psPrev', pf).textContent = money(prevB);
                $('#psPay', pf).textContent = payU > 0 ? money(payU) : '—';
                $('#psRest', pf).textContent = money(restU);
                $('#psRestRow', pf).classList.toggle('ok', restU <= 0.005);
                if ($('#psGPay', pf)) {
                    var restG = Math.max(0, r3(remG - payG));
                    $('#psGPay', pf).textContent = payG > 0 ? trNum(payG, 3) + ' gr' : '—';
                    $('#psGRest', pf).textContent = trNum(restG, 3) + ' gr';
                    $('#psGRestRow', pf).classList.toggle('ok', restG <= 0.0005);
                }
            };
            var clearAll = function (keep) { Object.keys(D).forEach(function (k) { if (k !== keep) D[k].forEach(function (i) { i.value = ''; }); }); };
            pf.addEventListener('input', function (e) {
                var k = e.target.dataset && e.target.dataset.dn;
                if (k && e.target.value.trim() !== '') clearAll(k);   // aynı anda tek ödeme türü
                paint();
            });
            pf.addEventListener('change', paint);
            pf.addEventListener('focusout', function () { setTimeout(paint, 0); });
            var gcBtn = $('#pmGoldCloseBtn', pf);
            if (gcBtn) gcBtn.addEventListener('click', function () {   // kalan altın borcu × $/gr → $ tutarı, altına sayılır
                var pr = num(eqP) || liveGold(); if (!(pr > 0) || !(remG > 0)) return;
                eqP.value = pr; clearAll(); D.usd[0].value = r2(remG * pr).toFixed(2); chk.checked = true; paint();
            });
            var cb = $('#pmCloseBal', pf);
            if (cb) cb.addEventListener('click', function () {   // kalan bakiyenin tamamı dolar ödemesi
                clearAll(); D.usd[0].value = prevB.toFixed(2); if (chk) chk.checked = false; paint(); D.usd[0].focus();
            });
            pf.addEventListener('submit', function () { paint(); }, true);
            document.addEventListener('mt:ticker', paint);
            paint();
        }

        // ---------------- Gider formu: ₺ ÷ kur = $ önizleme ----------------
        var ef = $('[data-expense-form]', root);
        if (ef) {
            var ea = $('[data-exp="amount"]', ef), er = $('[data-exp="rate"]', ef), ep = $('#expenseUsdPreview', ef);
            var autoRate = null;
            var prev = function () {
                var a = num(ea), r = num(er);
                if (a !== null && a >= 0 && r > 0) ep.textContent = '= ' + money(a / r);
                else ep.textContent = autoRate && String(r) === String(autoRate) ? 'Canlı kur otomatik alındı: ' + trNum(autoRate, 2) + ' (üst çubuk · Satış)' : '';
            };
            ef.addEventListener('input', prev);
            var fill = function () { if (!er.value && window.__mtLT && window.__mtLT.usd[1] > 0) { autoRate = Math.round(window.__mtLT.usd[1] * 10000) / 10000; er.value = autoRate.toString(); prev(); } };
            document.addEventListener('mt:ticker', fill); fill(); prev();
        }
    }
    window.mtInitForms = initForms;
    initForms(document);

    // ---------------- Açılır pencere formları (HTML'deki .confirm-modal) ----------------
    // data-modal işaretli bağlantılar sayfayı değiştirmeden formu sunucudan alıp pencere olarak açar.
    // Sayfa doğrudan açıldıysa (ör. kayıt hatası sonrası) pencere zaten açık gelir; kapatınca geri dönülür.
    function wireModal(m, injected) {
        if (m.__wired) return; m.__wired = true;
        function close() {
            window.__dropImg = null;   // vazgeçildi: butona bırakılan resim bir sonraki siparişe taşınmasın
            // data-next: kapatınca başka bir kart açılsın (ör. müşteri yokken Yeni Sipariş uyarısı → Yeni Müşteri kartı)
            var next = m.dataset.next;
            if (next) {
                if (!injected) { location.href = next; return; }
                m.classList.remove('open'); setTimeout(function () { m.remove(); }, 200);
                var a = document.createElement('a'); a.href = next; a.setAttribute('data-modal', ''); a.hidden = true;
                document.body.appendChild(a); a.click(); a.remove();
                return;
            }
            if (injected) { m.classList.remove('open'); setTimeout(function () { m.remove(); }, 200); }
            // Pencere ayrı bir sayfa sayılmaz: kapatınca altında kalan (gelinen) sayfaya dönülür
            else if (window.mtHasPrev && window.mtHasPrev()) window.mtBack();
            else if (m.dataset.back) location.href = m.dataset.back;
            else history.back();
        }
        m.__close = close;
        // Boş alana tıklama: basış da bırakış da arka planda olmalı. Yoksa kartın dışına taşan bir
        // listeden seçim (liste basışta kapanınca tıklama arka plana düşer) pencereyi kapatıyordu.
        var downOnBg = false;
        m.addEventListener('mousedown', function (e) { downOnBg = e.target === m; });
        m.addEventListener('click', function (e) {
            if (e.target.closest('.x-close, [data-close]')) { e.preventDefault(); close(); return; }
            if (e.target === m && downOnBg) { e.preventDefault(); close(); }
            downOnBg = false;
        });
        document.addEventListener('keydown', function esc(e) {
            if (e.key === 'Escape' && document.contains(m) && m.classList.contains('open')) { close(); if (injected) document.removeEventListener('keydown', esc); }
        });
        var first = m.querySelector('[autofocus], input:not([type=hidden]):not([type=file]):not([readonly]), select');
        if (first) setTimeout(function () { try { first.focus(); } catch (e) { } }, 60);
    }
    $$('.confirm-modal[data-standalone]').forEach(function (m) { wireModal(m, false); });

    // Resmi kaldır (×) — sipariş / müşteri resmi
    document.addEventListener('click', function (e) {
        var x = e.target.closest('.thumb-x'); if (!x) return;
        e.preventDefault(); e.stopPropagation();
        var form = x.closest('form'), thumb = x.closest('.thumb');
        if (form) {
            form.__rawImage = form.__origFile = null;
            $$('[name="ImageData"]', form).forEach(function (h) { h.value = ''; });
            var rm = form.querySelector('[name="RemoveImage"]'); if (rm) rm.checked = true;
            $$('input[type=file]', form).forEach(function (i) { i.value = ''; });
        }
        if (thumb) { $$('img', thumb).forEach(function (i) { i.remove(); }); if (!thumb.firstChild || thumb.firstChild === x) thumb.insertBefore(document.createTextNode(thumb.dataset.ph || '＋'), x); }
    });
    // Sesle yaz (Türkçe) — HTML'deki mikrofon düğmesi
    document.addEventListener('click', function (e) {
        var b = e.target.closest('.mic-btn'); if (!b) return;
        var SR = window.SpeechRecognition || window.webkitSpeechRecognition;
        var el = b.parentElement.querySelector('input, textarea'); if (!el) return;
        if (!SR) { mtFlash('Bu tarayıcı sesli yazmayı desteklemiyor (Chrome/Edge kullanın).', 'err'); return; }
        if (b.__rec) { try { b.__rec.stop(); } catch (x) { } return; }
        var rec = new SR(), base = el.value.trim(); rec.lang = 'tr-TR'; rec.continuous = true; rec.interimResults = true;
        rec.onresult = function (ev) {
            var fin = '', tmp = '';
            for (var i = ev.resultIndex; i < ev.results.length; i++) { var t = ev.results[i][0].transcript; if (ev.results[i].isFinal) fin += t; else tmp += t; }
            if (fin) base += (base ? ' ' : '') + fin.trim();
            el.value = (base + (tmp ? (base ? ' ' : '') + tmp : '')).trim();
            el.dispatchEvent(new Event('input', { bubbles: true }));
        };
        rec.onend = function () { b.__rec = null; b.classList.remove('rec'); };
        b.__rec = rec; b.classList.add('rec'); try { rec.start(); } catch (x) { b.__rec = null; b.classList.remove('rec'); }
    });
    document.addEventListener('click', async function (e) {
        var a = e.target.closest('[data-modal]'); if (!a || e.ctrlKey || e.metaKey || e.shiftKey) return;
        var url = a.getAttribute('href') || a.dataset.href || a.dataset.modal;
        e.preventDefault(); e.stopPropagation();
        try {
            var res = await fetch(url, { headers: { 'X-Modal': '1' }, credentials: 'same-origin' });
            if (!res.ok || res.redirected) { location.href = url; return; }
            var wrap = document.createElement('div'); wrap.innerHTML = await res.text();
            var m = wrap.querySelector('.confirm-modal'); if (!m) { location.href = url; return; }
            mountModal(m);
            // "Yeni Sipariş" butonuna bırakılan resim: sipariş kartı açılınca resim alanına eklenir
            if (window.__dropImg) {
                if (m.querySelector('#recordImage') && window.__dzGive) { window.__dzGive('recordImage', window.__dropImg); window.__dropImg = null; }
                else if (m.querySelector('#profileFile') && window.__dzGive) { window.__dzGive('profileFile', window.__dropImg); window.__dropImg = null; }   // Yeni Müşteri butonuna bırakılan resim → profil resmi
                else if (m.id !== 'pickCustModal') window.__dropImg = null;
            }
        } catch (err) { location.href = url; }
    }, true);

    // Sunucudan gelen pencereyi sayfaya ekleyip açar
    function mountModal(m) {
        document.body.appendChild(m);
        m.removeAttribute('data-standalone'); m.classList.add('open');
        // Düzenleme kaydedilince bu sayfaya dönülsün
        m.querySelectorAll('input[data-return-url]').forEach(function (i) { if (!i.value) i.value = location.pathname + location.search; });
        // Yeni müşteri: Müşteriler sayfasındayken eklenirse kayıttan sonra listeye dönülür (yeni satır yeşil yanar)
        var fromList = m.querySelector('input[data-from-list]');
        if (fromList && document.querySelector('#custList, #mbCustList')) fromList.value = 'true';
        initForms(m); wireModal(m, true);
        if (window.mtCustDd) window.mtCustDd(m);   // Kasadan ödeme: müşteri listesi açık gelir
        m.querySelectorAll('script').forEach(function (old) { var s = document.createElement('script'); s.textContent = old.textContent; old.replaceWith(s); });
        // Sipariş düzenleme formu sayfa yenilenmeden kaydedilir (resim filigranı sonrası of.submit() de buraya düşer)
        $$('form', m).forEach(function (f) {
            if (f.querySelector('input[data-return-url]')) f.submit = function () { ajaxSave(f, m); };
        });
    }

    // ---------------- Kasadan ödeme: müşteri seçilince kart o müşteriyle yeniden yüklenir ----------------
    // (önceki bakiye, altın borcu, "Kalanı tahsil et" müşteriye göre gelir; sonra ödeme kutuları doldurulur)
    document.addEventListener('change', async function (e) {
        var inp = e.target; if (inp.id !== 'pmCust') return;
        var m = inp.closest('.confirm-modal'), dl = m && m.querySelector('#pmCustList'); if (!dl) return;
        var name = inp.value.trim().toLocaleLowerCase('tr-TR');
        var opt = $$('option', dl).filter(function (o) { return o.value.toLocaleLowerCase('tr-TR') === name; })[0];
        var hid = m.querySelector('[data-cust-id]');
        var cleared = !name && !!hid;                           // ✕ ile silindi: kart müşterisiz hâline döner
        if (!opt && !cleared) { if (hid) hid.remove(); return; }   // listede yok: kayıtta sunucu uyarır
        if (opt && hid && hid.value === opt.dataset.id) return;     // aynı müşteri
        var url = cleared ? dl.dataset.pickUrl : dl.dataset.pickUrl + (dl.dataset.pickUrl.indexOf('?') < 0 ? '?' : '&') + 'customerId=' + opt.dataset.id;
        try {
            var res = await fetch(url, { headers: { 'X-Modal': '1' }, credentials: 'same-origin' });
            if (!res.ok) return;
            var wrap = document.createElement('div'); wrap.innerHTML = await res.text();
            var n = wrap.querySelector('.confirm-modal'); if (!n) return;
            var ret = m.querySelector('input[data-return-url]');
            // Girilmiş kutular (tutar, gr, hurda, tarih, açıklama, fiyat/kur) yeni karta taşınır
            var keep = {};
            $$('.dn-grid input[id]:not([readonly]), .dn-grid textarea[id]', m).forEach(function (x) {
                if (x.id !== 'pmCust' && x.type !== 'checkbox' && x.value !== '') keep[x.id] = x.value;
            });
            // Pencere kapanıp açılmasın: yalnız içindeki kart (form) yenisiyle değiştirilir
            var of = m.querySelector('form'), nf = n.querySelector('form'); if (!of || !nf) return;
            Object.keys(keep).forEach(function (id) { var x = nf.querySelector('#' + id); if (x) x.value = keep[id]; });
            nf.style.setProperty('animation', 'none', 'important');   // açılış animasyonu oynamasın, kart yerinde değişsin
            of.replaceWith(nf); n = m;
            initForms(m);
            if (window.mtCustDd) window.mtCustDd(m);
            if (!m.hasAttribute('data-standalone')) nf.submit = function () { ajaxSave(nf, m); };
            var r2 = n.querySelector('input[data-return-url]'); if (ret && r2) r2.value = ret.value;
            var any = $$('[data-dn]', n).filter(function (x) { return x.value.trim() !== ''; })[0];
            if (any) any.dispatchEvent(new Event('input', { bubbles: true }));   // Hesap Sonucu yeni müşteriye göre
            var f = cleared ? n.querySelector('#pmCust') : (any || n.querySelector('#dnUsd')); if (f) f.focus();
        } catch (err) { }
    });

    // ---------------- Pencerelerde Enter / Tab ile sonraki kutuya geç ----------------
    // Sırada yalnız görünen, yazılabilir kutular var (mikrofon vb. düğmeler atlanır); son kutudan sonra Kaydet'e gelinir.
    document.addEventListener('keydown', function (e) {
        if ((e.key !== 'Enter' && e.key !== 'Tab') || e.defaultPrevented || e.isComposing || e.ctrlKey || e.metaKey || e.altKey) return;
        var el = e.target, m = el.closest && el.closest('.confirm-modal, [data-inline-form]'); if (!m) return;
        var t = (el.tagName || '').toLowerCase();
        if (t === 'textarea' || t === 'button' || (t === 'input' && /^(submit|button|checkbox|radio|file)$/i.test(el.type))) return;
        if (t !== 'input' && t !== 'select') return;
        var f = el.form || m;
        var list = $$('input, select, textarea', f).filter(function (x) {
            return !x.disabled && !x.readOnly && x.type !== 'hidden' && x.tabIndex !== -1 && !/^(checkbox|radio|file)$/i.test(x.type) && x.offsetParent !== null;
        });
        var i = list.indexOf(el); if (i < 0) return;
        var back = e.key === 'Tab' && e.shiftKey;
        if (back && i === 0) return;
        e.preventDefault();
        var next = list[back ? i - 1 : i + 1];
        if (next) { next.focus(); if (next.select && next.type !== 'date') try { next.select(); } catch (_) { } }
        else if (el.id === 'pmCust') el.dispatchEvent(new Event('change', { bubbles: true }));   // kasada müşteri seçildi: kartı yükle
        else { var s = f.querySelector('button[type=submit]'); if (s) s.focus(); }
    });

    // ---------------- Sipariş düzenlemesini sayfa yenilenmeden kaydet ----------------
    // Form arka planda gönderilir. Sunucu düzenlemenin açıldığı sayfaya yönlendirir; o sayfanın
    // güncel hâlinden yalnızca [data-sync] işaretli alanlar (tablolar, toplamlar) alınıp yerine konur.
    // Böylece kaydırma konumu, arama/dönem filtresi ve seçimler korunur. Hata varsa pencere hatalarla yenilenir.
    document.addEventListener('submit', function (e) {
        var f = e.target;
        if (e.defaultPrevented || !f.querySelector || !f.querySelector('input[data-return-url]')) return;
        // Pencere ya da sayfaya gömülü form kartı (Giderler: "Gider Ekle" yan kartı)
        var m = f.closest('.confirm-modal, [data-inline-form]'); if (!m || m.hasAttribute('data-standalone')) return;
        e.preventDefault();
        ajaxSave(f, m);
    });
    async function ajaxSave(f, m) {
        // Bu sayfada yenilenecek alan yoksa (ör. Giderler) klasik gönderim: sayfa yenilenir
        if (!document.querySelector('[data-sync]')) { HTMLFormElement.prototype.submit.call(f); return; }
        if (f.__saving) return; f.__saving = true;
        var inline = m.hasAttribute('data-inline-form');
        var btns = $$('button[type=submit], button:not([type])', f); btns.forEach(function (b) { b.disabled = true; });
        var saved = false;
        try {
            var res = await fetch(f.action, { method: 'POST', body: new FormData(f), credentials: 'same-origin' });
            var doc = new DOMParser().parseFromString(await res.text(), 'text/html');
            var here = location.pathname + location.search, u = new URL(res.url);
            if (res.ok && res.redirected) {
                saved = true;
                if (u.origin !== location.origin || u.pathname + u.search !== here) { location.href = res.url; return; }
                syncPage(doc);
                if (inline) { var fresh = doc.getElementById(m.id); if (fresh) swapInline(m, fresh.querySelector('form').parentElement); exitInlineEdit(m, false); }
                else if (m.__close) m.__close(); else m.remove();
                var fl = doc.querySelector('.flash.ok'), host = document.querySelector('.home-content');
                if (fl && host) { $$('.flash', host).forEach(function (x) { x.remove(); }); host.insertBefore(fl, host.firstChild); } else fl = null;
                window.mtOkPulse(fl, doc.body.dataset.editedRec);
                return;
            }
            var nm = res.ok && doc.querySelector('.confirm-modal');
            if (!nm) throw new Error('beklenmeyen yanıt');
            // Kayıt hatası: gömülü kartta form hata mesajlarıyla yerinde yenilenir
            if (inline) { var nf = nm.querySelector('form'); if (!nf) throw new Error('form yok'); swapInline(m, nf.parentElement); return; }
            // Kayıt hatası: pencere hata mesajlarıyla yeniden açılır
            nm = document.importNode(nm, true);
            m.remove(); mountModal(nm);
        } catch (err) {
            if (saved) location.reload();                        // kayıt tamam, ekran güncellenemedi
            else HTMLFormElement.prototype.submit.call(f);      // olmazsa klasik gönderim
        } finally {
            f.__saving = false; btns.forEach(function (b) { b.disabled = false; });
        }
    }
    // ---------------- Müşteriler sayfasında yeni müşteri: sayfa yenilenmeden listeye eklenir ----------------
    document.addEventListener('submit', async function (e) {
        var f = e.target, m = f.closest && f.closest('#newCustModal');
        var list = document.querySelector('#custList, #mbCustList');
        if (e.defaultPrevented || !m || !list || m.hasAttribute('data-standalone')) return;
        e.preventDefault();
        if (f.__saving) return; f.__saving = true;
        var btns = $$('button', f), saved = false; btns.forEach(function (b) { b.disabled = true; });
        function parse(t) { return new DOMParser().parseFromString(t, 'text/html'); }
        try {
            var res = await fetch(f.action, { method: 'POST', body: new FormData(f), credentials: 'same-origin', cache: 'no-store' });
            var doc = parse(await res.text());
            if (!res.ok) throw new Error('kayıt başarısız');
            if (!res.redirected) {
                // Kayıt hatası: pencere hata mesajlarıyla yeniden açılır
                var nm = doc.querySelector('#newCustModal'); if (!nm) throw new Error('beklenmeyen yanıt');
                nm = document.importNode(nm, true); m.remove(); mountModal(nm); return;
            }
            saved = true;
            if (!doc.getElementById(list.id)) { location.href = res.url; return; }   // oturum kapanmış
            // Arama / sıralama seçiliyse liste o hâliyle alınır
            var ld = doc;
            if (location.search) ld = parse(await (await fetch(location.pathname + location.search, { credentials: 'same-origin', cache: 'no-store' })).text());
            var nl = ld.getElementById(list.id); if (!nl) throw new Error('liste yok');
            list.innerHTML = nl.innerHTML;
            var cnt = document.querySelector('.mb-count'), nc = ld.querySelector('.mb-count'); if (cnt && nc) cnt.textContent = nc.textContent;
            var s = document.getElementById('custSearch'); if (s) s.dispatchEvent(new Event('input', { bubbles: true }));
            if (m.__close) m.__close(); else m.remove();
            var a = doc.querySelector('a[data-open-after]'); if (a) document.body.appendChild(document.importNode(a, true));
            var fl = doc.querySelector('.flash.ok'), host = document.querySelector('.home-content');
            if (fl && host) { $$('.flash', host).forEach(function (x) { x.remove(); }); fl = document.importNode(fl, true); host.insertBefore(fl, host.firstChild); } else fl = null;
            window.mtOkPulse(fl, doc.body.dataset.editedRec, openAfter);
        } catch (err) {
            if (saved) location.reload();   // kayıt tamam, ekran güncellenemedi
            else mtFlash('Müşteri kaydedilemedi. Bağlantıyı kontrol edip tekrar deneyin.', 'err');
        } finally { f.__saving = false; btns.forEach(function (b) { b.disabled = false; }); }
    });
    // Gömülü form kartının içeriğini (form + betiği) sunucudan gelen yenisiyle değiştirir
    function swapInline(box, src) {
        var body = box.querySelector('form').parentElement;
        body.innerHTML = src.innerHTML;
        body.querySelectorAll('script').forEach(function (old) { var s = document.createElement('script'); s.textContent = old.textContent; old.replaceWith(s); });
        // Kayıttan sonra bu sayfaya dönülsün (düzenleme formu ReturnUrl'siz gelir)
        body.querySelectorAll('input[data-return-url]').forEach(function (i) { if (!i.value) i.value = location.pathname + location.search; });
        initForms(body);
        var f = body.querySelector('form'); if (f) f.submit = function () { ajaxSave(f, box); };
        var first = body.querySelector('select, input:not([type=hidden])'); if (first) try { first.focus(); } catch (e) { }
    }

    // ---------------- Giderler: ✎ Düzenle, ayrı pencere yerine soldaki sabit kartta ----------------
    // Kart giderin bilgileriyle dolar, başlık "Gideri Düzenle", düğme "Kaydet" olur; kartın dışı bulanıklaşır.
    // Kayıttan sonra (ya da ✕ / Esc / dışarı tıklayınca vazgeçilirse) kart "Gider Ekle" hâline döner.
    function exitInlineEdit(box, restore) {
        if (!box || !box.classList.contains('editing')) return;
        box.classList.remove('editing'); document.documentElement.classList.remove('exp-editing');
        var sh = document.getElementById('expEditShade'); if (sh) sh.remove();
        var t = box.querySelector('#expSideTitle'); if (t) t.textContent = 'Gider Ekle';
        if (restore && box.__blank != null) { var d = document.createElement('div'); d.innerHTML = box.__blank; swapInline(box, d); }
        box.__blank = null;
    }
    (function () {
        var box = document.getElementById('expSideCard'); if (!box) return;
        var editing = function () { return box.classList.contains('editing'); };
        // Kart dışını örten katman (Yeni Sipariş penceresinin arka planı gibi); kartın yeri yuvarlak köşeli boşluk olarak kesilir
        function shapeShade() {
            var s = document.getElementById('expEditShade'); if (!s) return;
            var r = box.getBoundingClientRect(), W = window.innerWidth, H = window.innerHeight;
            var x = r.left, y = r.top, x2 = r.right, y2 = r.bottom;
            var k = Math.min(parseFloat(getComputedStyle(box).borderTopLeftRadius) || 0, r.width / 2, r.height / 2);
            var a = 'A' + k + ' ' + k + ' 0 0 1 ';
            var d = 'M0 0H' + W + 'V' + H + 'H0Z' +
                'M' + (x + k) + ' ' + y + 'H' + (x2 - k) + a + x2 + ' ' + (y + k) + 'V' + (y2 - k) + a + (x2 - k) + ' ' + y2 +
                'H' + (x + k) + a + x + ' ' + (y2 - k) + 'V' + (y + k) + a + (x + k) + ' ' + y + 'Z';
            s.style.clipPath = 'path(evenodd, "' + d + '")';
        }
        function showShade() {
            if (document.getElementById('expEditShade')) { shapeShade(); return; }
            var s = document.createElement('div'); s.id = 'expEditShade'; s.setAttribute('aria-hidden', 'true');
            document.body.appendChild(s); shapeShade();
        }
        window.addEventListener('resize', shapeShade); document.addEventListener('scroll', shapeShade, true);
        if (window.ResizeObserver) new ResizeObserver(shapeShade).observe(box);
        // Düzenleme sırasında kartın dışına tıklama: vazgeç (açık onay pencereleri hariç)
        window.addEventListener('click', function (e) {
            if (!editing() || !e.target.closest || e.target.closest('#expSideCard, .confirm-modal')) return;
            e.preventDefault(); e.stopImmediatePropagation();
            exitInlineEdit(box, true);
        }, true);
        box.addEventListener('click', function (e) { if (e.target.closest('.exp-edit-x, [data-close]')) { e.preventDefault(); exitInlineEdit(box, true); } });
        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape' && editing() && !document.querySelector('.confirm-modal.open')) { e.preventDefault(); exitInlineEdit(box, true); }
        });
        // ✎ Düzenle: data-modal'ın pencere açmasından önce yakalanır (window, yakalama aşaması)
        window.addEventListener('click', async function (e) {
            var b = e.target.closest && e.target.closest('#expenseList .edit[data-href]'); if (!b) return;
            if (e.ctrlKey || e.metaKey || e.shiftKey) return;
            e.preventDefault(); e.stopImmediatePropagation();
            try {
                var res = await fetch(b.dataset.href, { headers: { 'X-Modal': '1' }, credentials: 'same-origin' });
                if (!res.ok || res.redirected) throw new Error('yanıt');
                var doc = new DOMParser().parseFromString(await res.text(), 'text/html');
                var src = doc.getElementById('expModalBody'); if (!src || !src.querySelector('form')) throw new Error('form yok');
                if (!editing()) box.__blank = box.querySelector('form').parentElement.innerHTML;   // vazgeçilince dönülecek boş kart
                swapInline(box, src);
                box.classList.add('editing'); document.documentElement.classList.add('exp-editing');
                showShade();
                var t = box.querySelector('#expSideTitle'); if (t) t.textContent = 'Gideri Düzenle';
            } catch (err) { location.href = b.dataset.href; }
        }, true);
    })();
    function syncPage(doc) {
        // Kaydırma konumlarını sakla (sayfa ve kaydırılan kutular)
        var scrolls = [[document.scrollingElement, document.scrollingElement.scrollTop]];
        $$('[data-sync="html"]').forEach(function (el) {
            for (var p = el; p && p !== document.body; p = p.parentElement) if (p.scrollTop > 0) scrolls.push([p, p.scrollTop]);
        });
        $$('[data-sync][id]').forEach(function (el) {
            var n = doc.getElementById(el.id); if (!n) return;
            if (el.dataset.sync === 'html') {
                // Seçili kutular yenilenen satırlarda da seçili kalsın
                var sel = $$('.hsel-box:checked', el).map(function (b) { return b.dataset.key; });
                el.innerHTML = n.innerHTML;
                sel.forEach(function (k) { var b = el.querySelector('.hsel-box[data-key="' + k + '"]'); if (b) b.checked = true; });
                var any = el.querySelector('.hsel-box'); if (any) any.dispatchEvent(new Event('change', { bubbles: true }));
            } else {
                el.innerHTML = n.innerHTML; el.className = n.className; el.hidden = n.hidden;
                if (n.dataset.goldValue !== undefined) el.dataset.goldValue = n.dataset.goldValue;
            }
        });
        if (window.mtGoldVals) window.mtGoldVals();
        // Arama ve dönem filtrelerini yeni satırlara yeniden uygula
        $$('.hs-filter input').forEach(function (i) { i.dispatchEvent(new Event('input', { bubbles: true })); });
        $$('.hs-filter select').forEach(function (s) { s.dispatchEvent(new Event('change', { bubbles: true })); });
        if (window.mtFit) window.mtFit();
        scrolls.forEach(function (x) { x[0].scrollTop = x[1]; });
    }

    // ---------------- Giderler: fare tekerleği yalnızca Giderler listesini kaydırır ----------------
    // Sayfanın geri kalanı (üst satır, "Gider Ekle" kartı) sabit kalır. Telefonda (≤760px) sayfa normal kayar.
    (function () {
        var hc = document.querySelector('.home-content.exp-mode'); if (!hc) return;
        hc.addEventListener('wheel', function (e) {
            if (window.innerWidth <= 760 || e.ctrlKey) return;   // Ctrl+tekerlek: yakınlaştırma serbest
            if (e.target.closest && e.target.closest('.exp-list-card, .confirm-modal')) return;
            e.preventDefault();
        }, { passive: false });
    })();
    // Pencere ile sayfadaki kart aynı kimlikleri taşıyabilir (Giderler: yan kart + düzenleme penceresi):
    // etikete tıklanınca kendi kutusundaki alana odaklanılsın
    document.addEventListener('click', function (e) {
        var l = e.target.closest && e.target.closest('label[for]'); if (!l) return;
        var box = l.closest('.confirm-modal, [data-inline-form]'); if (!box) return;
        var t = box.querySelector('#' + CSS.escape(l.htmlFor));
        if (t && document.getElementById(l.htmlFor) !== t) { e.preventDefault(); t.focus(); }
    });

    // ---------------- Silme: sayfa yenilenmeden çöp kutusuna taşı ----------------
    // Aynı sayfaya dönülüyorsa [data-sync] alanları güncellenir ve "Geri al" balonu açılır.
    // Müşteri silme: Müşteriler listesindeyken aşağıda ayrıca ele alınır; müşteri sayfasından silinince listeye gidilir
    var DEL_RX = /\/((Orders|Payments|Expenses)\/(Delete|DeleteMany)|Kasa\/DeleteSelected|Customers\/DeleteMovements)(\/|\?|$)/i;
    function showUndo(doc) {
        var old = document.getElementById('undoBar'); if (old) old.remove();
        var nb = doc.getElementById('undoBar'), host = document.querySelector('.home-content');
        if (!nb || !host) return;
        nb = document.importNode(nb, true); $$('.flash.ok, .flash.err').forEach(function (x) { x.remove(); });
        host.insertBefore(nb, host.firstChild); placeTop(nb);
        setTimeout(function () { if (!nb.isConnected) return; nb.classList.add('out'); setTimeout(function () { nb.remove(); }, 320); }, 10000);
    }
    document.addEventListener('submit', async function (e) {
        var f = e.target;
        if (e.defaultPrevented || !f.action || (f.method || '').toLowerCase() !== 'post' || !DEL_RX.test(new URL(f.action, location.href).pathname)) return;
        if (!document.querySelector('[data-sync]')) return;   // güncellenecek alan yok: klasik gönderim
        e.preventDefault();
        if (f.__busy) return; f.__busy = true;
        try {
            var res = await fetch(f.action, { method: 'POST', body: new FormData(f, e.submitter || undefined), credentials: 'same-origin' });
            var u = new URL(res.url);
            if (!res.ok || u.origin !== location.origin || u.pathname + u.search !== location.pathname + location.search) { location.href = res.url; return; }
            var doc = new DOMParser().parseFromString(await res.text(), 'text/html');
            var m = f.closest('.confirm-modal'); if (m) m.classList.remove('open');
            syncPage(doc);
            showUndo(doc);
        } catch (err) { HTMLFormElement.prototype.submit.call(f); }
        finally { f.__busy = false; }
    });

    // Müşteriler listesinde müşteri silme: liste yerinde güncellenir
    document.addEventListener('submit', async function (e) {
        var f = e.target, list = document.getElementById('custList');
        if (e.defaultPrevented || !list || !list.contains(f) || !/\/Customers\/Delete(\/|\?|$)/i.test(f.action || '')) return;
        e.preventDefault();
        if (f.__busy) return; f.__busy = true;
        var saved = false;
        try {
            var res = await fetch(f.action, { method: 'POST', body: new FormData(f), credentials: 'same-origin', cache: 'no-store' });
            if (!res.ok) throw new Error('silinemedi');
            saved = true;
            var doc = new DOMParser().parseFromString(await res.text(), 'text/html');
            if (!doc.getElementById('custList')) { location.href = res.url; return; }   // oturum kapanmış
            var li = f.closest('li'); if (li) li.remove();
            var np = doc.querySelector('.trash-qa .count-pill, .trash-btn .count-pill');
            if (np) $$('.trash-qa .count-pill, .trash-btn .count-pill').forEach(function (p) { p.textContent = np.textContent; });
            var s = document.getElementById('custSearch'); if (s) s.dispatchEvent(new Event('input', { bubbles: true }));
            showUndo(doc);
        } catch (err) {
            if (saved) location.reload(); else mtFlash('Müşteri silinemedi. Sayfayı yenileyip tekrar deneyin.', 'err');
        } finally { f.__busy = false; }
    });

    // ---------------- "Geri al" çubuğu: sayfa yenilenmeden geri getir ----------------
    // Arka planda gönderilir; aynı sayfaya dönülüyorsa yalnızca [data-sync] alanları güncellenir, çubuk animasyonla kapanır.
    document.addEventListener('submit', async function (e) {
        var f = e.target, bar = f.closest && f.closest('#undoBar');
        if (!bar || e.defaultPrevented) return;
        // Müşteri geri alınınca müşterinin sayfası açılır: klasik gönderim (yoksa "Geri alındı" mesajı arka plandaki yanıtta kaybolur)
        var it = f.querySelector('[name="items"]'); if (it && /^customer:\d+$/.test(it.value)) return;
        e.preventDefault();
        if (f.__busy) return; f.__busy = true;
        var btn = f.querySelector('button'); if (btn) btn.disabled = true;
        try {
            var res = await fetch(f.action, { method: 'POST', body: new FormData(f), credentials: 'same-origin' });
            var u = new URL(res.url);
            if (!res.ok || u.origin !== location.origin || u.pathname + u.search !== location.pathname + location.search || !document.querySelector('[data-sync]')) { location.href = res.url; return; }
            var doc = new DOMParser().parseFromString(await res.text(), 'text/html');
            syncPage(doc);
            bar.remove();   // yerine yeşil "Geri alındı" balonu gelir
            var fl = doc.querySelector('.flash.ok'), host = document.querySelector('.home-content');
            if (fl && host) { $$('.flash', host).forEach(function (x) { x.remove(); }); host.insertBefore(fl, host.firstChild); } else fl = null;
            window.mtOkPulse(fl);
        } catch (err) { HTMLFormElement.prototype.submit.call(f); }
    });

    // ---------------- Çöp Kutusu: "…" ile kesilen yazının tamamı ----------------
    // Fare gelince hemen balon çıkar (yalnız yazı kesilmişse); dokunmatikte ada dokununca satırda açılır/kapanır.
    (function () {
        var tip = null, cur = null;
        function isCut(el) { return el.scrollWidth > el.clientWidth + 1; }
        function full(el) { if (el.title) { el.dataset.full = el.title; el.removeAttribute('title'); } return el.dataset.full || el.textContent.trim(); }
        function hide() { if (tip) tip.classList.remove('on'); cur = null; }
        document.addEventListener('mouseover', function (e) {
            var el = e.target.closest && e.target.closest('.trash-row .tr-t');
            if (el === cur) return;
            hide(); if (!el) return;
            var txt = full(el);   // tarayıcının gecikmeli kendi kutusu da çıkmasın
            if (el.classList.contains('full') || !isCut(el)) { el.classList.remove('cut'); return; }
            el.classList.add('cut'); cur = el;
            if (!tip) { tip = document.createElement('div'); tip.className = 'tr-tip'; tip.setAttribute('role', 'tooltip'); }
            document.body.appendChild(tip);   // açık pencerelerin üstünde dursun
            tip.textContent = txt;
            var r = el.getBoundingClientRect(), vw = document.documentElement.clientWidth, tw = tip.offsetWidth, th = tip.offsetHeight;
            var x = Math.max(8, Math.min(r.left - 12, vw - tw - 8));
            var y = r.top - th - 8; if (y < 8) y = r.bottom + 8;   // üstte yer yoksa altta
            tip.style.left = x + 'px'; tip.style.top = y + 'px';
            requestAnimationFrame(function () { if (cur === el) tip.classList.add('on'); });
        });
        document.addEventListener('scroll', hide, true);
        document.addEventListener('pointerup', function (e) {
            if (e.pointerType === 'mouse') return;
            var el = e.target.closest && e.target.closest('.trash-row .tr-t'); if (!el) return;
            full(el);
            if (el.classList.contains('full') || isCut(el)) { el.classList.toggle('full'); hide(); }
        });
    })();

    // ---------------- Çöp Kutusu: Geri al / Kalıcı sil / Boşalt sayfa yenilenmeden ----------------
    // Pencere (#trashModal) ve Admin Paneli kartı açık kalır; liste, sayaçlar ve arkadaki sayfa yerinde güncellenir.
    var TRASH_RX = /\/Trash\/(Restore|Purge|Empty)(\/|\?|$)/i;
    document.addEventListener('submit', async function (e) {
        var f = e.target;
        if (e.defaultPrevented || !f.action || (f.method || '').toLowerCase() !== 'post') return;
        var act = new URL(f.action, location.href); if (!TRASH_RX.test(act.pathname)) return;
        var m = f.closest('#trashModal'), card = f.closest('[data-card="trash"]'); if (!m && !card) return;
        e.preventDefault();
        if (f.__busy) return; f.__busy = true;
        var btns = $$('button', f); btns.forEach(function (b) { b.disabled = true; });
        var emptied = /\/Empty/i.test(act.pathname);
        try {
            var fd = new FormData(f);
            // Pencere: sunucu arkadaki sayfanın güncel hâline yönlendirsin (oradan yalnız değişen alanlar alınır)
            if (m && !m.hasAttribute('data-standalone')) fd.set('returnUrl', location.pathname + location.search);
            var res = await fetch(f.action, { method: 'POST', body: fd, credentials: 'same-origin' });
            if (!res.ok) throw new Error('çöp kutusu işlemi başarısız');
            var doc = new DOMParser().parseFromString(await res.text(), 'text/html');
            // Arkadaki sayfa: tablolar/toplamlar ve müşteri listesi
            if (m) {
                if (document.querySelector('[data-sync]')) syncPage(doc);
                var cl = document.getElementById('custList'), ncl = doc.getElementById('custList');
                if (cl && ncl) { cl.innerHTML = ncl.innerHTML; var cs = document.getElementById('custSearch'); if (cs) cs.dispatchEvent(new Event('input', { bubbles: true })); }
            }
            // Admin Paneli → Çöp Kutusu kartı
            ['trashList', 'trashSetCnt'].forEach(function (id) { var a = document.getElementById(id), b = doc.getElementById(id); if (a && b) a.innerHTML = b.innerHTML; });
            // Çöp Kutusu düğmelerindeki sayı
            var np = doc.querySelector('.trash-qa .count-pill, .trash-btn .count-pill');
            if (np) $$('.trash-qa .count-pill, .trash-btn .count-pill').forEach(function (p) { p.textContent = np.textContent; });
            // Pencere: boşaltınca kapanır; değilse içeriği yerinde yenilenir
            if (m && emptied) { if (m.__close) m.__close(); }
            else if (m) {
                var nm = doc.getElementById('trashModal');
                if (!nm) {
                    var r2 = await fetch(act.pathname.replace(/\/(Restore|Purge|Empty).*$/i, ''), { headers: { 'X-Modal': '1' }, credentials: 'same-origin' });
                    var w = document.createElement('div'); w.innerHTML = await r2.text(); nm = w.querySelector('#trashModal');
                }
                var oc = m.querySelector('.confirm-card'), nc = nm && nm.querySelector('.confirm-card');
                if (oc && nc) oc.innerHTML = nc.innerHTML;
            }
            // Bilgi mesajı (Geri alındı / Kalıcı olarak silindi / hata)
            var fl = doc.querySelector('.flash'), host = document.querySelector('.home-content');
            if (fl && host) { $$('.flash', host).forEach(function (x) { x.remove(); }); host.insertBefore(fl, host.firstChild); if (fl.classList.contains('ok')) window.mtOkPulse(fl); else window.mtErrPulse(fl); }
        } catch (err) { HTMLFormElement.prototype.submit.call(f); }
        finally { f.__busy = false; btns.forEach(function (b) { b.disabled = false; }); }
    });
})();

// ---------------- Boş durum kutuları (HTML: "ARAYÜZ: BOŞ DURUM ÇİZİMLERİ") ----------------
// Her kutu iki blok taşır: .es-def (hiç kayıt yok) ve .es-nf (arama/dönem sonucu boş).
// mtEmptyNf(id, nf, başlık?, alt yazı?) ile hangisinin görüneceği seçilir.
(function () {
    var ic = {
        ring: '<svg viewBox="0 0 96 96" fill="none"><circle cx="48" cy="48" r="44" fill="var(--teal)" fill-opacity=".08"/><path d="M38 20h20l6 9-16 12-16-12z" fill="var(--amber)" fill-opacity=".85"/><circle cx="48" cy="58" r="20" stroke="var(--teal)" stroke-width="5"/><circle cx="72" cy="28" r="3" fill="var(--amber)"/><circle cx="22" cy="40" r="2" fill="var(--teal)"/></svg>',
        user: '<svg viewBox="0 0 96 96" fill="none"><circle cx="48" cy="48" r="44" fill="var(--teal)" fill-opacity=".08"/><circle cx="48" cy="38" r="13" fill="var(--teal)" fill-opacity=".75"/><path d="M24 74c3-13 13-19 24-19s21 6 24 19" fill="var(--teal)" fill-opacity=".45"/><circle cx="74" cy="26" r="9" fill="var(--amber)"/><path d="M74 21v10M69 26h10" stroke="#fff" stroke-width="2.5" stroke-linecap="round"/></svg>',
        cash: '<svg viewBox="0 0 96 96" fill="none"><circle cx="48" cy="48" r="44" fill="var(--teal)" fill-opacity=".08"/><rect x="18" y="32" width="60" height="34" rx="6" fill="var(--teal)" fill-opacity=".7"/><circle cx="48" cy="49" r="9" fill="var(--panel)"/><text x="48" y="53.5" text-anchor="middle" font-size="12" font-weight="700" fill="var(--teal)">$</text><rect x="24" y="24" width="48" height="6" rx="3" fill="var(--amber)" fill-opacity=".8"/></svg>',
        list: '<svg viewBox="0 0 96 96" fill="none"><circle cx="48" cy="48" r="44" fill="var(--teal)" fill-opacity=".08"/><rect x="26" y="20" width="44" height="56" rx="6" fill="var(--panel)" stroke="var(--teal)" stroke-width="3"/><path d="M35 36h26M35 46h26M35 56h16" stroke="var(--amber)" stroke-width="4" stroke-linecap="round"/></svg>'
    };
    var NF_SUB = 'Aramanıza uyan kayıt yok. Aramayı değiştirin veya temizleyin.';
    // id: [ikon, başlık, alt yazı, düğme yazısı, tıklanacak öğe, "bulunamadı" başlığı]
    var ES = {
        homeRecentEmptyNote: ['ring', 'Henüz sipariş yok', 'İlk siparişinizi kaydedin; fotoğrafıyla birlikte burada görünür.', 'İlk siparişi ekle', '#fmSide a[data-k="order"]', 'Sonuç bulunamadı'],
        recordsEmptyNote: ['ring', 'Bu müşteri için sipariş yok', 'Fotoğraf, fiyat ve tarih girerek ilk siparişi ekleyin.', '+ İlk siparişi ekle', '#newRecordBtn', 'Sonuç bulunamadı'],
        custEmptyNote: ['user', 'Henüz müşteri yok', 'İlk müşterinizi kaydedin; siparişlerini ve ödemelerini takip edin.', 'Yeni Müşteri', '#custNewBtn', 'Kayıtlı müşteri bulunamadı'],
        historyEmptyNote: ['cash', 'Henüz hareket yok', 'Sipariş ve ödeme ekledikçe hesap burada oluşur.', null, null, 'Sonuç bulunamadı'],
        kasaEmptyNote: ['cash', 'Kasa boş', 'Ödeme ve giderler burada tarih sırasıyla listelenir.', null, null, 'Sonuç bulunamadı'],
        expenseEmptyNote: ['list', 'Henüz gider yok', '“Gider Ekle” ile ilk giderinizi ekleyin; kategoriye göre raporlanır.', null, null, null]
    };
    Object.keys(ES).forEach(function (id) {
        var el = document.getElementById(id); if (!el) return;
        var c = ES[id];
        el.innerHTML = '<div class="es es-def">' + ic[c[0]] + '<div class="es-t">' + c[1] + '</div><div class="es-s">' + c[2] + '</div>'
            + (c[3] ? '<button type="button" class="btn sm">' + c[3] + '</button>' : '') + '</div>'
            + (c[5] ? '<div class="es es-nf">' + ic[c[0]] + '<div class="es-t">' + c[5] + '</div><div class="es-s">' + NF_SUB + '</div></div>' : '');
        if (c[3]) el.querySelector('.es-def button').addEventListener('click', function () { var t = document.querySelector(c[4]); if (t) t.click(); });
    });
    window.mtEmptyNf = function (id, nf, title, sub) {
        var el = document.getElementById(id); if (!el) return;
        el.classList.toggle('nf', !!nf);
        var b = el.querySelector('.es-nf'); if (!b) return;
        if (!b.dataset.t) { b.dataset.t = b.querySelector('.es-t').textContent; b.dataset.s = b.querySelector('.es-s').textContent; }
        b.querySelector('.es-t').textContent = title || b.dataset.t;
        b.querySelector('.es-s').textContent = sub || b.dataset.s;
    };
})();

// ---------------- GERİ: önceki sayfaya dön ----------------
// Gezilen sayfalar oturum boyunca bir yığında tutulur. Aynı sayfada kalan işlemler (filtre, sıralama,
// sekme, kayıt sonrası yönlendirme) yeni adım sayılmaz; böylece "Geri" her zaman bu sayfaya
// nereden gelindiyse oraya döner. Sayfadaki geri düğmesi [data-back] ve klavyedeki Backspace aynı işi yapar.
(function () {
    'use strict';
    var KEY = 'mt_nav', FLAG = 'mt_navback', MAX = 60;
    function ss(k, v) { try { if (v === undefined) return sessionStorage.getItem(k); if (v === null) sessionStorage.removeItem(k); else sessionStorage.setItem(k, v); } catch (e) { return null; } }
    function load() { try { var a = JSON.parse(ss(KEY) || '[]'); return Array.isArray(a) ? a : []; } catch (e) { return []; } }
    function save(a) { if (a.length > MAX) a = a.slice(a.length - MAX); ss(KEY, JSON.stringify(a)); }
    // Sayfa kimliği: yol (sorgu dizesi hariç). "/", "/Home", "/Home/Index" aynı sayfadır.
    // Yalnızca "tab" parametresi ayrı bir adım sayılır (ör. müşteri sayfası ⇄ hesap hareketleri).
    function pathKey(u) {
        var p;
        try { p = new URL(u, location.href).pathname; } catch (e) { p = '/'; }
        p = decodeURIComponent(p).toLowerCase().replace(/\/index$/, '').replace(/\/+$/, '');
        if (p === '' || p === '/home') p = '/';
        return p;
    }
    function pageKey(u) {
        var t = null;
        try { t = new URL(u, location.href).searchParams.get('tab'); } catch (e) { }
        return pathKey(u) + (t ? '?tab=' + t.toLowerCase() : '');
    }
    // Giriş sayfaları geçmişe yazılmaz
    if (/^\/account\//.test(pageKey(location.href))) return;
    // Açılır kart / pencere olarak gelen sayfalar (Yeni Sipariş, Ödeme Ekle, Borç Ekle, Müşteri formu…)
    // bir adım sayılmaz: Geri, pencerenin altındaki (gelinen) sayfaya döner.
    var modalPage = !!document.querySelector('.confirm-modal[data-standalone]');
    window.mtHasPrev = function () {
        var k = pageKey(location.href);
        return load().some(function (x) { return x.k !== k; });
    };

    // Sol menü hedef sayfayı arka planda önceden çizer (prerender). O sırada yapılan sessionStorage
    // yazımları tarayıcı tarafından atılır; bu yüzden kayıt, sayfa gerçekten açıldığında yapılır.
    function record() {
    if (modalPage) { ss(FLAG, null); return; }
    var here = location.href, hereKey = pageKey(here);
    var nav = (performance.getEntriesByType && performance.getEntriesByType('navigation')[0] || {}).type || '';
    var st = load(), top = st[st.length - 1];
    if (ss(FLAG) === '1') {
        // Geri düğmesiyle gelindi: yığın zaten kısaltıldı
        ss(FLAG, null);
        if (top && top.k === hereKey) top.u = here; else st.push({ k: hereKey, u: here });
    } else if (top && top.k === hereKey) {
        top.u = here;                                   // aynı sayfa: yenileme, filtre, kayıt sonrası dönüş
    } else if (nav === 'back_forward') {
        // Tarayıcının kendi geri/ileri tuşu: yığında bu sayfaya kadar geri sar
        var i = -1;
        for (var j = st.length - 1; j >= 0; j--) if (st[j].k === hereKey) { i = j; break; }
        if (i >= 0) { st.length = i + 1; st[i].u = here; } else st.push({ k: hereKey, u: here });
    } else {
        st.push({ k: hereKey, u: here });
    }
    save(st);
    }
    if (document.prerendering) document.addEventListener('prerenderingchange', record, { once: true }); else record();

    // Sayfada adres değişirse (ör. müşteri sekmesi replaceState ile) dönüşte o hâli açılsın
    window.addEventListener('pagehide', function () {
        var a = load(), t = a[a.length - 1];
        if (t && t.k === pageKey(location.href)) { t.u = location.href; save(a); }
    });
    // Tarayıcı önbelleğinden geri gelindiyse yığını bu sayfaya göre düzelt
    window.addEventListener('pageshow', function (e) {
        if (!e.persisted || modalPage) return;
        var a = load(), k = pageKey(location.href), i = -1;
        for (var j = a.length - 1; j >= 0; j--) if (a[j].k === k) { i = j; break; }
        if (i >= 0) a.length = i + 1; else a.push({ k: k, u: location.href });
        a[a.length - 1].u = location.href; save(a);
        ss(FLAG, null);
    });

    // Sayfa içinde bölüm değişince (history.replaceState ile adres güncellendikten sonra) çağrılır:
    // yeni bölüm bir adım olarak eklenir; bir önceki bölüme dönüldüyse o adım çıkarılır.
    window.mtNavSync = function () {
        var a = load(), k = pageKey(location.href), t = a[a.length - 1], p = a[a.length - 2];
        if (t && t.k === k) t.u = location.href;
        else if (p && p.k === k) { a.pop(); p.u = location.href; }
        else a.push({ k: k, u: location.href });
        save(a);
    };

    window.mtBack = function () {
        var a = load(), k = pageKey(location.href);
        while (a.length && a[a.length - 1].k === k) a.pop();   // bu sayfayı çıkar
        var prev = a[a.length - 1];
        save(a);
        // Önceki adım aynı sayfanın başka bir bölümüyse sayfayı yenilemeden o bölüme geç
        if (prev && pathKey(prev.u) === pathKey(location.href) && typeof window.mtSubBack === 'function') {
            window.mtSubBack(prev.u);
            return;
        }
        ss(FLAG, '1');
        location.href = prev ? prev.u : '/';                    // önceki yoksa ana sayfa
    };

    document.addEventListener('click', function (e) {
        var b = e.target.closest && e.target.closest('[data-back]');
        // Modal kabındaki data-back yalnızca "kapatınca dönülecek adres"tir; geri düğmesi değildir
        if (!b || b.classList.contains('confirm-modal')) return;
        e.preventDefault();
        window.mtBack();
    });

    // Klavyedeki geri (Backspace) tuşu: yazı alanında değilken ve açık pencere yokken önceki sayfaya döner
    function isTyping(el) {
        if (!el || el === document.body) return false;
        if (el.isContentEditable) return true;
        var t = (el.tagName || '').toLowerCase();
        if (t === 'textarea' || t === 'select') return true;
        if (t === 'input') return !/^(button|submit|reset|checkbox|radio|file|image|color|range)$/i.test(el.type || '');
        return false;
    }
    function modalOpen() {
        return !!document.querySelector('.confirm-modal.open, .img-modal.open, .modal.open, [role=dialog][open]');
    }
    document.addEventListener('keydown', function (e) {
        if (e.defaultPrevented || e.repeat) return;
        if (e.key !== 'Backspace' || e.ctrlKey || e.altKey || e.metaKey || e.shiftKey) return;
        if (isTyping(document.activeElement) || modalOpen()) return;
        e.preventDefault();
        window.mtBack();
    });
})();

// ---------------- Boş zorunlu kutu uyarısı (sipariş kartındaki görünüm) ----------------
// mtReqMark([el | {el, msg}]): kutu kırmızımsı olur, altında "Lütfen bu alanı doldurun." balonu çıkar,
// ilk kutuya odaklanılır. Kutuya yazılınca / seçim yapılınca o kutunun uyarısı kalkar.
// Renkler satır içi !important ile verilir: temaların kutu rengi kurallarını her zaman geçer.
(function () {
    var marks = [];
    function place(m) {
        var r = m.el.getBoundingClientRect();
        m.b.hidden = !m.el.offsetParent;
        m.b.style.left = Math.max(8, r.left) + 'px'; m.b.style.top = (r.bottom + 9) + 'px';
    }
    function unmark(m) {
        ['background-color', 'border-color', 'box-shadow'].forEach(function (p) { m.el.style.removeProperty(p); });
        m.el.classList.remove('rf-bad'); m.b.remove();
        m.el.removeEventListener('input', m.h); m.el.removeEventListener('change', m.h);
        var i = marks.indexOf(m); if (i > -1) marks.splice(i, 1);
    }
    window.mtReqUnmark = function (el) { marks.slice().forEach(function (m) { if (m.el === el) unmark(m); }); };
    window.mtReqClear = function () { marks.slice().forEach(unmark); };
    window.mtReqMark = function (items) {
        window.mtReqClear();
        items.forEach(function (it) {
            var el = it && it.el || it; if (!el || !el.style) return;
            el.classList.add('rf-bad');
            el.style.setProperty('background-color', 'var(--rf-bad-bg)', 'important');
            el.style.setProperty('border-color', 'var(--rf-bad-bd)', 'important');
            el.style.setProperty('box-shadow', 'none', 'important');
            var b = document.createElement('div'); b.className = 'rf-bubble'; b.setAttribute('role', 'alert');
            b.innerHTML = '<i>!</i><span></span>'; b.lastChild.textContent = it.msg || 'Lütfen bu alanı doldurun.';
            document.body.appendChild(b);
            var m = { el: el, b: b }; m.h = function () { unmark(m); };
            el.addEventListener('input', m.h); el.addEventListener('change', m.h);
            marks.push(m); place(m);
        });
        var f = items[0] && (items[0].el || items[0]); if (f && f.focus) try { f.focus(); } catch (e) { }
    };
    var re = function () { marks.forEach(place); };
    window.addEventListener('resize', re); document.addEventListener('scroll', re, true);
    // Pencere kapanınca / kart yenilenince balonlar kalmasın
    setInterval(function () { marks.slice().forEach(function (m) { if (!document.contains(m.el)) unmark(m); else place(m); }); }, 300);
})();

// ---------------- Yeni müşteri: telefon ya da e-postadan biri dolu olmalı ----------------
// İkisi de boşsa kayıt durur: iki kutu kırmızımsı olur, altlarında uyarı balonu, aralarında açıklayıcı bilgi balonu çıkar.
// Kutulardan birine yazılınca uyarılar ve bilgi balonu birlikte kalkar.
(function () {
    function boxes(f) { return Array.prototype.slice.call(f.querySelectorAll('[data-contact-req]')); }
    function hideInfo(f) { var i = f.querySelector('#ncContactInfo'); if (i) i.hidden = true; }
    window.addEventListener('submit', function (e) {
        var f = e.target; if (!f || !f.querySelector) return;
        var bx = boxes(f); if (bx.length < 2) return;
        if (bx.some(function (b) { return b.value.trim() !== ''; })) { hideInfo(f); return; }
        e.preventDefault(); e.stopImmediatePropagation();
        window.mtReqMark(bx.map(function (b) { return { el: b, msg: 'Telefon ya da e-postadan birini doldurun.' }; }));
        var info = f.querySelector('#ncContactInfo'); if (info) info.hidden = false;
    }, true);
    document.addEventListener('input', function (e) {
        var t = e.target; if (!t || !t.matches || !t.matches('[data-contact-req]') || t.value.trim() === '') return;
        var f = t.form; if (!f) return;
        boxes(f).forEach(function (b) { window.mtReqUnmark(b); });
        hideInfo(f);
    });
})();

// ================= AYARLAR'IN HER SAYFADA ÇALIŞAN PARÇALARI =================
// HTML (musteritakip.html): toast, doBackup, OTOMATİK YEDEK, YEDEK KLASÖRÜ, GMAIL İLE GÖNDER, OTOMATİK KİLİT, KISAYOLLAR.
// Bu ayarlar HTML'deki gibi tarayıcıda (localStorage) tutulur; Ayarlar sayfasındaki kontroller de burada bağlanır.
(function () {
    'use strict';
    var $id = function (id) { return document.getElementById(id); };
    if (!$id('mainScreen')) return;   // giriş sayfaları
    function lsGet(k, d) { try { var v = localStorage.getItem(k); return v == null ? d : JSON.parse(v); } catch (e) { return d; } }
    function lsSet(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); return true; } catch (e) { return false; } }
    var pad = function (n) { return String(n).padStart(2, '0'); };

    // ---------- Bildirim (HTML: toast) ----------
    var toastT = 0;
    var toast = window.mtToast = function (msg) {
        var t = $id('toast'); if (!t) return;
        t.textContent = msg; t.classList.add('show');
        clearTimeout(toastT); toastT = setTimeout(function () { t.classList.remove('show'); }, 3500);
    };
    window.mtToken = function () { var i = document.querySelector('input[name="__RequestVerificationToken"]'); return i ? i.value : ''; };
    // "önek 05-10-2026 saat 06.20.19.uzantı" (HTML: stampName / backupFilename)
    function stampName(prefix, ext) { var d = new Date(); return prefix + ' ' + pad(d.getDate()) + '-' + pad(d.getMonth() + 1) + '-' + d.getFullYear() + ' saat ' + pad(d.getHours()) + '.' + pad(d.getMinutes()) + '.' + pad(d.getSeconds()) + '.' + ext; }
    window.mtStampName = stampName;
    // Sunucunun verdiği dosya adı (Content-Disposition)
    window.mtFileNameOf = function (res) {
        var cd = res.headers.get('Content-Disposition') || '', m = /filename\*=UTF-8''([^;]+)/i.exec(cd);
        if (m) { try { return decodeURIComponent(m[1]); } catch (e) { } }
        m = /filename="?([^";]+)"?/i.exec(cd); return m ? m[1] : '';
    };
    window.mtSaveBlob = function (name, blob) {
        var u = URL.createObjectURL(blob), a = document.createElement('a'); a.href = u; a.download = name;
        document.body.appendChild(a); a.click(); a.remove(); setTimeout(function () { URL.revokeObjectURL(u); }, 3000);
    };

    // ---------- Küçük anahtar-değer deposu (yedek klasörü tutamacı için IndexedDB) ----------
    function idb() {
        return new Promise(function (res) {
            try { var r = indexedDB.open('mt-mvc', 1); r.onupgradeneeded = function () { r.result.createObjectStore('kv'); }; r.onsuccess = function () { res(r.result); }; r.onerror = function () { res(null); }; }
            catch (e) { res(null); }
        });
    }
    function idbGet(k) { return idb().then(function (db) { return db ? new Promise(function (res) { try { var q = db.transaction('kv').objectStore('kv').get(k); q.onsuccess = function () { res(q.result || null); }; q.onerror = function () { res(null); }; } catch (e) { res(null); } }) : null; }); }
    function idbPut(k, v) { return idb().then(function (db) { if (db) return new Promise(function (res) { try { var tx = db.transaction('kv', 'readwrite'); tx.objectStore('kv').put(v, k); tx.oncomplete = res; tx.onerror = res; } catch (e) { res(); } }); }); }

    // ================= YEDEK AL / OTOMATİK YEDEK =================
    var LS_AB = 'mt_autobackup';
    var FOLDER = '<svg class="ico" viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/></svg> ';
    function getAB() {
        var c = lsGet(LS_AB, null) || {}, chip = 0;
        try { chip = Number(localStorage.getItem('mt_last_backup')) || 0; } catch (e) { }
        return { mode: c.mode || 'off', time: c.time || '23:00', last: Math.max(c.last || 0, chip), from: c.from || 0, email: c.email || '' };
    }
    function setAB(c) { lsSet(LS_AB, c); }
    function markDone() {
        var c = getAB(); c.last = Date.now(); setAB(c);
        try { localStorage.setItem('mt_last_backup', String(c.last)); } catch (e) { }
        if (window.mtRenderBkChip) window.mtRenderBkChip();
        renderAB();
    }
    function exportUrl(auto, noImages) {
        var chip = $id('bkChip'), u = new URL(chip ? chip.getAttribute('href') : '/Backup/Export', location.href);
        if (auto) u.searchParams.set('auto', 'true');
        if (noImages) u.searchParams.set('images', 'false');
        return u.pathname + u.search;
    }

    // ---- Yedek klasörü (örn. Google Drive) — HTML: backupDir ----
    var backupDir = null, dirNeedsPerm = false, canPickDir = false;
    try { canPickDir = typeof window.showDirectoryPicker === 'function' && window.self === window.top; } catch (e) { canPickDir = false; }
    async function dirPermission(h, ask) {
        var opts = { mode: 'readwrite' };
        try {
            if (await h.queryPermission(opts) === 'granted') return true;
            if (ask && await h.requestPermission(opts) === 'granted') return true;
        } catch (e) { }
        return false;
    }

    // noImages: resimsiz (küçük) yedek
    async function doBackup(auto, noImages) {
        var url = exportUrl(auto, noImages), pre = auto ? 'Otomatik yedek' : 'Yedek', dirNote = '';
        if (backupDir) {
            var r = false, fname = '';
            try {
                if (!(await dirPermission(backupDir, !auto))) r = 'noperm';
                else {
                    var res = await fetch(url, { credentials: 'same-origin' });
                    if (!res.ok || res.redirected) throw new Error(String(res.status));
                    fname = window.mtFileNameOf(res) || stampName(auto ? 'musteri-takip-OTOMATIK-yedek' : 'musteri-takip-yedek', 'json');
                    var blob = await res.blob();
                    var fh = await backupDir.getFileHandle(fname, { create: true }), w = await fh.createWritable();
                    await w.write(blob); await w.close();
                    r = true;
                }
            } catch (e) { r = false; }
            if (r === true) { dirNeedsPerm = false; renderDir(); markDone(); toast(pre + ' “' + backupDir.name + '” klasörüne kaydedildi: ' + fname); return fname; }
            dirNeedsPerm = (r === 'noperm'); renderDir();
            dirNote = ' (yedek klasörüne yazılamadı' + (dirNeedsPerm ? ", Admin Paneli'nden izin verin" : '') + ')';
        }
        // İndirilenler klasörüne: dosyayı tarayıcı sunucudan doğrudan indirir (sayfa değişmez)
        try {
            var a = document.createElement('a'); a.href = url; a.download = ''; document.body.appendChild(a); a.click(); a.remove();
            markDone();
            var fn = stampName(auto ? 'musteri-takip-OTOMATIK-yedek' : 'musteri-takip-yedek', 'json');
            toast(pre + " İndirilenler'e kaydedildi: " + fn + dirNote);
            return fn;
        } catch (e) { toast(pre + ' alınamadı.'); return false; }
    }

    // Bir sonraki yedeğin zamanı (ms). Kapalıysa null.
    function nextBackupAt(c) {
        var ref = Math.max(c.last || 0, c.from || 0) || Date.now();
        if (c.mode === '12h') return ref + 12 * 3600 * 1000;
        if (c.mode === 'daily') {
            var hm = (c.time || '23:00').split(':').map(function (n) { return parseInt(n, 10) || 0; });
            var base = new Date(ref), d = new Date(base); d.setHours(hm[0], hm[1], 0, 0);
            if (d.getTime() <= base.getTime()) d.setDate(d.getDate() + 1);
            return d.getTime();
        }
        return null;
    }
    function fmtWhen(ms) {
        var d = new Date(ms), now = new Date(), hm = pad(d.getHours()) + ':' + pad(d.getMinutes());
        var day0 = function (x) { return new Date(x.getFullYear(), x.getMonth(), x.getDate()).getTime(); };
        var diff = Math.round((day0(d) - day0(now)) / 86400000);
        if (diff === 0) return 'bugün ' + hm;
        if (diff === 1) return 'yarın ' + hm;
        if (diff === -1) return 'dün ' + hm;
        return pad(d.getDate()) + '.' + pad(d.getMonth() + 1) + '.' + d.getFullYear() + ' ' + hm;
    }
    function renderAB() {
        var sel = $id('abMode'); if (!sel) return;
        var c = getAB();
        sel.value = c.mode;
        $id('abTime').value = c.time;
        $id('abTimeWrap').style.display = c.mode === 'daily' ? '' : 'none';
        var last = Math.max(c.last, window.mtLastBackup ? window.mtLastBackup() : 0);
        var parts = [last ? 'Son yedek: ' + fmtWhen(last) : 'Henüz yedek alınmadı'], nx = nextBackupAt(c);
        if (nx) parts.push('Sonraki otomatik yedek: ' + (nx <= Date.now() ? 'şimdi' : fmtWhen(nx)));
        $id('abStatus').textContent = parts.join(' · ');
    }
    var abBusy = false;
    async function checkAutoBackup() {
        if (abBusy) return;
        var c = getAB(); if (c.mode === 'off') return;
        var nx = nextBackupAt(c);
        if (nx && Date.now() >= nx) { abBusy = true; try { await doBackup(true); } finally { abBusy = false; } }
    }
    function onAbChange() {
        var c = getAB(), prev = c.mode;
        c.mode = $id('abMode').value; c.time = $id('abTime').value || '23:00';
        if (c.mode !== prev && c.mode !== 'off') c.from = Date.now();   // yeni açıldıysa sayaç şimdiden başlasın (hemen indirmesin)
        setAB(c); renderAB();
        toast(c.mode === 'off' ? 'Otomatik yedek kapatıldı.' : 'Otomatik yedek ayarlandı.');
    }

    function renderDir() {
        var info = $id('abDirInfo'); if (!info) return;
        var btn = $id('abDirBtn'), perm = $id('abDirPermBtn'), clr = $id('abDirClear');
        if (!canPickDir) {
            info.textContent = 'İndirilenler klasörü. (Klasör seçimi bu tarayıcıda desteklenmiyor; programı Chrome veya Edge ile açın.)';
            btn.style.display = 'none'; perm.style.display = 'none'; clr.style.display = 'none';
            return;
        }
        btn.style.display = '';
        if (backupDir) {
            info.innerHTML = '';
            var b = document.createElement('b'); b.innerHTML = FOLDER; b.append(backupDir.name);
            info.append(b, document.createTextNode(dirNeedsPerm ? ' — yazma izni gerekiyor' : ' klasörü'));
            btn.innerHTML = FOLDER + 'Başka klasör seç';
            perm.style.display = dirNeedsPerm ? '' : 'none';
            clr.style.display = '';
        } else {
            info.textContent = 'İndirilenler klasörü';
            btn.innerHTML = FOLDER + 'Klasör seç (örn. Google Drive)';
            perm.style.display = 'none'; clr.style.display = 'none';
        }
    }
    async function loadBackupDir() {
        try { backupDir = await idbGet('backupDir'); } catch (e) { backupDir = null; }
        if (backupDir) { try { dirNeedsPerm = (await backupDir.queryPermission({ mode: 'readwrite' })) !== 'granted'; } catch (e) { dirNeedsPerm = true; } }
        renderDir();
    }

    window.mtBackup = { now: doBackup, markDone: markDone, render: renderAB };
    setInterval(function () { checkAutoBackup(); renderAB(); }, 60 * 1000);
    document.addEventListener('visibilitychange', function () { if (!document.hidden) checkAutoBackup(); });
    loadBackupDir().then(function () { setTimeout(checkAutoBackup, 3000); });

    // ---- Ayarlar → Yedekleme kontrolleri ----
    if ($id('abMode')) {
        $id('abMode').addEventListener('change', onAbChange);
        $id('abTime').addEventListener('change', onAbChange);
        // "Yedek al": resimli / resimsiz seçimi aşağı doğru açılır, seçince kapanır
        var nowBtn = $id('abNowBtn'), pick = $id('abNowPick');
        function setPick(on) {
            pick.classList.toggle('open', on); pick.setAttribute('aria-hidden', on ? 'false' : 'true');
            nowBtn.setAttribute('aria-expanded', on ? 'true' : 'false');
            pick.querySelectorAll('button').forEach(function (b) { b.tabIndex = on ? 0 : -1; });
        }
        nowBtn.addEventListener('click', function () { setPick(!pick.classList.contains('open')); });
        pick.addEventListener('click', function (e) {
            var b = e.target.closest('[data-bk-img]'); if (!b) return;
            setPick(false);
            doBackup(false, b.dataset.bkImg === 'false');
        });
        document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && pick.classList.contains('open')) setPick(false); });
        document.addEventListener('mousedown', function (e) { if (pick.classList.contains('open') && !e.target.closest('.ab-now-wrap')) setPick(false); });
        renderAB();
        $id('abDirBtn').addEventListener('click', async function () {
            var h;
            try { h = await window.showDirectoryPicker({ id: 'mt-yedek', mode: 'readwrite' }); }
            catch (e) { if (e && e.name !== 'AbortError') toast('Klasör seçilemedi: bu klasöre izin verilmiyor olabilir. Başka bir klasör deneyin.'); return; }
            backupDir = h;
            dirNeedsPerm = !(await dirPermission(h, true));
            try { await idbPut('backupDir', h); } catch (e) { }
            renderDir();
            toast('Yedekler artık “' + h.name + '” klasörüne kaydedilecek.');
        });
        $id('abDirPermBtn').addEventListener('click', async function () {
            if (!backupDir) return;
            dirNeedsPerm = !(await dirPermission(backupDir, true));
            renderDir();
            toast(dirNeedsPerm ? 'İzin verilmedi.' : 'İzin verildi. Yedekler “' + backupDir.name + '” klasörüne yazılacak.');
        });
        $id('abDirClear').addEventListener('click', async function () {
            backupDir = null; dirNeedsPerm = false;
            try { await idbPut('backupDir', null); } catch (e) { }
            renderDir();
            toast("Yedekler yine İndirilenler klasörüne kaydedilecek.");
        });
    }

    // ---- E-postayla gönder (sunucu SMTP ile gönderir; ayarlar veritabanında) ----
    var bmForm = $id('bmForm');
    if (bmForm) {
        var bmAuto = $id('bmAuto'), bmTimeWrap = $id('bmTimeWrap');
        var bmSync = function () { bmTimeWrap.style.display = bmAuto.checked ? '' : 'none'; };
        bmAuto.addEventListener('change', bmSync); bmSync();
        // Sonuç balonu: sayfanın üstünde, mevcut balon düzeniyle (mvc.css .flash.ok / .flash.err)
        var bmFlash = function (ok, msg) {
            var host = document.querySelector('.home-content'); if (!host) { toast(msg); return; }
            // (Bu bölümde $$ tanımlı değil: querySelectorAll doğrudan kullanılır)
            Array.prototype.forEach.call(host.querySelectorAll('.flash'), function (x) { x.remove(); });
            var f = document.createElement('div');
            f.className = 'flash ' + (ok ? 'ok' : 'err'); f.setAttribute('role', ok ? 'status' : 'alert'); f.textContent = msg;
            host.insertBefore(f, host.firstChild);
            if (ok) window.mtOkPulse(f); else window.mtErrPulse(f);
        };
        // Kaydet / Şimdi gönder arka planda gönderilir: sayfa yenilenmez (yenilenince sayfa yanıp sönüyordu)
        bmForm.addEventListener('submit', async function (e) {
            e.preventDefault();
            if (bmForm.dataset.busy) return;   // çift tıklamada iki kez gönderilmesin
            var send = $id('bmSend'), save = $id('bmSave'), b = e.submitter || save, label = send.innerHTML;
            var url = b.getAttribute('formaction') || bmForm.getAttribute('action');
            var fd = new FormData(bmForm);
            bmForm.dataset.busy = '1'; send.disabled = true; save.disabled = true;
            if (b === send) send.textContent = 'Gönderiliyor…';
            try {
                var res = await fetch(url, { method: 'POST', body: fd, credentials: 'same-origin', headers: { 'X-Requested-With': 'XMLHttpRequest' } });
                var ct = res.headers.get('content-type') || '';
                if (!res.ok || ct.indexOf('json') < 0) throw new Error(String(res.status));
                var r = await res.json();
                var st = $id('bmStatus');
                if (st && r.status != null) { st.textContent = r.status; st.classList.toggle('bm-bad', !!r.failed); }
                bmFlash(!!r.ok, r.message || (r.ok ? 'Kaydedildi.' : 'İşlem yapılamadı.'));
            } catch (err) {
                bmFlash(false, 'İşlem yapılamadı. Sayfayı yenileyip tekrar deneyin.');
            } finally {
                delete bmForm.dataset.busy; send.disabled = false; save.disabled = false; send.innerHTML = label;
            }
        });
    }

    // ================= OTOMATİK KİLİT =================
    var LS_LOCK = 'mt_lock', ls = $id('lockScreen');
    function lockMinutes() { var v = lsGet(LS_LOCK, null); return v === null || v === undefined ? 10 : Number(v) || 0; }
    function isLocked() { return !!ls && ls.classList.contains('open'); }
    var lastAct = Date.now(), lastSaved = 0;
    function otherAct() { try { return Number(localStorage.getItem('mt_act')) || 0; } catch (e) { return 0; } }
    function touch() {
        if (isLocked()) return;
        lastAct = Date.now();
        if (lastAct - lastSaved > 5000) { lastSaved = lastAct; try { localStorage.setItem('mt_act', String(lastAct)); } catch (e) { } }
    }
    function showLock(on) {
        if (!ls) return;
        ls.classList.toggle('open', on); ls.setAttribute('aria-hidden', on ? 'false' : 'true');
        if (on) { $id('lockPass').value = ''; $id('lockError').textContent = ''; setTimeout(function () { $id('lockPass').focus(); }, 50); }
    }
    function lockApp() {
        if (!ls || isLocked()) return;
        var u = $id('fmUser'); if (u) u.classList.remove('open');
        try { localStorage.setItem('mt_locked', '1'); } catch (e) { }
        showLock(true);
    }
    function unlockApp() {
        try { localStorage.removeItem('mt_locked'); } catch (e) { }
        showLock(false); lastSaved = 0; touch();
    }
    if (ls) {
        // Program kapalıyken süre dolduysa açılışta kilitli gelir
        var m0 = lockMinutes(), prevAct = otherAct();
        if (isLocked()) showLock(true);
        else if (m0 > 0 && prevAct && Date.now() - prevAct > m0 * 60000) lockApp();
        touch();
        ['pointerdown', 'keydown', 'wheel', 'touchstart', 'mousemove'].forEach(function (ev) { document.addEventListener(ev, touch, { passive: true, capture: true }); });
        $id('lockForm').addEventListener('submit', async function (e) {
            e.preventDefault();
            var fd = new FormData(); fd.append('password', $id('lockPass').value); fd.append('__RequestVerificationToken', window.mtToken());
            var j = {};
            try { var r = await fetch(ls.dataset.unlock, { method: 'POST', body: fd, credentials: 'same-origin' }); if (r.ok && !r.redirected) j = await r.json(); } catch (x) { j = {}; }
            if (j.ok) { unlockApp(); return; }
            // 3 hatalı deneme: oturum kapandı; bu sekme ve açık diğer sekmeler giriş sayfasına döner
            if (j.login) {
                try { localStorage.setItem('mt_out', j.login + '#' + Date.now()); localStorage.removeItem('mt_locked'); } catch (x) { }
                location.replace(j.login);
                return;
            }
            $id('lockError').textContent = j.msg || 'Şifre yanlış. Tekrar deneyin.';
            $id('lockPass').select();
        });
        $id('lockLogout').addEventListener('click', function () {
            try { localStorage.removeItem('mt_locked'); } catch (e) { }
            var f = $id('logoutForm'); if (f) f.submit(); else location.href = '/Account/Login';
        });
        var lb = $id('lockBtn'); if (lb) lb.addEventListener('click', function (e) { e.stopPropagation(); lockApp(); });
        setInterval(function () {
            var m = lockMinutes();
            if (m > 0 && !isLocked() && Date.now() - Math.max(lastAct, otherAct()) > m * 60000) lockApp();
        }, 15000);
        // Başka sekmede kilitlenir / açılırsa bu sekme de uysun
        var goingOut = false;
        window.addEventListener('storage', function (e) {
            if (e.key === 'mt_out' && e.newValue) { goingOut = true; location.reload(); }   // oturum kapandı: sunucu giriş sayfasına yönlendirir
            else if (e.key === 'mt_locked' && !goingOut) showLock(e.newValue === '1');
        });
        // Kilitliyken klavye arka sayfaya ulaşmasın (Backspace ile geri gitme, kısayollar…)
        document.addEventListener('keydown', function (e) {
            if (isLocked() && !ls.contains(e.target)) { e.preventDefault(); e.stopImmediatePropagation(); }
        }, true);
    }
    // Ayarlar → Güvenlik
    var lm = $id('lockMin');
    if (lm) {
        lm.value = String(lockMinutes());
        lm.addEventListener('change', function () {
            lsSet(LS_LOCK, Number(this.value));
            toast(Number(this.value) ? 'Program ' + this.value + ' dakika kullanılmazsa kilitlenecek.' : 'Otomatik kilit kapatıldı.');
        });
    }

    // ================= KISAYOLLAR =================
    function clickSel(sel) { var el = document.querySelector(sel); if (el) el.click(); }
    function openModal(url) { var a = document.createElement('a'); a.href = url; a.setAttribute('data-modal', ''); a.hidden = true; document.body.appendChild(a); a.click(); setTimeout(function () { a.remove(); }, 0); }
    var SC_ACTIONS = [
        { id: 'order', name: 'Yeni Sipariş', def: 'Alt+N', run: function () { clickSel('#fmSide [data-k="order"]'); } },
        { id: 'newcust', name: 'Yeni Müşteri', def: 'Alt+M', run: function () { clickSel('#fmSide [data-k="newcust"]'); } },
        { id: 'select', name: 'Müşteriler', def: 'Alt+S', run: function () { clickSel('#fmSide .fm-kid[data-k="cust"]'); } },
        { id: 'kasa', name: 'Kasa', def: 'Alt+K', run: function () { clickSel('#fmSide [data-k="kasa"]'); } },
        { id: 'gider', name: 'Giderler', def: 'Alt+G', run: function () { clickSel('#fmSide [data-k="gider"]'); } },
        { id: 'rapor', name: 'Raporlar', def: 'Alt+R', run: function () { clickSel('#fmSide [data-k="rapor"]'); } },
        { id: 'ayar', name: 'Admin Paneli', def: 'Alt+A', run: function () { clickSel('#fmSide [data-k="ayar"]'); } },
        { id: 'home', name: 'Ana Sayfa', def: 'Alt+H', run: function () { clickSel('#fmSide .fm-item[data-k="home"]'); } },
        {
            id: 'odeme', name: 'Ödeme Ekle', def: 'Alt+O', run: function () {
                var b = $id('openPayModalBtn') || $id('kasaOpenPayBtn');
                if (b) b.click(); else openModal('/Payments/Create?fromKasa=true');
            }
        },
        {
            id: 'arama', name: 'Hızlı Aramaya Git', def: 'Alt+Q', run: function () {
                var el = ['kasaSearch', 'homeRecentSearch', 'custSearch', 'gsInput'].map($id).filter(function (x) { return x && x.offsetParent; })[0];
                if (el) { el.focus(); if (el.select) el.select(); }
            }
        },
        { id: 'yedek', name: 'Yedek Al', def: 'Alt+Y', run: function () { doBackup(false); } }
    ];
    var LS_SC = 'mt_shortcuts';
    function getShortcuts() {
        var st = lsGet(LS_SC, null), out = {};
        SC_ACTIONS.forEach(function (a) { out[a.id] = (st && Object.prototype.hasOwnProperty.call(st, a.id)) ? st[a.id] : a.def; });
        return out;
    }
    function setShortcuts(map) { lsSet(LS_SC, map); }
    function comboOf(e) {
        var k = e.key;
        if (['Control', 'Alt', 'Shift', 'Meta', 'AltGraph', 'CapsLock', 'Tab'].indexOf(k) >= 0) return null;
        var key;
        if (/^F\d{1,2}$/.test(k)) key = k;
        else if (e.code && /^Key[A-Z]$/.test(e.code)) key = e.code.slice(3);
        else if (e.code && /^Digit\d$/.test(e.code)) key = e.code.slice(5);
        else if (k === ' ') key = 'Space';
        else if (k.length === 1) key = k.toLocaleUpperCase('tr-TR');
        else key = k;
        return (e.ctrlKey ? 'Ctrl+' : '') + (e.altKey ? 'Alt+' : '') + (e.shiftKey ? 'Shift+' : '') + key;
    }
    var scWaiting = null;
    function renderShortcuts() {
        var wrap = $id('scList'); if (!wrap) return;
        var map = getShortcuts(); wrap.innerHTML = '';
        SC_ACTIONS.forEach(function (a) {
            var nm = document.createElement('span'); nm.className = 'sc-name'; nm.textContent = a.name;
            var b = document.createElement('button'); b.type = 'button'; b.className = 'sc-key' + (map[a.id] ? '' : ' empty');
            b.textContent = map[a.id] || 'Atanmadı';
            b.addEventListener('click', function () { document.querySelectorAll('.sc-key.wait').forEach(function (x) { x.classList.remove('wait'); }); scWaiting = a.id; b.classList.add('wait'); b.textContent = 'Bir tuşa basın…'; });
            var x = document.createElement('button'); x.type = 'button'; x.className = 'sc-clear'; x.title = 'Kısayolu kaldır'; x.textContent = '✕';
            x.addEventListener('click', function () { var m = getShortcuts(); m[a.id] = ''; setShortcuts(m); scWaiting = null; renderShortcuts(); });
            wrap.append(nm, b, x);
        });
    }
    if ($id('scResetBtn')) $id('scResetBtn').addEventListener('click', function () {
        try { localStorage.removeItem(LS_SC); } catch (e) { }
        scWaiting = null; renderShortcuts(); toast('Varsayılan kısayollar geri yüklendi.');
    });
    renderShortcuts();
    function typing(el) {
        if (!el) return false;
        var t = (el.tagName || '').toLowerCase();
        return el.isContentEditable || t === 'textarea' || t === 'select' || (t === 'input' && !/^(button|submit|reset|checkbox|radio|file)$/i.test(el.type || ''));
    }
    document.addEventListener('keydown', function (e) {
        if (scWaiting) {
            e.preventDefault(); e.stopPropagation();
            if (e.key === 'Escape') { scWaiting = null; renderShortcuts(); return; }
            var m = getShortcuts();
            if (e.key === 'Delete' || e.key === 'Backspace') { m[scWaiting] = ''; setShortcuts(m); scWaiting = null; renderShortcuts(); return; }
            var combo = comboOf(e); if (!combo) return;
            Object.keys(m).forEach(function (id) {
                if (id !== scWaiting && m[id] === combo) { m[id] = ''; var a = SC_ACTIONS.filter(function (z) { return z.id === id; })[0]; toast(combo + ' artık “' + (a ? a.name : id) + '” için kullanılmıyor.'); }
            });
            m[scWaiting] = combo; setShortcuts(m); scWaiting = null; renderShortcuts();
            return;
        }
        if (e.repeat || isLocked() || document.querySelector('.confirm-modal.open, .img-modal.open')) return;
        var combo2 = comboOf(e); if (!combo2) return;
        // Değiştirici tuşsuz kısayollar yazı yazarken çalışmasın
        if (!e.ctrlKey && !e.altKey && !/^F\d/.test(e.key) && typing(document.activeElement)) return;
        var map = getShortcuts();
        var act = SC_ACTIONS.filter(function (a) { return map[a.id] && map[a.id] === combo2; })[0];
        if (!act) return;
        e.preventDefault(); e.stopPropagation();
        act.run();
    }, true);
})();

// Müşteri Yönetimi: Hesaplar ↔ Hareket kayıtları (acSeg) — sayfa YENİLENMEDEN yerinde geçiş.
// Beyaz seçim kutusu tıklanan sekmeye kayar; öbür bölümün sayfası arka planda alınır (boşta iken önceden alınıp
// kısa süre bekletilir), eski içerik kutunun gittiği yöne kayarak çıkar, yenisi öbür yandan gelir. Başlık yerinde kalır.
// Sayfaya özgü betikler (<script data-ac>) yeni içerik yerleşince yeniden çalıştırılır. Adres çubuğu ve geri tuşu da çalışır.
// Ard arda tıklanırsa süren kayma hemen bitirilip yenisine geçilir. Sorun olursa (oturum düşmüş vb.) normal sayfa geçişine döner.
(function () {
    var page = document.getElementById('accPage');
    var head = page && page.querySelector('.ac-head');
    var seg = head && head.querySelector('.ac-seg'); if (!seg) return;
    var pill = document.createElement('span'); pill.className = 'ac-pill'; pill.setAttribute('aria-hidden', 'true');
    seg.insertBefore(pill, seg.firstChild); seg.classList.add('pill');
    var links = Array.prototype.slice.call(seg.querySelectorAll('a'));
    function cur() { return links.filter(function (a) { return a.classList.contains('on'); })[0]; }
    function place(a) { if (!a) return; pill.style.width = a.offsetWidth + 'px'; pill.style.transform = 'translateX(' + a.offsetLeft + 'px)'; }
    function mark(a) {
        links.forEach(function (l) { var on = l === a; l.classList.toggle('on', on); if (on) l.setAttribute('aria-current', 'page'); else l.removeAttribute('aria-current'); });
        place(a);
    }
    // Hareket kayıtları: sayfa sabit, liste kart içinde kayar; içerik alanı ekranın altına kadar uzanır (access.css --ach)
    function fit() {
        var hc = page.closest('.home-content'); if (!hc) return;
        if (!page.classList.contains('ac-logs') || window.innerWidth < 761) {
            // Geçişte çıkan Hareket kayıtları sayfası henüz duruyorsa ölçü kalsın (kayma bitince kaldırılır)
            if (!document.querySelector('#accPage.ac-logs')) hc.style.removeProperty('--ach');
            return;
        }
        if (window.scrollY) window.scrollTo(0, 0);
        hc.scrollTop = 0;
        hc.style.setProperty('--ach', Math.max(260, Math.floor(window.innerHeight - hc.getBoundingClientRect().top - 14)) + 'px');
    }
    fit();
    place(cur());
    requestAnimationFrame(function () { requestAnimationFrame(function () { seg.classList.add('ready'); }); });
    window.addEventListener('resize', function () { place(cur()); fit(); });
    if (!window.fetch || !window.DOMParser || !history.pushState || !Element.prototype.animate) return;

    function path(u) { return new URL(u, location.href).pathname.toLowerCase().replace(/\/index$/, '').replace(/\/$/, ''); }
    function linkFor(u) { var p = path(u); return links.filter(function (a) { return path(a.href) === p; })[0]; }

    // Kısa süreli önbellek (veriler değişebildiği için 15 sn)
    var cache = {};
    function load(url) {
        var c = cache[url];
        if (c && Date.now() - c.t < 15000) return c.p;
        var p = fetch(url, { credentials: 'same-origin' }).then(function (r) {
            if (!r.ok || r.redirected) throw 0;
            return r.text();
        });
        cache[url] = { t: Date.now(), p: p };
        p.catch(function () { if (cache[url] && cache[url].p === p) delete cache[url]; });
        return p;
    }
    function prefetch() { var c = cur(); links.forEach(function (a) { if (a !== c) load(a.href).catch(function () { }); }); }
    (window.requestIdleCallback || function (f) { setTimeout(f, 400); })(prefetch);
    seg.addEventListener('pointerover', function (e) { var a = e.target.closest('a'); if (a && a !== cur()) load(a.href).catch(function () { }); });

    // Sayfaya özgü betikleri yeniden çalıştır
    function run(doc) {
        doc.querySelectorAll('script[data-ac]').forEach(function (s) {
            var n = document.createElement('script'); n.textContent = s.textContent;
            document.body.appendChild(n); n.remove();
        });
    }

    var stop = null;   // süren kaymayı hemen bitirir
    function swap(doc, np, dir) {
        var old = page;
        document.title = doc.title;
        var oldFirst = head.nextElementSibling;
        var top0 = oldFirst ? oldFirst.getBoundingClientRect().top : 0;
        np = document.adoptNode(np);
        // Seçim kutusunun o anki yeri: başlık taşınınca tarayıcı süren kaymayı iptal eder, buradan sürdürülür
        var pcs = getComputedStyle(pill), pT = pcs.transform, pW = pcs.width;
        // Başlık (seçim kutusu ve dinleyicileriyle) olduğu gibi yeni sayfaya taşınır: hiç kıpırdamaz
        np.replaceChild(head, np.querySelector('.ac-head'));
        // Yeni sayfa öne konur: aynı kimlikli öğelerde betikler yenisini bulur
        old.parentNode.insertBefore(np, old);
        page = np;
        seg.classList.remove('ready');
        pill.style.transform = pT; pill.style.width = pW;
        void pill.offsetWidth;   // kaldığı yeri çizdir
        seg.classList.add('ready');
        place(cur());            // kalan yolu kayarak tamamlar
        fit();
        var reduce = window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches;
        if (reduce) { old.remove(); run(doc); return; }

        var parent = np.parentNode;
        var wasStatic = getComputedStyle(parent).position === 'static';
        if (wasStatic) parent.style.position = 'relative';
        parent.style.overflowX = 'clip';
        // Eski içerik bulunduğu yerde, yeni içeriğin üstünde durur ve kayarak çıkar
        old.style.cssText += ';position:absolute;margin:0;box-sizing:border-box;pointer-events:none;left:' + np.offsetLeft + 'px;width:' + np.offsetWidth + 'px;top:0';
        var of = old.firstElementChild;
        if (of) old.style.top = (top0 - of.getBoundingClientRect().top) + 'px';
        // Eski içerik yalnız ekranda görünen kadarıyla kalır: sayfayı uzatmasın, kaldırılınca sayfa kısalıp oynamasın
        old.style.overflow = 'hidden';
        old.style.height = Math.max(0, Math.floor(window.innerHeight - old.getBoundingClientRect().top) - 1) + 'px';
        old.setAttribute('aria-hidden', 'true');
        run(doc);

        var ease = 'cubic-bezier(.4,0,.2,1)', dx = 56 * dir;
        var out = old.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'translateX(' + (-dx) + 'px)' }], { duration: 260, easing: ease, fill: 'forwards' });
        var kids = Array.prototype.slice.call(np.children).filter(function (k) { return k !== head; });
        var ins = kids.map(function (k, i) {
            return k.animate([{ opacity: 0, transform: 'translateX(' + dx + 'px)' }, { opacity: 1, transform: 'none' }], { duration: 340, delay: 70 + Math.min(i, 2) * 30, easing: ease, fill: 'backwards' });
        });
        var done = false;
        function finish() {
            if (done) return; done = true; stop = null;
            out.cancel(); old.remove();
            ins.forEach(function (x) { x.finish(); });
            parent.style.overflowX = ''; if (wasStatic) parent.style.position = '';
            fit();
        }
        stop = finish;
        Promise.all([out.finished].concat(ins.map(function (x) { return x.finished; }))).then(finish, function () { });
    }

    var seq = 0;
    function go(url, push) {
        var to = linkFor(url); if (!to) { location.href = url; return; }
        var from = cur();
        var dir = links.indexOf(to) >= links.indexOf(from) ? 1 : -1;
        if (stop) stop();
        mark(to);
        var my = ++seq;
        load(url).then(function (html) {
            if (my !== seq) return;
            var doc = new DOMParser().parseFromString(html, 'text/html');
            var np = doc.getElementById('accPage');
            if (!np || !np.querySelector('.ac-head')) throw 0;
            delete cache[url];
            if (push) history.pushState({ ac: 1 }, '', url);
            swap(doc, np, dir);
            // Ayrılınan bölümü taze hâliyle yeniden hazırla
            setTimeout(function () { if (my === seq) prefetch(); }, 800);
        }).catch(function () { if (my === seq) location.href = url; });
    }

    seg.addEventListener('click', function (e) {
        var a = e.target.closest('a'); if (!a) return;
        if (e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
        e.preventDefault();
        if (a === cur()) return;
        go(a.href, true);
    });

    // Geri / ileri tuşu
    if (!history.state) history.replaceState({ ac: 1 }, '');
    window.addEventListener('popstate', function (e) {
        if (!e.state || !e.state.ac) return;
        var to = linkFor(location.href);
        if (!to) { location.reload(); return; }
        if (to === cur()) return;
        go(location.href, false);
    });
})();
