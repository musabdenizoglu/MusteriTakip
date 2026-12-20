/* Raporlar sayfası (Views/Reports): grafikler (Chart.js, yerel dosya), kart seçicileri, tıklanabilir satırlar, Dönem Raporu penceresi.
   Her kartın yıl / ay / tür / birim seçicisi değişince yalnız o kart sunucudan yeniden çizilir (/Reports/Card); sayfa yenilenmez. */
(function () {
    'use strict';
    var page = document.getElementById('repPage');
    if (!page) return;
    var cardUrl = page.getAttribute('data-card-url');

    // ---- Biçim: 1.234,56 $ · 1.234,56 ₺ ----
    var nf2 = new Intl.NumberFormat('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    var nf0 = new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 0 });
    function sym(unit) { return unit === 'tl' ? ' ₺' : ' $'; }
    function money(v, unit) { return nf2.format(v || 0) + sym(unit); }
    function axis(v, unit) {
        var a = Math.abs(v);
        if (a >= 1e6) return nf2.format(v / 1e6).replace(/,00$/, '') + ' Mn' + sym(unit);
        if (a >= 1e4) return nf0.format(v / 1e3) + ' B' + sym(unit);
        return nf0.format(v) + sym(unit);
    }

    // ---- Renkler: site.css'teki --cat-1 … --cat-7, --cat-other (koyu modda kendiliğinden değişir) ----
    function cssVar(name) { return getComputedStyle(document.body).getPropertyValue('--' + name).trim() || '#888'; }

    function build(box) {
        var canvas = box.querySelector('canvas'), js = box.querySelector('script[type="application/json"]');
        if (!canvas || !js || typeof Chart === 'undefined') return;
        var cfg; try { cfg = JSON.parse(js.textContent); } catch (e) { return; }
        var old = Chart.getChart(canvas); if (old) old.destroy();
        var ink = cssVar('ink-soft') || '#666', line = cssVar('line') || '#ddd';
        var unit = cfg.unit || 'usd';
        var tooltip = {
            callbacks: {
                label: function (c) {
                    var v = c.parsed && typeof c.parsed === 'object' ? c.parsed.y : c.parsed;
                    return ' ' + (c.dataset.label && cfg.type !== 'donut' ? c.dataset.label + ': ' : (cfg.type === 'donut' ? c.label + ': ' : '')) + money(v, unit);
                }
            }
        };
        if (cfg.type === 'donut') {
            var s = cfg.series[0];
            new Chart(canvas, {
                type: 'doughnut',
                data: { labels: cfg.labels, datasets: [{ data: s.data, backgroundColor: s.colors.map(cssVar), borderColor: cssVar('panel') || '#fff', borderWidth: 2, hoverOffset: 6 }] },
                options: {
                    responsive: true, maintainAspectRatio: false, cutout: '68%', animation: { duration: 400 },
                    plugins: { legend: { display: false }, tooltip: tooltip },
                    onHover: function (e, els) { e.native.target.style.cursor = els.length && s.links && s.links[els[0].index] ? 'pointer' : 'default'; },
                    onClick: function (e, els) { if (els.length && s.links && s.links[els[0].index]) location.href = s.links[els[0].index]; }
                }
            });
            return;
        }
        var stacked = cfg.type === 'stacked';
        new Chart(canvas, {
            type: 'bar',
            data: {
                labels: cfg.labels,
                datasets: cfg.series.map(function (x) {
                    return { label: x.name, data: x.data, backgroundColor: cssVar(x.color), borderRadius: stacked ? 0 : 3, maxBarThickness: stacked ? 34 : 22, categoryPercentage: .72, barPercentage: .9 };
                })
            },
            options: {
                responsive: true, maintainAspectRatio: false, animation: { duration: 400 },
                interaction: { mode: 'index', intersect: false },
                plugins: { legend: { display: false }, tooltip: tooltip },
                scales: {
                    x: { stacked: stacked, grid: { display: false }, ticks: { color: ink, autoSkip: false, maxRotation: 0, font: { size: 11 } } },
                    y: { stacked: stacked, beginAtZero: true, grid: { color: line }, border: { display: false }, ticks: { color: ink, font: { size: 11 }, callback: function (v) { return axis(v, unit); } } }
                }
            }
        });
    }
    function initCharts(root) { (root || page).querySelectorAll('.rep-chart').forEach(build); }

    // ---- Kart tazeleme: seçici değişince yalnız o kart sunucudan gelir ----
    function refresh(card, form) {
        var body = card.querySelector('.rep-body');
        if (body) body.classList.add('loading');
        var qs = new URLSearchParams(form ? new FormData(form) : undefined);
        qs.set('name', card.getAttribute('data-rep'));
        fetch(cardUrl + '?' + qs.toString(), { headers: { 'X-Requested-With': 'fetch' }, credentials: 'same-origin' })
            .then(function (r) { if (!r.ok) throw new Error(r.status); return r.text(); })
            .then(function (html) {
                var tmp = document.createElement('div'); tmp.innerHTML = html.trim();
                var fresh = tmp.firstElementChild;
                if (!fresh) throw new Error('boş');
                card.querySelectorAll('canvas').forEach(function (c) { var ch = Chart.getChart && Chart.getChart(c); if (ch) ch.destroy(); });
                card.replaceWith(fresh);
                if (window.mtCardMin) window.mtCardMin(fresh);
                initCharts(fresh);
            })
            .catch(function () {
                if (body) body.classList.remove('loading');
                if (window.mtToast) window.mtToast('Rapor yüklenemedi. Bağlantıyı kontrol edip tekrar deneyin.');
            });
    }
    page.addEventListener('change', function (e) {
        var el = e.target.closest('[data-rep-in]'); if (!el) return;
        var card = el.closest('[data-rep]'); if (card) refresh(card, el.form);
    });
    page.addEventListener('submit', function (e) {
        var f = e.target.closest('[data-rep-form]'); if (!f) return;
        e.preventDefault();
        var card = f.closest('[data-rep]'); if (card) refresh(card, f);
    });

    // ---- Satıra tıklayınca müşteri sayfası ----
    page.addEventListener('click', function (e) {
        var tr = e.target.closest('tr.rep-link[data-href]');
        if (!tr || e.target.closest('a, button, select, input')) return;
        location.href = tr.getAttribute('data-href');
    });

    // ---- Dönem Raporu penceresi ----
    var modal = null;
    function closeModal() { if (modal) { modal.classList.remove('open'); if (modal._back) modal._back.focus(); } }
    page.addEventListener('click', function (e) {
        var b = e.target.closest('[data-per-report]'); if (!b) return;
        var tpl = b.closest('[data-rep]').querySelector('template[data-per-notes]'); if (!tpl) return;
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

    initCharts();
})();
