/* Raporlar sayfası (Views/Reports): tek dönem seçimi, sekmeler, grafikler (Chart.js, yerel dosya), sıralanabilir tablolar, Dönem Raporu penceresi.
   Seçim adreste tutulur (?year=2026&month=12&tab=nakit…). Değişince yalnız #repPanel sunucudan tazelenir (/Reports/Panel); sayfa yenilenmez. */
(function () {
    'use strict';
    var page = document.getElementById('repPage'), panel = document.getElementById('repPanel');
    if (!page || !panel) return;
    var panelUrl = page.getAttribute('data-panel-url');

    // ---- Biçim: 1.234,56 $ · 1.234,56 ₺ · 3,744 gr ----
    var nf2 = new Intl.NumberFormat('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    var nf3 = new Intl.NumberFormat('tr-TR', { minimumFractionDigits: 3, maximumFractionDigits: 3 });
    var nf0 = new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 0 });
    var nf1 = new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 1 });
    function sym(unit) { return unit === 'tl' ? ' ₺' : unit === 'gr' ? ' gr' : ' $'; }
    function money(v, unit) { return (unit === 'gr' ? nf3 : nf2).format(v || 0) + sym(unit); }
    function axis(v, unit) {
        var a = Math.abs(v);
        if (a >= 1e6) return nf2.format(v / 1e6).replace(/,00$/, '') + ' Mn' + sym(unit);
        if (a >= 1e4) return nf0.format(v / 1e3) + ' B' + sym(unit);
        return (a < 10 ? nf1 : nf0).format(v) + sym(unit);
    }

    // ---- Renkler: site.css'teki --cat-1 … --cat-7, --cat-other (koyu modda kendiliğinden değişir) ----
    function cssVar(name) { return getComputedStyle(document.body).getPropertyValue('--' + name).trim() || '#888'; }

    // Seçili ayın arkasına bant çizer; ay adı da kalın yazılır (vurgu yalnız renge bağlı değildir)
    var bandPlugin = {
        id: 'repBand',
        beforeDatasetsDraw: function (chart, args, opt) {
            var i = opt.index; if (!(i >= 0)) return;
            var x = chart.scales.x, a = chart.chartArea, w = a.width / chart.data.labels.length, c = chart.ctx;
            c.save(); c.globalAlpha = .16; c.fillStyle = opt.color; c.fillRect(x.getPixelForValue(i) - w / 2, a.top, w, a.height); c.restore();
        }
    };

    function build(box) {
        var canvas = box.querySelector('canvas'), js = box.querySelector('script[type="application/json"]');
        if (!canvas || !js || typeof Chart === 'undefined') return;
        var old = Chart.getChart(canvas); if (old) old.destroy();
        var closed = box.closest('details:not([open])'); if (closed) return;   // kapalı bölümün grafiği açılınca çizilir
        var cfg; try { cfg = JSON.parse(js.textContent); } catch (e) { return; }
        var ink = cssVar('ink-soft'), inkStrong = cssVar('ink'), line = cssVar('line');
        var unit = cfg.unit || 'usd', stacked = cfg.type === 'stacked', sel = cfg.sel;
        function isSel(c) { return c.index === sel; }
        new Chart(canvas, {
            type: 'bar',
            plugins: [bandPlugin],
            data: {
                labels: cfg.labels,
                datasets: cfg.series.map(function (x) {
                    return { label: x.name, data: x.data, backgroundColor: cssVar(x.color), borderRadius: stacked ? 0 : 3, maxBarThickness: stacked ? 34 : 22, categoryPercentage: .76, barPercentage: .92 };
                })
            },
            options: {
                responsive: true, maintainAspectRatio: false, animation: { duration: 400 },
                interaction: { mode: 'index', intersect: false },
                plugins: {
                    legend: { display: false },
                    tooltip: { callbacks: { label: function (c) { return ' ' + c.dataset.label + ': ' + money(c.parsed.y, unit); } } },
                    repBand: { index: sel, color: ink }
                },
                scales: {
                    x: { stacked: stacked, grid: { display: false }, ticks: { color: function (c) { return isSel(c) ? inkStrong : ink; }, autoSkip: false, maxRotation: 0, font: function (c) { return { size: 11, weight: isSel(c) ? 'bold' : 'normal' }; } } },
                    y: { stacked: stacked, beginAtZero: true, grid: { color: line }, border: { display: false }, ticks: { color: ink, font: { size: 11 }, callback: function (v) { return axis(v, unit); } } }
                }
            }
        });
    }
    function initCharts(root) { (root || page).querySelectorAll('.rep-chart').forEach(build); }
    // "toggle" yukarı çıkmaz: yakalama aşamasında dinlenir
    page.addEventListener('toggle', function (e) { if (e.target.open) initCharts(e.target); }, true);

    // ---- Sıralanabilir tablolar ("ciro-d": çoktan aza, "ciro-a": azdan çoğa) ----
    function applySort(table, sort) {
        var m = /^([a-z]+)-([ad])$/.exec(sort || ''), ths = Array.prototype.slice.call(table.tHead.rows[0].cells), ix = -1;
        ths.forEach(function (th, i) { if (m && th.getAttribute('data-k') === m[1]) ix = i; });
        if (ix < 0) return false;
        var name = m[1] === 'ad', dir = m[2] === 'a' ? 1 : -1, body = table.tBodies[0];
        Array.prototype.slice.call(body.rows).map(function (tr) { return { tr: tr, v: tr.cells[ix].getAttribute('data-v') }; }).sort(function (a, b) {
            if (name) return dir * a.v.localeCompare(b.v, 'tr');
            if (a.v === '' || b.v === '') return (a.v === '' ? 1 : 0) - (b.v === '' ? 1 : 0);   // değeri olmayan (—) hep sonda
            return dir * (parseFloat(a.v) - parseFloat(b.v));
        }).forEach(function (x) { body.appendChild(x.tr); });
        ths.forEach(function (th, i) {
            if (i === ix) th.setAttribute('aria-sort', dir > 0 ? 'ascending' : 'descending'); else th.removeAttribute('aria-sort');
        });
        var pick = panel.querySelector('[data-sort-for="' + table.id + '"]');
        if (pick) { pick.value = m[1] + '-' + (name ? 'a' : 'd'); if (pick.value !== sort) pick.selectedIndex = -1; }
        return true;
    }
    function initSort() {
        panel.querySelectorAll('table[data-sortable]').forEach(function (t) {
            Array.prototype.forEach.call(t.tHead.rows[0].cells, function (th) {
                var b = document.createElement('button'); b.type = 'button'; b.textContent = th.textContent; b.title = 'Bu sütuna göre sırala';
                th.textContent = ''; th.appendChild(b);
            });
            if (!applySort(t, new URLSearchParams(location.search).get('sort'))) applySort(t, t.getAttribute('data-default'));
        });
    }
    function setSort(table, sort) {
        applySort(table, sort);
        var q = new URLSearchParams(location.search); q.set('sort', sort);
        history.replaceState(history.state, '', location.pathname + '?' + q + location.hash);
    }

    // ---- Panel hazır olunca ----
    function ready() {
        if (window.mtCardMin) panel.querySelectorAll('.report-card').forEach(window.mtCardMin);
        initSort(); initCharts(panel); goHash();
    }
    /** Adresteki bölüme kaydırır; bölüm küçültülmüş kartsa ya da kapalıysa açar. */
    function goHash() {
        var el = location.hash.length > 1 && document.getElementById(location.hash.slice(1));
        if (!el || !panel.contains(el)) return false;
        if (el.classList.contains('collapsed')) { var b = el.querySelector('.card-min'); if (b) b.click(); }
        el.scrollIntoView({ block: 'start' });
        return true;
    }
    // ---- Sekmeler: seçim kutusu kayar, içerik yana kayarak değişir (Müşteri Yönetimi'ndeki geçişle aynı; bkz. site.js "acSeg") ----
    var tabs = page.querySelector('.rep-tabs'), links = Array.prototype.slice.call(tabs.querySelectorAll('a'));
    var pill = document.createElement('span'); pill.className = 'rep-pill'; pill.setAttribute('aria-hidden', 'true');
    tabs.insertBefore(pill, tabs.firstChild); tabs.classList.add('pill');
    function place() {
        var a = tabs.querySelector('a.on'); if (!a) return;
        pill.style.transform = 'translateX(' + a.offsetLeft + 'px)'; pill.style.width = a.offsetWidth + 'px';
    }
    function mark(tab) {
        links.forEach(function (a) {
            var on = a.dataset.tab === tab;
            a.classList.toggle('on', on);
            if (on) a.setAttribute('aria-current', 'page'); else a.removeAttribute('aria-current');
        });
        page.querySelector('.rep-period').tab.value = tab;
        place();
    }
    function tabIndex(tab) { return links.findIndex(function (a) { return a.dataset.tab === tab; }); }
    place();
    requestAnimationFrame(function () { requestAnimationFrame(function () { tabs.classList.add('ready'); }); });
    window.addEventListener('resize', place);

    function dropCharts(root) { root.querySelectorAll('canvas').forEach(function (c) { var ch = window.Chart && Chart.getChart(c); if (ch) ch.destroy(); }); }
    var stop = null;   // süren kaymayı hemen bitirir
    /** Eski içerik (old, ekrandaki yeri r) kayarak çıkar, paneldeki yeni içerik kayarak girer. dir: 1 sağdaki sekmeye, -1 soldakine. */
    function slide(old, r, dir) {
        page.classList.add('sliding');
        old.setAttribute('aria-hidden', 'true'); old.inert = true;
        old.style.width = r.width + 'px'; old.style.left = '0'; old.style.top = '0';
        page.appendChild(old);   // panelin dışında ve sonrasında: aynı kimlikli öğelerde yenisi bulunur
        var o = old.getBoundingClientRect(), hide = Math.max(0, panel.getBoundingClientRect().top - r.top);
        old.style.left = (r.left - o.left) + 'px'; old.style.top = (r.top - o.top) + 'px';
        // Yalnız ekranda görünen kadarı kalır: sayfayı uzatmasın, sekme çubuğunun üstüne binmesin
        old.style.height = Math.max(0, Math.min(r.height, Math.floor(window.innerHeight - r.top) - 1)) + 'px';
        if (hide) old.style.clipPath = 'inset(' + hide + 'px 0 0 0)';
        var ease = 'cubic-bezier(.4,0,.2,1)', dx = 56 * dir;
        var out = old.animate([{ opacity: 1, transform: 'none' }, { opacity: 0, transform: 'translateX(' + (-dx) + 'px)' }], { duration: 260, easing: ease, fill: 'forwards' });
        var ins = Array.prototype.map.call(panel.querySelector('.rep-in').children, function (k, i) {
            return k.animate([{ opacity: 0, transform: 'translateX(' + dx + 'px)' }, { opacity: 1, transform: 'none' }], { duration: 340, delay: 70 + Math.min(i, 2) * 30, easing: ease, fill: 'backwards' });
        });
        function finish() {
            if (stop !== finish) return; stop = null;
            dropCharts(old); old.remove();
            ins.forEach(function (x) { x.finish(); });
            page.classList.remove('sliding');
        }
        stop = finish;
        Promise.all([out].concat(ins).map(function (x) { return x.finished; })).then(finish, finish);
    }

    /** Üstteki seçiciler ve sekmeler, sunucunun çözdüğü seçimle eşitlenir. */
    function syncBar() {
        var d = panel.querySelector('.rep-in').dataset, f = page.querySelector('.rep-period');
        if (!Array.prototype.some.call(f.year.options, function (o) { return o.value === d.year; })) f.year.add(new Option(d.year, d.year));
        f.year.value = d.year; f.month.value = d.month;
        mark(d.tab);
        links.forEach(function (a) {
            a.search = '?year=' + d.year + '&month=' + d.month + '&tab=' + a.dataset.tab;
        });
    }

    // ---- Tazeleme: önce içerik gelir, sonra adres değişir ----
    var seq = 0;
    function load(search, hash, push) {
        var my = ++seq, tab0 = panel.querySelector('.rep-in').dataset.tab;
        if (stop) stop();
        mark((links[tabIndex(new URLSearchParams(search).get('tab'))] || links[0]).dataset.tab);   // seçim kutusu yanıtı beklemeden kayar
        panel.classList.add('loading'); panel.setAttribute('aria-busy', 'true');
        return fetch(panelUrl + search, { headers: { 'X-Requested-With': 'fetch' }, credentials: 'same-origin' })
            .then(function (r) {
                if (r.redirected) { location.href = location.pathname + search + hash; return null; }   // oturum bitmiş
                if (!r.ok) throw new Error(r.status);
                return r.text();
            })
            .then(function (html) {
                if (html == null || my !== seq) return;
                if (push) history.pushState({ rep: 1 }, '', location.pathname + search + hash);
                var open = Array.prototype.map.call(panel.querySelectorAll('details[open][id]'), function (x) { return x.id; });
                var act = document.activeElement, focus = act && panel.contains(act) ? act.getAttribute('name') : null;
                if (stop) stop();
                var old = panel.querySelector('.rep-in'), r = old.getBoundingClientRect();
                panel.innerHTML = html;
                var tab1 = panel.querySelector('.rep-in').dataset.tab;
                var move = tab1 !== tab0 && old.animate && !matchMedia('(prefers-reduced-motion: reduce)').matches;
                if (!move) dropCharts(old);
                open.forEach(function (id) { var x = document.getElementById(id); if (x) x.open = true; });
                syncBar(); ready();
                if (focus) { var el = panel.querySelector('[name="' + focus + '"]'); if (el) el.focus({ preventScroll: true }); }
                if (push && !hash && tab1 !== tab0 && page.getBoundingClientRect().top < 0) page.scrollIntoView({ block: 'start' });
                if (move) slide(old, r, tabIndex(tab1) > tabIndex(tab0) ? 1 : -1);
            })
            .catch(function () {
                if (my !== seq) return;
                if (!push) { location.reload(); return; }   // geri / ileri: adres değişti, içerik onunla aynı olmalı
                syncBar();
                if (window.mtToast) window.mtToast('Rapor yüklenemedi. Bağlantıyı kontrol edip tekrar deneyin.');
            })
            .then(function () { if (my === seq) { panel.classList.remove('loading'); panel.removeAttribute('aria-busy'); } });
    }
    function go(changes, hash) {
        var q = new URLSearchParams(location.search), f = page.querySelector('.rep-period');
        q.set('year', f.year.value); q.set('month', f.month.value); q.set('tab', f.tab.value);
        Object.keys(changes).forEach(function (k) { if (changes[k]) q.set(k, changes[k]); else q.delete(k); });
        load('?' + q, hash || '', true);
    }

    page.addEventListener('change', function (e) {
        var el = e.target.closest('[data-rep-state]');
        if (el) { var c = {}; c[el.name] = el.value; go(c); return; }
        el = e.target.closest('[data-sort-for]');
        if (el) setSort(document.getElementById(el.getAttribute('data-sort-for')), el.value);
    });
    page.addEventListener('click', function (e) {
        var b = e.target.closest('th > button');
        if (b) {
            var th = b.parentNode, k = th.getAttribute('data-k'), cur = th.getAttribute('aria-sort');
            setSort(th.closest('table'), k + '-' + (cur ? (cur === 'ascending' ? 'd' : 'a') : (k === 'ad' ? 'a' : 'd')));
            return;
        }
        // Sekmeler ve Özet'teki rakamlar: aynı sayfanın bağlantıları
        var a = e.target.closest('a[href]');
        if (a) {
            if (e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
            var path = page.querySelector('.rep-period').getAttribute('action');
            if (a.origin !== location.origin || a.pathname !== path || !a.search) return;
            e.preventDefault();
            var q = new URLSearchParams(a.search);
            go({ year: q.get('year'), month: q.get('month'), tab: q.get('tab'), sort: q.get('sort') }, a.hash);
            return;
        }
        // Satıra tıklayınca müşteri sayfası
        var tr = e.target.closest('tr.rep-link[data-href]');
        if (tr && !e.target.closest('button, select, input')) location.href = tr.getAttribute('data-href');
    });
    window.addEventListener('popstate', function () { load(location.search, location.hash, false); });

    // ---- Dönem Raporu penceresi ----
    var modal = null;
    function closeModal() { if (modal) { modal.classList.remove('open'); if (modal._back) modal._back.focus(); } }
    page.addEventListener('click', function (e) {
        var b = e.target.closest('[data-per-report]'); if (!b) return;
        var tpl = b.closest('[data-per]').querySelector('template[data-per-notes]'); if (!tpl) return;
        if (!modal) {
            modal = document.createElement('div');
            modal.className = 'confirm-modal per-modal';
            modal.innerHTML = '<div class="confirm-card" role="dialog" aria-modal="true" aria-labelledby="perModalTitle"><div class="per-content"></div><div class="confirm-actions"><button type="button" class="btn" data-per-close>Kapat</button></div></div>';
            document.body.appendChild(modal);
            modal.addEventListener('click', function (ev) { if (ev.target === modal || ev.target.closest('[data-per-close]')) closeModal(); });
            document.addEventListener('keydown', function (ev) { if (ev.key === 'Escape' && modal.classList.contains('open')) closeModal(); });
        }
        var c = modal.querySelector('.per-content');
        c.innerHTML = ''; c.appendChild(tpl.content.cloneNode(true));
        var h = c.querySelector('h2'); if (h) h.id = 'perModalTitle';
        modal._back = b;
        modal.classList.add('open');
        modal.querySelector('[data-per-close]').focus();
    });

    // ---- Koyu / açık görünüm değişince grafik renkleri yenilensin ----
    new MutationObserver(function () { initCharts(); }).observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme', 'data-skin'] });

    ready();
})();
