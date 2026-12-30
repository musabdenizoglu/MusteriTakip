/* Müşteri Takip — telefon sürümünün sekmeleri (.mb-seg): kayan seçim kutusu ve yana kayan içerik.
   Süre ve eğriler Raporlar'daki Özet / Nakit / Altın / Kontrol geçişiyle aynıdır (reports.js, reports.css).
   Başlıkta yüklenir: Kasa sekmeleri ayrı sayfalar olduğu için yeni sayfa ilk çizilmeden önce hazır olmalıdır. */
(function () {
    'use strict';
    var EASE = 'cubic-bezier(.4,0,.2,1)', PILL = 380, KEY = 'mt_kasa_seg';
    var calm = function () { return !Element.prototype.animate || matchMedia('(prefers-reduced-motion: reduce)').matches; };

    /** Çubuğa kayan kutuyu ekler. move(eski, yeni, geçen): kutuyu kaydırır; geçen = kaymanın kaç ms'si önceki sayfada oynadı. */
    function wire(bar) {
        var pill = document.createElement('span'), run = null;
        pill.className = 'mb-pill'; pill.setAttribute('aria-hidden', 'true');
        bar.insertBefore(pill, bar.firstChild); bar.classList.add('pill');
        function at(b) { return { transform: 'translateX(' + b.offsetLeft + 'px)', width: b.offsetWidth + 'px' }; }
        function place() { var b = bar.querySelector('.on'); if (b) Object.assign(pill.style, at(b)); }
        place(); window.addEventListener('resize', place);
        return {
            place: place,
            move: function (from, to, passed) {
                var a = run ? { transform: getComputedStyle(pill).transform, width: getComputedStyle(pill).width } : at(from);
                if (run) run.cancel();
                run = null; Object.assign(pill.style, at(to));
                if (calm() || passed >= PILL) return;
                var me = run = pill.animate([a, at(to)], { duration: PILL, easing: EASE });
                me.currentTime = passed || 0;
                me.onfinish = function () { if (run === me) run = null; };
            }
        };
    }

    // ---- Aynı sayfadaki iki bölüm (Siparişler ⇄ Hesap Hareketleri): eskisi kayarak çıkar, yenisi kayarak girer ----
    var stop = null;
    /** toggle(): bölümlerin görünürlüğünü değiştirir. dir: 1 sağdaki sekmeye, -1 soldakine. */
    function swap(from, to, dir, toggle) {
        if (stop) stop();
        if (!from || !to || calm()) { toggle(); return; }
        var root = document.documentElement, r = from.getBoundingClientRect(), top = from.offsetTop, left = from.offsetLeft;
        toggle();
        from.hidden = false; from.inert = true; from.classList.add('mb-leave');
        // Yalnız ekranda görünen kadarı kalır: kısa bölüme geçince sayfayı uzatmasın
        from.style.cssText = 'top:' + top + 'px;left:' + left + 'px;width:' + r.width + 'px;height:' + Math.max(0, Math.min(r.height, window.innerHeight - r.top)) + 'px';
        root.classList.add('mb-sliding');
        var dx = 56 * dir;
        var out = from.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'translateX(' + -dx + 'px)' }], { duration: 260, easing: EASE, fill: 'forwards' });
        var inn = to.animate([{ opacity: 0, transform: 'translateX(' + dx + 'px)' }, { opacity: 1, transform: 'none' }], { duration: 340, delay: 70, easing: EASE, fill: 'backwards' });
        function finish() {
            if (stop !== finish) return; stop = null;
            from.hidden = true; from.inert = false; from.classList.remove('mb-leave'); from.style.cssText = '';
            out.cancel(); inn.cancel(); root.classList.remove('mb-sliding');
        }
        stop = finish;
        inn.onfinish = finish;
    }

    // ---- Kasa sekmeleri (Hareketler / Giderler / Raporlar): üç ayrı sayfa. Kutu bu sayfada kaymaya başlar, açılan sayfada kaldığı yerden sürer ----
    function kasa(bar) {
        var seg = wire(bar), links = Array.prototype.slice.call(bar.querySelectorAll('a')), root = document.documentElement;
        var cur = links.findIndex(function (a) { return a.classList.contains('on'); }), s = null, leaving = false, outs = [], back = 0;
        var others = function () { return Array.prototype.filter.call(bar.parentElement.children, function (x) { return x !== bar; }); };
        try { s = JSON.parse(sessionStorage.getItem(KEY)); sessionStorage.removeItem(KEY); } catch (e) { }
        if (s && s.to === cur && links[s.from] && Date.now() - s.t < 10000 && !calm()) {
            seg.move(links[s.from], links[cur], Date.now() - s.t);
            // İçerik henüz okunmadı: kayma CSS ile verilir (mobile-pages.css .mb-enter)
            root.style.setProperty('--mb-dx', (cur > s.from ? 56 : -56) + 'px');
            root.classList.add('mb-sliding', 'mb-enter');
            document.addEventListener('DOMContentLoaded', function () {
                setTimeout(function () { root.classList.remove('mb-sliding', 'mb-enter'); }, 480);
            });
        }
        /** Sayfadan çıkılmadıysa (bağlantı koptu, geri dönüldü) her şey yerine döner. */
        function reset() {
            clearTimeout(back); leaving = false;
            outs.forEach(function (x) { x.cancel(); }); outs = [];
            links.forEach(function (a, i) { a.classList.toggle('on', i === cur); });
            root.classList.remove('mb-sliding', 'mb-enter'); seg.place();
        }
        links.forEach(function (a, i) {
            a.addEventListener('click', function (e) {
                if (e.defaultPrevented || e.button || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
                if (leaving) { e.preventDefault(); return; }
                if (i === cur || calm()) return;
                leaving = true;
                try { sessionStorage.setItem(KEY, JSON.stringify({ from: cur, to: i, t: Date.now() })); } catch (x) { }
                links.forEach(function (l, n) { l.classList.toggle('on', n === i); });
                seg.move(links[cur], a, 0);
                root.classList.remove('mb-enter'); root.classList.add('mb-sliding');
                var dx = i > cur ? -56 : 56;
                outs = others().map(function (x) {
                    return x.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'translateX(' + dx + 'px)' }], { duration: 260, easing: EASE, fill: 'forwards' });
                });
                back = setTimeout(reset, 6000);
            });
        });
        window.addEventListener('pageshow', function (e) { if (e.persisted) reset(); });
        // Tarayıcının sayfalar arası solması bu geçişin üstüne binmesin
        window.addEventListener('pageswap', function (e) { if (leaving && e.viewTransition) e.viewTransition.skipTransition(); });
    }

    window.mbSeg = { wire: wire, swap: swap, kasa: kasa };
})();
