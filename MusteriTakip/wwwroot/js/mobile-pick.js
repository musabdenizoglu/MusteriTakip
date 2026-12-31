/* Müşteri Takip — telefonda kayıt seçimi (yalnız yönetici): müşteri sayfası (Siparişler, Hesap Hareketleri), Kasa, Giderler.
   Karta yarım saniye basılı tutunca seçim modu açılır; alt menünün üstünde seçim çubuğu, "Seçim menüsü"nde ekstre / kolaj / silme.
   Seçim bu sayfalar arasında ortaktır: sessionStorage'da tek anahtarda durur, kayıt anahtarı data-rec değeridir (price:5, payment:3, expense:2).
   Kart bilgisi: data-pt tür (order / debt / payment / expense), data-pc müşteri kimliği, data-pn müşteri adı.
   Seçim yalnız Vazgeç'te, başarılı silmede ve oturum kapanınca (_LoginLayout) biter. Çubuk ve menü: Views/Shared/_MbPick.cshtml */
(function () {
    'use strict';
    var $ = function (id) { return document.getElementById(id); };
    var bar = $('mbPick'), lists = Array.from(document.querySelectorAll('[data-pick]'));
    if (!bar || !lists.length) return;
    var KEY = 'mtPick', HOLD = 500, MOVE = 10, born = Date.now();
    var CARD = '[data-pick] .mb-card[data-rec]';
    var sheet = $('mbPickSheet'), card = sheet.querySelector('.mb-sheet-card'), here = parseInt(bar.dataset.cust, 10) || 0;
    var on = false, sel = new Map(), busy = '', gone = 0;   // busy: sürerken çubukta yazan metin · gone: son silmenin zamanı
    var EXPIRED = 'Oturumunuz sona erdi. Sayfayı yenileyip yeniden giriş yapın.';

    // ---------------- saklama ----------------
    function load() {
        var s = null; try { s = JSON.parse(sessionStorage.getItem(KEY)); } catch (e) { }
        on = !!(s && s.on); sel = new Map(on ? s.items.map(function (x) { return [x.k, x]; }) : []); gone = s && s.gone || 0;
    }
    function save() {
        try {
            if (on || gone) sessionStorage.setItem(KEY, JSON.stringify({ on: on, items: Array.from(sel.values()), gone: gone }));
            else sessionStorage.removeItem(KEY);
        } catch (e) { }
    }
    function end() { on = false; sel.clear(); save(); paint(); }

    // ---------------- döküm: "3 sipariş, 2 ödeme · 2 müşteri (AD1, AD2)" ----------------
    var NAMES = [['order', 'sipariş'], ['debt', 'borç'], ['payment', 'ödeme'], ['expense', 'gider']];
    function items(test) { return Array.from(sel.values()).filter(test || Boolean); }
    var notExpense = function (x) { return x.t !== 'expense'; };
    var ordersHere = function (x) { return here && x.t === 'order' && x.c === here; };
    function custs(list) {
        var m = new Map(); list.forEach(function (x) { if (x.c) m.set(x.c, x.n); });
        return { n: m.size, ids: Array.from(m.keys()), names: cut(Array.from(m.values())) };
    }
    function cut(a) { return a.length > 6 ? a.slice(0, 5).join(', ') + ' ve ' + (a.length - 5) + ' diğer' : a.join(', '); }
    function counts(list) {
        return NAMES.map(function (x) { var n = list.filter(function (i) { return i.t === x[0]; }).length; return n ? n + ' ' + x[1] : ''; }).filter(Boolean).join(', ');
    }
    function summary(list) { var c = custs(list); return counts(list) + (c.n ? ' · ' + c.n + ' müşteri (' + c.names + ')' : ''); }

    // ---------------- ekrana yansıtma ----------------
    function cards() { return lists.flatMap(function (l) { return Array.from(l.querySelectorAll('.mb-card[data-rec]')); }); }
    function info(c) { return { k: c.dataset.rec, t: c.dataset.pt, c: parseInt(c.dataset.pc, 10) || 0, n: c.dataset.pn || '' }; }
    function paint() {
        document.documentElement.classList.toggle('mb-picking', on);
        cards().forEach(function (c) {
            var picked = on && sel.has(c.dataset.rec);
            c.classList.toggle('mb-picked', picked);
            if (on) { c.setAttribute('role', 'checkbox'); c.setAttribute('aria-checked', picked ? 'true' : 'false'); c.tabIndex = 0; }
            else ['role', 'aria-checked', 'tabindex'].forEach(function (a) { c.removeAttribute(a); });
        });
        bar.hidden = !on;
        var text = on ? busy || sel.size + ' kayıt seçildi' : '';
        if ($('mbPickCount').textContent !== text) $('mbPickCount').textContent = text;
        $('mbPickOpen').disabled = !!busy || !sel.size; $('mbPickCancel').disabled = !!busy;
    }
    function work(text) { busy = text; paint(); }
    function toggle(c, add) {
        if (busy) return;
        var k = c.dataset.rec;
        if (add || !sel.has(k)) sel.set(k, info(c)); else sel.delete(k);
        save(); paint();
    }
    function start() { if (!on) { on = true; save(); } paint(); bar.focus({ preventScroll: true }); }
    window.mtPick = start;   // Hesap Ekstresi kartı → "Seçilenleri ekstre yap"

    // ---------------- uzun basma ----------------
    var press = null, touched = 0, mute = 0;   // mute: bu ana kadar gelen tıklama yutulur (uzun basmanın ardından gelen)
    function drop() { if (press) clearTimeout(press.timer); press = null; }
    function fire() {
        var p = press; if (!p || p.fired || busy || !p.card.isConnected) return;
        clearTimeout(p.timer); p.fired = true; mute = Infinity;
        on = true; toggle(p.card, true);
        try { if (navigator.vibrate) navigator.vibrate(15); } catch (e) { }
    }
    document.addEventListener('touchstart', function (e) {
        drop(); mute = 0; touched = Date.now();
        var t = e.target, c = e.touches.length === 1 && t.closest && t.closest(CARD);
        if (!c || t.closest('.mb-acts')) return;
        press = { card: c, x: e.touches[0].clientX, y: e.touches[0].clientY, fired: false, timer: setTimeout(fire, HOLD) };
    }, { passive: true });
    document.addEventListener('touchmove', function (e) {
        if (!press || press.fired) return;
        var t = e.touches[0];
        if (e.touches.length > 1 || Math.hypot(t.clientX - press.x, t.clientY - press.y) > MOVE) drop();
    }, { passive: true });
    document.addEventListener('scroll', function () { if (press && !press.fired) drop(); }, { passive: true, capture: true });
    ['touchend', 'touchcancel'].forEach(function (n) {
        document.addEventListener(n, function (e) {
            if (press && press.fired) { mute = Date.now() + 500; if (e.cancelable) e.preventDefault(); }
            drop();
        }, { passive: false });
    });
    window.addEventListener('click', function (e) {
        if (Date.now() < mute) { mute = 0; e.preventDefault(); e.stopImmediatePropagation(); }
    }, true);
    // Android'in uzun basma menüsü (resmi indir, paylaş…) çıkmasın; zamanlayıcıdan önce geldiyse uzun basma sayılır
    document.addEventListener('contextmenu', function (e) {
        if (!e.target.closest || !e.target.closest('[data-pick] .mb-card') || !(on || press || Date.now() - touched < 3000)) return;
        e.preventDefault(); fire();
    });

    // ---------------- moddayken karta dokunma ----------------
    lists.forEach(function (l) {
        // Kartın içi dokunmaya kapalıdır (mobile-pages.css): fotoğraf ve not açılmaz.
        // preventDefault: mobile.js ayrıntı penceresini / müşteri sayfasını açmaz. Yıl sonu devri: data-rec yok, seçilmez
        l.addEventListener('click', function (e) {
            var c = on && e.target.closest('.mb-card'); if (!c) return;
            e.preventDefault(); if (c.dataset.rec) toggle(c);
        });
        l.addEventListener('keydown', function (e) {
            if (!on || (e.key !== ' ' && e.key !== 'Enter') || !e.target.matches('.mb-card[data-rec]')) return;
            e.preventDefault(); toggle(e.target);
        });
        // Liste yenilenince işaretler yeniden konur. Listede olmayan kayıt seçimden düşmez: başka sayfada ya da dönemde olabilir
        new MutationObserver(function () { if (on) paint(); }).observe(l, { childList: true });
    });
    $('mbPickCancel').addEventListener('click', end);

    // ---------------- seçim menüsü (aşağıdan açılır) ----------------
    var calm = matchMedia('(prefers-reduced-motion: reduce)');
    var isOpen = function () { return sheet.classList.contains('open'); };
    function opt(id, off, text) { var b = $(id); b.disabled = off; b.querySelector('small').textContent = text; }
    function openSheet() {
        var all = items(), rec = items(notExpense), ex = all.length - rec.length, own = items(ordersHere).length;
        $('mbPickTitle').textContent = all.length + ' kayıt seçildi';
        $('mbPickSum').textContent = summary(all);
        opt('mbPickStmt', !rec.length, !rec.length ? 'Yalnız gider seçili. Giderler ekstreye girmez.' : ex ? ex + ' gider ekstreye eklenmez' : counts(rec));
        $('mbPickCollage').hidden = !own;
        opt('mbPickCollage', false, 'Bu müşterinin ' + own + ' siparişi');
        sheet.classList.remove('closing'); sheet.classList.add('open');
        card.focus({ preventScroll: true });
    }
    function closeSheet() {
        if (!isOpen()) return;
        var pulled = !!card.style.transform;   // aşağı çekilerek kapandıysa kart zaten aşağıda (phone.js)
        sheet.classList.remove('open');
        if (!pulled && !calm.matches) {
            sheet.classList.add('closing');
            setTimeout(function () { sheet.classList.remove('closing'); }, 200);
        }
        if (!bar.hidden) $('mbPickOpen').focus({ preventScroll: true });
    }
    $('mbPickOpen').addEventListener('click', openSheet);
    sheet.addEventListener('click', function (e) { if (e.target === sheet) closeSheet(); });
    window.addEventListener('keydown', function (e) {
        if (!isOpen()) return;
        if (e.key === 'Escape') { e.preventDefault(); e.stopImmediatePropagation(); closeSheet(); }
        else if (e.key === 'Tab') {   // odak menünün içinde kalsın
            var b = Array.from(sheet.querySelectorAll('button:not([hidden]):not(:disabled)')), i = b.indexOf(document.activeElement);
            e.preventDefault(); if (b.length) b[(i + (e.shiftKey ? (i < 0 ? 0 : -1) : 1) + b.length) % b.length].focus();
        }
    }, true);
    function choose(id, fn) { $(id).addEventListener('click', function () { closeSheet(); fn(); }); }
    choose('mbPickStmt', statement); choose('mbPickCollage', askCollage); choose('mbPickDel', remove);

    // ---------------- sunucu ----------------
    function form(name, values, extra) {
        var fd = new FormData(); fd.append('__RequestVerificationToken', window.mtToken());
        values.forEach(function (v) { fd.append(name, v); });
        Object.keys(extra || {}).forEach(function (k) { fd.append(k, extra[k]); });
        return fd;
    }
    async function json(url, body) {
        var res;
        try { res = await fetch(url, { method: body ? 'POST' : 'GET', body: body, credentials: 'same-origin' }); }
        catch (e) { throw new Error('Bağlantı kurulamadı. İnterneti kontrol edip yeniden deneyin.'); }
        if (res.redirected || res.status === 401) throw new Error(EXPIRED);
        if (!res.ok) throw new Error('İşlem yapılamadı. Yeniden deneyin.');
        return res.json();
    }
    // Seçimi sunucuyla tazeler: gerçekten silinmiş kayıtlar düşer, ad ve tür güncellenir. Seçim boş kaldıysa false
    async function check() {
        var rows = await json('/Kasa/SelectedInfo', form('keys', Array.from(sel.keys()))), now = new Map(rows.map(function (r) { return [r.k, r]; })), lost = 0;
        Array.from(sel.keys()).forEach(function (k) { if (now.has(k)) sel.set(k, now.get(k)); else { sel.delete(k); lost++; } });
        if (!sel.size) { end(); window.mtFlash('Seçilen kayıtlar daha önce silinmiş.', 'err'); return false; }
        save(); paint();
        if (lost) window.mtFlash(lost + ' kayıt daha önce silinmiş, seçimden çıkarıldı.', 'err');
        return true;
    }
    // Bekleyen iş: düğmeler kapanır, hata olursa balonda söylenir
    async function run(text, fn) {
        if (busy) return;
        work(text);
        try { await fn(); } catch (e) { window.mtFlash(e.message || 'İşlem yapılamadı. Yeniden deneyin.', 'err'); }
        finally { work(''); }
    }

    // ---------------- seçilenleri sil ----------------
    function remove() {
        run('Hazırlanıyor…', async function () {
            if (!await check()) return;
            window.mtAsk(summary(items()) + ' çöp kutusuna taşınsın mı?', { okLabel: 'Sil', cancelLabel: 'Vazgeç', danger: true, onOk: function () { run('Siliniyor…', doRemove); } });
        });
    }
    async function doRemove() {
        var res, back = location.pathname + location.search;
        try { res = await fetch('/Kasa/DeleteSelected', { method: 'POST', body: form('keys', Array.from(sel.keys()), { returnUrl: back }), credentials: 'same-origin' }); }
        catch (e) { throw new Error('Silinemedi. İnterneti kontrol edip yeniden deneyin.'); }
        if (new URL(res.url).pathname !== location.pathname) { if (res.redirected) throw new Error(EXPIRED); throw new Error('Silinemedi. Yeniden deneyin.'); }
        if (!res.ok) throw new Error('Silinemedi. Yeniden deneyin.');
        var doc = new DOMParser().parseFromString(await res.text(), 'text/html');
        gone = Date.now(); end();
        window.mtSyncPage(doc); window.mtShowUndo(doc);
    }

    // ---------------- seçilenleri ekstre yap ----------------
    function statement() {
        run('Hazırlanıyor…', async function () {
            if (!await check()) return;
            var rec = items(notExpense), c = custs(rec), ex = sel.size - rec.length;
            if (!rec.length) throw new Error('Yalnız gider seçili. Giderler ekstreye girmez.');
            var go = function () { run('Hazırlanıyor…', function () { return openStatement(rec, ex ? ex + ' gider ekstreye eklenmedi.' : ''); }); };
            if (c.n > 1) window.mtAsk('Seçimde ' + c.n + ' müşterinin kaydı var (' + c.names + '). Tek ekstrede birlikte görünecekler.', { okLabel: 'Devam', cancelLabel: 'Vazgeç', onOk: go });
            else if (here && c.ids[0] !== here) window.mtAsk('Seçilen kayıtlar bu müşterinin değil. Ekstre ' + c.names + ' adına hazırlanacak.', { okLabel: 'Devam', cancelLabel: 'Vazgeç', onOk: go });
            else setTimeout(go, 0);   // önceki iş bitsin
        });
    }
    async function openStatement(rec, note) {
        var keys = rec.map(function (x) { return x.k; });
        // Tek müşteriyse arşiv, mail ve WhatsApp onun adınadır; birden çoksa id 0 gelir (StatementCust)
        var cust = await json('/Kasa/StatementCust?sel=' + encodeURIComponent(keys.join(',')));
        await window.mtStmtPrev.openSel('/Kasa/StatementPdf', keys, cust, null, note);
    }

    // ---------------- seçilenleri kolaj yap ----------------
    function askCollage() {
        window.mtAsk('Filigranlı mı, filigransız mı?', {
            okLabel: 'Filigranlı', altLabel: 'Filigransız', cancelLabel: 'Vazgeç',
            onOk: function () { collage(false); }, onAlt: function () { collage(true); }
        });
    }
    function names(list) { return cut(list.map(function (p) { return p.code; })); }
    function collage(raw) {
        run('Hazırlanıyor…', async function () {
            var ids = items(ordersHere).map(function (x) { return x.k.split(':')[1]; });
            var d = await json('/Collage/Photos', form('ids', ids, { customerId: here }));
            // Eksik fotoğrafın yerine başkası konmaz: hangi siparişte olmadığı söylenir
            var none = d.photos.filter(function (p) { return raw ? !p.shown && !p.original : !p.shown; });
            var noRaw = raw ? d.photos.filter(function (p) { return p.shown && !p.original; }) : [];
            var use = d.photos.filter(function (p) { return raw ? p.original : p.shown; });
            var msg = [];
            if (noRaw.length) msg.push(noRaw.length + ' siparişin filigransız fotoğrafı yok (' + names(noRaw) + ').');
            if (none.length) msg.push(none.length + ' siparişin fotoğrafı yok (' + names(none) + ').');
            confirmRest(msg, use.length, function () { run('Fotoğraflar hazırlanıyor…', function () { return build(d.cust, use, raw); }); });
        });
    }
    // Eksik varsa "onlar olmadan devam edilsin mi?" diye sorar; geriye fotoğraf kalmıyorsa söyleyip bırakır
    function confirmRest(msg, left, go) {
        if (!left) throw new Error((msg.join(' ') || 'Seçilen siparişler bulunamadı.') + ' Kolaj yapılamadı.');
        if (!msg.length) { setTimeout(go, 0); return; }
        window.mtAsk(msg.join(' ') + ' Onlar olmadan devam edilsin mi?', { okLabel: 'Devam', cancelLabel: 'Vazgeç', onOk: go });
    }
    async function build(cust, use, raw) {
        var ext = raw ? 'originalExt' : 'shownExt';
        var r = await window.mtCollage.load(use.map(function (p) { return { url: raw ? p.original : p.shown, ext: p[ext] }; }),
            function (i) { work('Fotoğraf ' + i + ' / ' + use.length); });
        if (r.bad.some(function (b) { return b.why === 'auth'; })) throw new Error(EXPIRED);
        if (r.bad.some(function (b) { return b.why === 'net'; })) throw new Error('Fotoğraflar indirilemedi. İnterneti kontrol edip yeniden deneyin.');
        var msg = !r.bad.length ? [] : [r.bad.length + ' siparişin fotoğrafı bu tarayıcıda açılamıyor (' +
            cut(r.bad.map(function (b) { var p = use[b.i]; return p.code + (p[ext] ? ' ' + p[ext] : ''); })) + ').'];
        confirmRest(msg, r.items.length, function () { run('Kolaj hazırlanıyor…', function () { return finish(cust, r.items, raw); }); });
    }
    async function finish(cust, photos, raw) {
        var jpg = await window.mtCollage.draw(photos); if (!jpg) throw new Error('Kolaj oluşturulamadı. Yeniden deneyin.');
        window.mtStmtPrev.collage({ cust: cust, jpg: jpg, pdf: await window.mtCollage.pdf(jpg), raw: raw });
    }

    // Geri tuşuyla bellekten dönen sayfa: seçim başka sayfada değişmiş olabilir; silme yapıldıysa liste de eskidir
    window.addEventListener('pageshow', function (e) {
        if (!e.persisted) return;
        load(); if (gone > born) { location.reload(); return; }
        paint();
    });
    load(); paint();
})();
