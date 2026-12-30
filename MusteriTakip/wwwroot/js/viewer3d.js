/* 3B önizleme (STL ikili/ASCII ve OBJ) — pencere, indirme ve mesajlar.
   Yönetici 📎 kartı, müşteri portalı ve siparişe özel link sayfası ortak kullanır:
   Viewer3D.open({ url: 'dosya verisinin adresi', name: 'yuzuk.stl', title: 'isteğe bağlı başlık' }) · Viewer3D.close()
   ya da data-v3="adres" data-name="ad" (isteğe bağlı data-title="başlık") işaretli düğme.
   Harici link (Drive / Dropbox): data-v3-link da varsa (link: true) adres dosyayı değil, dosyanın yerini JSON verir (LinkPreviewService);
   dosya oradan doğrudan bu cihazın geçici belleğine alınır, indirilenlere ve tarayıcı önbelleğine yazılmaz.
   Asıl çizim viewer3d-scene.js'tedir (Three.js); o ve viewer3d-worker.js yalnız önizleme açılınca yüklenir.
   Üçgen sayısı / ölçüler yalnız yönetici ekranında görünür: script etiketinde data-admin varsa. */
(function () {
    'use strict';
    if (window.Viewer3D) return;
    var me = document.currentScript, base = me.src.replace(/[^/]*$/, ''), admin = me.hasAttribute('data-admin');
    var V = '3';   // viewer3d-scene.js ya da viewer3d-worker.js değişince artırın (tarayıcı eski kopyayı kullanmasın)

    var METALS = [['Sarı altın', '#FBEBC4', '#E3B968', '#A87C35'], ['Beyaz altın / gümüş', '#FFFFFF', '#CFCFD2', '#8E8F94'], ['Rose altın', '#FBE1D5', '#E0A48B', '#A66A54'], ['Mum (döküm)', '#A9C8E4', '#6C9DCB', '#4A78A3']];
    var MSG = {
        yok: ['Dosya bulunamadı', 'Dosya kaldırılmış ya da taşınmış olabilir.'],
        izin: ['Önizleme açılamadı', 'Oturumunuz sona ermiş olabilir. Sayfayı yenileyip tekrar deneyin.'],
        ag: ['Model indirilemedi', 'İnternet bağlantınızı kontrol edip tekrar deneyin.'],
        bozuk: ['Bu dosya açılamadı', 'Dosya bozuk ya da eksik olabilir.'],
        paylasim: ['Dosyaya ulaşılamadı', 'Dosya silinmiş ya da “bağlantıya sahip olan herkes” olarak paylaşılmamış olabilir.'],
        servis: ['Önizleme şu anda açılamıyor', admin ? 'Google isteği kabul etmedi. API anahtarını, izinli site adreslerini ve Drive API’nin açık olduğunu denetleyin.' : 'Dosyayı adının yazdığı düğmeye basarak indirebilirsiniz.'],
        tur: ['Bu dosya önizlenemiyor', 'Yalnız STL ve OBJ dosyaları önizlenebilir.'],
        buyuk: ['Dosya önizleme için çok büyük', 'En fazla 200 MB’lık dosyalar önizlenebilir.'],
        kayip: ['Görüntü durdu', 'Önizlemeyi kapatıp yeniden açın.'],
        webgl: ['Tarayıcınız 3B önizlemeyi desteklemiyor', 'Tarayıcınızı güncelleyin ya da başka bir tarayıcıyla deneyin.']
    };
    function I(d) { return '<svg viewBox="0 0 24 24" aria-hidden="true">' + d + '</svg>'; }
    var ICON = {
        x: I('<path d="M6 6l12 12M18 6L6 18"/>'), i: I('<circle cx="12" cy="12" r="8.5"/><path d="M12 11v5M12 7.8v.1"/>'),
        full: I('<path d="M9 4H4v5M15 4h5v5M9 20H4v-5M15 20h5v-5"/>'), small: I('<path d="M4 9h5V4M20 9h-5V4M4 15h5v5M20 15h-5v5"/>'),
        turn: I('<path d="M4 12c0-2 3.6-3.6 8-3.6s8 1.6 8 3.6-3.6 3.6-8 3.6"/><path d="M14.5 13l-2.7 2.6 2.7 2.6"/>')
    };
    function get(k) { try { return localStorage.getItem(k); } catch (e) { return null; } }
    function put(k, v) { try { localStorage.setItem(k, v); } catch (e) { } }
    function fail(code) { var e = new Error(code); e.v3 = code; return e; }

    // Harici link: dosyanın yerini sunucudan (izin orada denetlenir), adını ve boyutunu Drive'dan öğrenir
    var LINK_MAX = 200 * 1024 * 1024;
    async function linkInfo(url, signal) {
        var res, p;
        try { res = await fetch(url, { credentials: 'same-origin', cache: 'no-store', signal: signal }); } catch (e) { throw fail('ag'); }
        if (res.status === 401 || res.status === 403 || res.redirected) throw fail('izin');
        if (!res.ok) throw fail(res.status === 404 ? 'yok' : 'ag');
        try { p = await res.json(); } catch (e) { throw fail('ag'); }
        if (p.kind !== 'drive') return { url: p.url, name: p.name, total: 0, headers: {} };
        var h = {}; if (p.resourceKey) h['X-Goog-Drive-Resource-Keys'] = p.url.match(/files\/([^?]+)/)[1] + '/' + p.resourceKey;
        res = await fetchLink(p.url + '&fields=name,size', h, signal);
        try { p.meta = await res.json(); } catch (e) { throw fail('ag'); }
        if (!/\.(stl|obj)$/i.test(p.meta.name || '')) throw fail('tur');
        if (+p.meta.size > LINK_MAX) throw fail('buyuk');
        return { url: p.url + '&alt=media', name: p.meta.name, total: +p.meta.size || 0, headers: h };
    }
    async function fetchLink(url, headers, signal) {
        var res;
        try { res = await fetch(url, { credentials: 'omit', cache: 'no-store', headers: headers, signal: signal }); } catch (e) { throw fail('ag'); }
        if (res.status === 404 || res.status === 410 || (res.ok && /text\/html/i.test(res.headers.get('Content-Type') || ''))) throw fail('paylasim');
        if (!res.ok) throw fail(/googleapis\.com/.test(url) ? 'servis' : 'paylasim');
        return res;
    }

    // Dosyayı ilerleme yüzdesiyle indirir (pencere kapanınca signal ile iptal edilir); link = linkInfo sonucu
    async function fetchBuf(url, signal, onPct, link) {
        var res;
        if (link) {
            res = await fetchLink(url, link.headers, signal);
            if (+res.headers.get('Content-Length') > LINK_MAX) throw fail('buyuk');
        } else try { res = await fetch(url, { credentials: 'same-origin', signal: signal }); } catch (e) { throw fail('ag'); }
        if (res.status === 401 || res.status === 403 || (res.redirected && /text\/html/i.test(res.headers.get('Content-Type') || ''))) throw fail('izin');
        if (!res.ok) throw fail(res.status === 404 ? 'yok' : 'ag');
        try {
            var total = +res.headers.get('Content-Length') || (link && link.total) || 0;
            if (!res.body || !total) return await res.arrayBuffer();
            var reader = res.body.getReader(), got = 0, out = new Uint8Array(total);
            for (;;) {
                var r = await reader.read(); if (r.done) break;
                if (got + r.value.length > out.length) { var bigger = new Uint8Array(Math.max(out.length * 2, got + r.value.length)); bigger.set(out); out = bigger; }
                out.set(r.value, got); got += r.value.length; onPct(Math.min(100, Math.round(got * 100 / total)));
            }
            return got === out.length ? out.buffer : out.buffer.slice(0, got);
        } catch (e) { throw fail('ag'); }
    }

    function hasGL() {
        try {
            var g = window.WebGL2RenderingContext && document.createElement('canvas').getContext('webgl2'); if (!g) return false;
            var x = g.getExtension('WEBGL_lose_context'); if (x) x.loseContext();
            return true;
        } catch (e) { return false; }
    }

    // Son açılan model sayfa açıkken bellekte tutulur: yeniden açılınca indirilmez. En çok 10 dakika (sunucudaki izin ve
    // hareket kaydı yine denetlensin) ve en çok 64 MB (telefonun belleği dolmasın).
    var KEEP = 10 * 60 * 1000, KEEP_MAX = 64 * 1024 * 1024, kept = null, keptT = 0;
    function drop() { clearTimeout(keptT); kept = null; }
    function keep(url, d) {
        drop();
        var n = 0; Object.keys(d).forEach(function (k) { n += d[k] && d[k].byteLength || 0; });
        if (n > KEEP_MAX) return;
        kept = { url: url, data: d, at: Date.now() }; keptT = setTimeout(drop, KEEP);
    }
    function recall(url) { if (kept && (kept.url !== url || Date.now() - kept.at >= KEEP)) drop(); return kept && kept.data; }

    var cleanup = null;
    function close() { if (cleanup) { var c = cleanup; cleanup = null; c(); } }

    async function open(o) {
        close();
        var name = o.name || '', metal = Math.min(METALS.length - 1, Math.max(0, parseInt(get('mt_v3_metal'), 10) || 0));
        var back = document.activeElement, reduce = !!(window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches);
        var m = document.createElement('div');
        m.className = 'v3-ov';
        m.innerHTML = '<div class="v3-box" role="dialog" aria-modal="true" aria-label="3B önizleme" tabindex="-1">'
            + '<canvas class="v3-cv" role="img"></canvas>'
            + '<div class="v3-top"><span class="v3-name"></span>'
            + (admin ? '<button type="button" class="v3-b" data-a="info" title="Model bilgisi" aria-label="Model bilgisi" aria-expanded="false" hidden>' + ICON.i + '</button>' : '')
            + '<button type="button" class="v3-b" data-a="full" title="Tam ekran" aria-label="Tam ekran" hidden>' + ICON.full + '</button>'
            + '<button type="button" class="v3-b" data-a="close" title="Kapat" aria-label="Önizlemeyi kapat">' + ICON.x + '</button></div>'
            + (admin ? '<div class="v3-info" role="status" hidden></div>' : '')
            + '<div class="v3-hint" hidden>' + ICON.turn + '<span>Döndürmek için sürükleyin</span></div>'
            + '<div class="v3-cols" role="radiogroup" aria-label="Metal rengi">' + METALS.map(function (c, i) {
                return '<button type="button" role="radio" data-c="' + i + '" aria-checked="' + (i === metal) + '" tabindex="' + (i === metal ? 0 : -1) + '" title="' + c[0] + '" aria-label="' + c[0] + '"><i style="background:radial-gradient(circle at 34% 28%,' + c[1] + ',' + c[2] + ' 52%,' + c[3] + ')"></i></button>';
            }).join('') + '</div>'
            + '<div class="v3-load" role="status"><svg viewBox="0 0 64 64" aria-hidden="true"><circle cx="32" cy="32" r="28"/><circle class="v3-arc" cx="32" cy="32" r="28" pathLength="100"/></svg><b></b><span>Model yükleniyor</span></div>'
            + '</div>';
        var $ = function (s) { return m.querySelector(s); };
        var box = $('.v3-box'), cv = $('.v3-cv'), load = $('.v3-load'), hint = $('.v3-hint'), info = $('.v3-info'), cols = $('.v3-cols');
        $('.v3-name').textContent = o.title || name; cv.setAttribute('aria-label', '3B model: ' + (o.title || name) + '. Ok tuşlarıyla döndürebilir, + ve − ile yakınlaştırabilirsiniz.');
        document.body.appendChild(m);
        requestAnimationFrame(function () { m.classList.add('on'); });
        box.focus({ preventScroll: true });

        var ac = new AbortController(), sig = { signal: ac.signal }, dead = false, scene = null, worker = null, ro = null, mo = null, lockMo = null, hintT = 0, cw = null;
        cleanup = function () {
            dead = true; ac.abort(); clearTimeout(hintT); if (cw) { cw.onclose = null; cw.destroy(); cw = null; }
            if (worker) { worker.terminate(); worker = null; }
            if (ro) ro.disconnect(); if (mo) mo.disconnect(); if (lockMo) lockMo.disconnect();
            if (document.fullscreenElement === box) document.exitFullscreen().catch(function () { });
            m.classList.remove('on');
            // Kapanış geçişi bitince WebGL ve bellek tamamen boşaltılır
            setTimeout(function () { if (scene) { scene.dispose(); scene = null; } m.remove(); }, reduce ? 0 : 200);
            if (back && back !== document.body && document.contains(back)) try { back.focus({ preventScroll: true }); } catch (e) { }
        };

        // Android geri tuşu / hareketi: sayfadan çıkmaz, yalnız önizlemeyi kapatır (sayfa geçmişine dokunulmaz)
        if (window.CloseWatcher) try { cw = new CloseWatcher(); cw.onclose = function () { cw = null; close(); }; } catch (e) { cw = null; }

        // ---------------- Kapatma ve klavye: yalnız önizleme etkilenir, alttaki pencere tuşları / tıklamayı görmez ----------------
        window.addEventListener('keydown', function (e) {
            e.stopImmediatePropagation();
            if (e.key === 'Escape') { e.preventDefault(); if (document.fullscreenElement === box) document.exitFullscreen().catch(function () { }); else close(); return; }
            if (e.key === 'Tab') {
                var f = Array.prototype.filter.call(box.querySelectorAll('button'), function (b) { return b.tabIndex >= 0 && b.offsetParent !== null; });
                var a = document.activeElement, i = f.indexOf(a);
                if (i < 0 || (e.shiftKey ? i === 0 : i === f.length - 1)) { e.preventDefault(); f[e.shiftKey ? f.length - 1 : 0].focus(); }
                return;
            }
            if (e.ctrlKey || e.metaKey || e.altKey) return;
            if (cols.contains(document.activeElement) && /^Arrow/.test(e.key)) {   // renkler arasında ok tuşları
                e.preventDefault(); var d = /Right|Down/.test(e.key) ? 1 : METALS.length - 1; pick((metal + d) % METALS.length, true); return;
            }
            if (scene && scene.key(e.key)) { e.preventDefault(); touched(); }
            else if (/^(Arrow|Page|Home|End|Backspace)/.test(e.key) || (e.key === ' ' && document.activeElement === box)) e.preventDefault();   // arkadaki sayfa kaymasın
        }, { capture: true, signal: ac.signal });
        var downBg = false;
        m.addEventListener('pointerdown', function (e) { downBg = e.target === m; });
        m.addEventListener('click', function (e) {
            e.stopPropagation();
            if (e.target === m) { if (downBg) close(); return; }
            var c = e.target.closest('[data-c]'), b = e.target.closest('[data-a]'), a = b && b.getAttribute('data-a');
            if (c) pick(+c.dataset.c);
            else if (a === 'close') close();
            else if (a === 'full') { if (document.fullscreenElement === box) document.exitFullscreen(); else box.requestFullscreen({ navigationUI: 'hide' }).catch(function () { }); }
            else if (a === 'info') { info.hidden = !info.hidden; b.setAttribute('aria-expanded', String(!info.hidden)); }
        });
        // Arkadaki sayfa kaymasın / tarayıcı sayfayı yakınlaştırmasın
        ['wheel', 'touchmove', 'gesturestart'].forEach(function (t) { m.addEventListener(t, function (e) { if (e.cancelable) e.preventDefault(); }, { passive: false }); });
        // Program kendiliğinden kilitlenirse kilit ekranı önizlemenin altında kalmasın
        var lock = document.getElementById('lockScreen');
        if (lock) { lockMo = new MutationObserver(function () { if (lock.classList.contains('open')) close(); }); lockMo.observe(lock, { attributes: true, attributeFilter: ['class'] }); }

        // ---------------- Düğmeler ----------------
        function pick(i, focus) {
            metal = i; put('mt_v3_metal', i);
            cols.querySelectorAll('button').forEach(function (b, k) { b.setAttribute('aria-checked', String(k === i)); b.tabIndex = k === i ? 0 : -1; if (focus && k === i) b.focus(); });
            if (scene) scene.setMetal(i);
        }
        var fb = $('[data-a=full]');
        if (document.fullscreenEnabled && box.requestFullscreen) {   // iPhone'da yoktur: düğme gizli kalır, pencere zaten ekranı kaplar
            fb.hidden = false;
            document.addEventListener('fullscreenchange', function () {
                var on = document.fullscreenElement === box, t = on ? 'Tam ekrandan çık' : 'Tam ekran';
                fb.innerHTML = on ? ICON.small : ICON.full; fb.title = t; fb.setAttribute('aria-label', t);
            }, sig);
        }
        function touched(wheel) {
            if (!hint.hidden && !wheel) { put('mt_v3_hint', '1'); hint.classList.remove('on'); clearTimeout(hintT); hintT = setTimeout(function () { hint.hidden = true; }, 300); }
        }

        // ---------------- Yükleme ekranı ----------------
        var arc = $('.v3-arc'), pct = load.querySelector('b'), txt = load.querySelector('span');
        function error(code) {
            if (dead) return;
            var t = MSG[code] || MSG.bozuk;
            if (!load.isConnected) box.appendChild(load);
            m.classList.remove('v3-ready'); m.classList.add('v3-bad'); hint.hidden = true; load.classList.add('err'); load.setAttribute('role', 'alert'); pct.textContent = t[0]; txt.textContent = t[1];
            ac.signal.aborted || (worker && (worker.terminate(), worker = null));
        }
        if (!hasGL()) { error('webgl'); return; }

        try {
            // Dosya inerken Three.js ve arka plan işçisi de hazırlanır
            var modP = import(base + 'viewer3d-scene.js?v=' + V).catch(function () { throw fail('ag'); });
            modP.catch(function () { });
            var link = o.link ? await linkInfo(o.url, ac.signal) : null, src = link ? link.url : o.url;
            if (dead) return;
            if (link) name = link.name;
            var data = recall(src);
            if (!data) {
                worker = new Worker(base + 'viewer3d-worker.js?v=' + V);
                var buf = await fetchBuf(src, ac.signal, function (p) { if (!dead) { load.classList.add('pct'); arc.style.strokeDashoffset = 100 - p; pct.textContent = '%' + p; } }, link);
                if (dead) return;
                load.classList.remove('pct'); arc.style.strokeDashoffset = ''; pct.textContent = ''; txt.textContent = 'Model hazırlanıyor';
                var dataP = new Promise(function (ok, no) {
                    worker.onmessage = function (e) { if (e.data.ok) ok(e.data); else no(fail('bozuk')); };
                    worker.onerror = function (e) { if (e.preventDefault) e.preventDefault(); no(fail('bozuk')); };
                });
                worker.postMessage({ buf: buf, obj: /\.obj$/i.test(name) }, [buf]); buf = null;
                dataP.catch(function () { });
                data = await dataP; if (dead) return;
                worker.terminate(); worker = null;
                keep(src, data);
            }
            var mod = await modP; if (dead) return;

            try { scene = mod.create({ canvas: cv, reduce: reduce, onTouch: touched, onLost: function () { error('kayip'); } }); } catch (e) { throw fail('webgl'); }
            var dark = function () { return document.documentElement.getAttribute('data-theme') === 'dark'; };
            scene.setDark(dark()); scene.setMetal(metal);
            mo = new MutationObserver(function () { if (scene && !dead) scene.setDark(dark()); });
            mo.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] });
            // Düğmelerin kapladığı kenarlar dışında kalan alana göre ortalanır
            var fit = function () {
                if (!scene || dead) return;
                var b = box.getBoundingClientRect(), c = cols.getBoundingClientRect(), t = $('.v3-top').getBoundingClientRect(), side = c.height > c.width;
                scene.resize(box.clientWidth, box.clientHeight, side ? { t: 14, b: 14, l: 14, r: 14 } : { t: t.bottom - b.top + 4, b: b.bottom - c.top + 6, l: 10, r: 10 });
            };
            fit(); ro = new ResizeObserver(fit); ro.observe(box);
            if (info) {
                var nf = function (x) { return x.toLocaleString('tr-TR', { maximumFractionDigits: 1 }); };
                info.innerHTML = '<b></b><span></span><span></span><small>Dosyada birim bilgisi yok; ölçüler dosyadaki sayılardır.</small>';
                info.children[0].textContent = name; info.children[1].textContent = data.tris.toLocaleString('tr-TR') + ' üçgen'; info.children[2].textContent = data.size.map(nf).join(' × ');
                $('[data-a=info]').hidden = false;
            }
            await scene.setModel(data); data = null; if (dead) return;
            m.classList.add('v3-ready');
            setTimeout(function () { if (m.classList.contains('v3-ready')) load.remove(); }, 400);
            if (!get('mt_v3_hint')) { hint.hidden = false; hintT = setTimeout(function () { hint.classList.add('on'); }, 700); }
        } catch (e) {
            if (dead) return;
            ac.signal.aborted || error(e && e.v3 || 'bozuk');
        }
    }

    window.Viewer3D = { open: open, close: close };

    // Her sayfada ortak: data-v3="adres" data-name="ad" işaretli düğmeler önizlemeyi açar (portal ve özel link sayfası)
    document.addEventListener('click', function (e) {
        var b = e.target.closest && e.target.closest('[data-v3]'); if (!b) return;
        e.preventDefault();
        open({ url: b.getAttribute('data-v3'), name: b.getAttribute('data-name') || '', title: b.getAttribute('data-title') || '', link: b.hasAttribute('data-v3-link') });
    });
})();
