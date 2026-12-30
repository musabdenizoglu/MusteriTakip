/* Müşteri Takip — telefon sürümü sayfalarının (X.Mobile.cshtml, _MobileLayout) küçük işleri:
   anlık arama + dönem süzgeci, sekmeler, karta dokununca ayrıntı / sayfa.
   Pencereler, sayfa yenilenmeden kaydetme / silme / geri alma site.js'tedir (yönetici sayfaları). */
(function () {
    'use strict';
    var $ = function (id) { return document.getElementById(id); };
    var norm = function (t) { return String(t || '').toLocaleLowerCase('tr-TR'); };
    function hide(el, h) {
        if (window.mtHide) return window.mtHide(el, h);
        el.hidden = !!h;
        if (h) el.style.setProperty('display', 'none', 'important'); else el.style.removeProperty('display');
    }

    // ---- Dönem aralığı (bu ay, geçen ay, son 3 / 6 ay) ----
    var QUICK = /^(m[0136]|y[01])$/;
    function perRange(p) {
        if (window.mtPerRange) return window.mtPerRange(p);
        var d = new Date(), y = d.getFullYear(), mo = d.getMonth();
        if (p === 'm0') return [new Date(y, mo, 1), new Date(y, mo + 1, 1)];
        if (p === 'm1') return [new Date(y, mo - 1, 1), new Date(y, mo, 1)];
        if (p === 'm3') return [new Date(y, mo - 2, 1), new Date(y, mo + 1, 1)];
        if (p === 'm6') return [new Date(y, mo - 5, 1), new Date(y, mo + 1, 1)];
        if (p === 'y0') return [new Date(y, 0, 1), new Date(y + 1, 0, 1)];
        return [new Date(y - 1, 0, 1), new Date(y, 0, 1)];
    }

    // Müşteri girişinde site.js yüklenmez: dönem kutusundaki yıl seçimi sayfayı o yılla açar
    // (yüklü dönemin dışındaki hızlı süzme önce o yılla açılır, süzme ?per= ile sonra uygulanır — site.js ile aynı kural)
    if (!window.mtPerRange) {
        document.addEventListener('change', function (e) {
            var s = e.target;
            if (!s || !s.matches || !s.matches('select[data-period-sel]')) return;
            var v = s.value, key = s.dataset.key || '', closed = parseInt(s.dataset.closed, 10);
            function go(year, per) {
                e.stopImmediatePropagation();
                var u = new URL(location.href);
                if (year) u.searchParams.set('year', year); else u.searchParams.delete('year');
                if (per) u.searchParams.set('per', per); else u.searchParams.delete('per');
                location.href = u.toString();
            }
            function remember(per) {
                var u = new URL(location.href);
                if (per) u.searchParams.set('per', per); else u.searchParams.delete('per');
                history.replaceState(history.state, '', u);
            }
            if (v.indexOf('y:') === 0) return go(v.slice(2), null);
            if (!v) { if (key) return go('', null); remember(''); return; }
            if (!isNaN(closed) && key !== 'all') {
                var r = perRange(v), sy = r[0].getFullYear(), ey = new Date(r[1] - 1).getFullYear();
                var target = sy > closed ? '' : (ey <= closed && sy === ey ? String(sy) : 'all');
                if (target !== key) return go(target, v);
            }
            remember(v);
        }, true);
    }

    // ---- Anlık arama: <input data-mb-search data-list="liste" data-per="dönem kutusu" data-empty="boş mesajı" [data-limit] [data-nospace]> ----
    // Kartlar [data-s] (aranacak metin) ve [data-d] (yyyy-aa-gg) taşır. Virgülle birden fazla terim aranır (hepsi geçmeli).
    // Liste sayfa yenilenmeden değişince (kaydet / sil / geri al) süzme kendiliğinden yeniden uygulanır.
    document.querySelectorAll('input[data-mb-search]').forEach(function (inp) {
        var list = $(inp.dataset.list); if (!list) return;
        var per = inp.dataset.per ? $(inp.dataset.per) : null;
        var limit = parseInt(inp.dataset.limit, 10) || 0;
        var nospace = inp.hasAttribute('data-nospace');
        function apply() {
            var q = norm(inp.value).split(',').map(function (s) { return s.trim(); }).filter(Boolean);
            var quick = per && QUICK.test(per.value), rg = quick ? perRange(per.value) : null;
            var rows = list.querySelectorAll('[data-s]'), shown = 0;
            rows.forEach(function (r) {
                var s = r.dataset.s || '';
                var ok = q.every(function (t) { return s.indexOf(t) >= 0 || (nospace && s.indexOf(t.replace(/\s/g, '')) >= 0); });
                if (ok && rg && r.dataset.d) { var x = new Date(r.dataset.d + 'T00:00:00'); ok = x >= rg[0] && x < rg[1]; }
                if (ok && limit && !q.length && shown >= limit) ok = false;   // ana sayfa: aramasızken ilk 40 kayıt
                hide(r, !ok); if (ok) shown++;
            });
            var em = inp.dataset.empty ? $(inp.dataset.empty) : null;
            if (em) {
                em.hidden = shown > 0;
                if (!shown) em.textContent = rows.length ? (rg && !q.length ? 'Seçilen dönemde kayıt yok. Başka bir dönem seçin.' : 'Aramanıza uyan kayıt yok. Aramayı değiştirin veya temizleyin.') : (em.dataset.none || em.textContent);
            }
        }
        inp.addEventListener('input', apply);
        if (per) per.addEventListener('change', apply);
        // Klavyedeki "Ara / Git" tuşu: formu göndermesin, klavyeyi kapatsın (Müşteriler: sunucuda arama için form gönderilir)
        inp.addEventListener('keydown', function (e) { if (e.key === 'Enter' && !inp.form) { e.preventDefault(); inp.blur(); } });
        new MutationObserver(apply).observe(list, { childList: true });
        apply();
    });

    // ---- Sekmeler: <div data-mb-tabs><button data-tab="records">…  +  <div data-tab-panel="records"> ----
    document.querySelectorAll('[data-mb-tabs]').forEach(function (bar) {
        var btns = bar.querySelectorAll('[data-tab]'), list = Array.prototype.slice.call(btns), seg = window.mbSeg && window.mbSeg.wire(bar);
        var panelOf = function (tab) { return document.querySelector('[data-tab-panel="' + tab + '"]'); };
        function show(tab, push) {
            var old = bar.querySelector('.on'), now = bar.querySelector('[data-tab="' + tab + '"]');
            btns.forEach(function (b) { var on = b.dataset.tab === tab; b.classList.toggle('on', on); b.setAttribute('aria-selected', on ? 'true' : 'false'); });
            var toggle = function () { document.querySelectorAll('[data-tab-panel]').forEach(function (p) { p.hidden = p.dataset.tabPanel !== tab; }); };
            if (seg && old && now && old !== now) {
                seg.move(old, now, 0);
                // Geri / ileride içerik kaymaz: telefonun kendi geri kaydırma hareketiyle çakışmasın
                window.mbSeg.swap(push ? panelOf(old.dataset.tab) : null, panelOf(tab), list.indexOf(now) > list.indexOf(old) ? 1 : -1, toggle);
            } else toggle();
            // İşlem türü kutusu sayfayı yeniden açınca aynı sekmede kalınsın
            document.querySelectorAll('input[data-mb-tabfield]').forEach(function (i) {
                if (i.dataset.mbTabfield === 'pt') i.value = tab;   // müşteri girişi: records | cari
                else { i.value = 'cari'; i.disabled = tab !== 'cari'; }   // yönetici: yalnız ?tab=cari
            });
            var u = new URL(location.href);
            if (tab === 'cari') u.searchParams.set('tab', 'cari'); else u.searchParams.delete('tab');
            if (push) history.pushState({ mbTab: tab }, '', u); else history.replaceState(history.state, '', u);
        }
        btns.forEach(function (b) {
            b.setAttribute('role', 'tab');
            b.addEventListener('click', function () { if (!b.classList.contains('on')) show(b.dataset.tab, true); });
        });
        window.addEventListener('popstate', function () {
            show(new URL(location.href).searchParams.get('tab') === 'cari' ? 'cari' : 'records', null);
        });
    });

    // ---- Müşteri özeti: isim yanındaki (i) açar / kapatır, ✕ kapatır ----
    var ib = $('custInfoBtn'), iw = $('custInsightWrap'), ic = $('ciCloseBtn');
    if (ib && iw && ic) {
        var setInfo = function (open) {
            iw.classList.toggle('open', open);
            ib.setAttribute('aria-expanded', open ? 'true' : 'false');
            ib.setAttribute('aria-label', open ? 'Müşteri özetini gizle' : 'Müşteri özetini göster');
        };
        ib.addEventListener('click', function () { setInfo(!iw.classList.contains('open')); });
        ic.addEventListener('click', function () { setInfo(false); ib.focus({ preventScroll: true }); });
    }

    // ---- Karta dokununca: sipariş → ayrıntı penceresi (varsa), değilse kartın sayfası ----
    document.addEventListener('click', function (e) {
        var card = e.target.closest && e.target.closest('.mb-card');
        if (!card || e.defaultPrevented) return;
        if (e.target.closest('a, button, input, select, label, form, .mb-acts, .mb-files, .thumb.clickable, .note-info')) return;
        if (card.dataset.rec && window.mtRecDetail && window.mtRecDetail(card.dataset.rec)) return;
        if (card.dataset.href) location.href = card.dataset.href;
    });
})();
