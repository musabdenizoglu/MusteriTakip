/* 📎 Sipariş dosyaları ve paylaşım kartı (Views/Orders/Files.cshtml + _FilesBody.cshtml).
   Her işlem sayfa yenilenmeden yapılır: sunucu kartın gövdesini yeniden çizip döndürür, burada yerine konur.
   Gövdedeki data-of-msg mesajı bildirim olarak, <template data-of-clip> tablodaki 📎 düğmesinin yeni hâli olarak kullanılır. */
(function () {
    'use strict';
    function token() { return window.mtToken ? window.mtToken() : ((document.querySelector('input[name="__RequestVerificationToken"]') || {}).value || ''); }
    function toast(msg) { if (!msg) return; if (window.mtToast) window.mtToast(msg); }
    function ask(msg, okLabel, onOk, danger) { if (window.mtAsk) window.mtAsk(msg, { okLabel: okLabel || 'Tamam', cancelLabel: 'Vazgeç', danger: danger, onOk: onOk }); }
    function bodyOf(el) { return el.closest('[data-of-body]'); }

    // Sunucudan gelen gövdeyi yerine koyar, mesajı gösterir, satırdaki 📎 düğmesini günceller
    function apply(body, html) {
        body.innerHTML = html;
        var m = body.querySelector('[data-of-msg]');
        if (m && m.getAttribute('data-of-msg')) {
            if (m.getAttribute('data-of-del') === '1' && window.mtFlash) window.mtFlash(m.getAttribute('data-of-msg'), 'del');   // silindi: kırmızı balon
            else toast(m.getAttribute('data-of-msg'));
        }
        var tpl = body.querySelector('template[data-of-clip]');
        if (tpl) {
            var fresh = tpl.content.firstElementChild;
            var id = fresh && fresh.getAttribute('data-of-clip-id');
            if (id) document.querySelectorAll('[data-of-clip-id="' + id + '"]').forEach(function (old) {
                if (!old.closest('[data-of-body]')) old.replaceWith(fresh.cloneNode(true));
            });
        }
    }

    async function post(body, url, data) {
        var fd = data || new FormData();
        fd.append('__RequestVerificationToken', token());
        body.classList.add('busy');
        try {
            var res = await fetch(url, { method: 'POST', body: fd, credentials: 'same-origin', headers: { 'X-Requested-With': 'fetch' } });
            if (!res.ok) throw new Error(res.status);
            apply(body, await res.text());
        } catch (e) {
            toast('İşlem yapılamadı. Sayfayı yenileyip tekrar deneyin.');
        } finally { body.classList.remove('busy'); }
    }

    // Yükleme: XHR ile (ilerleme yüzdesi için)
    function upload(body, files) {
        var inp = body.querySelector('[data-of-file]'); if (!inp || !files || !files.length) return;
        var fd = new FormData();
        Array.prototype.forEach.call(files, function (f) { fd.append('files', f, f.name); });
        fd.append('__RequestVerificationToken', token());
        var total = Array.prototype.reduce.call(files, function (s, f) { return s + f.size; }, 0);
        var prog = body.querySelector('[data-of-prog]'), bar = prog && prog.querySelector('i'), txt = prog && prog.querySelector('span');
        if (prog) { prog.hidden = false; bar.style.width = '0%'; txt.textContent = files.length + ' dosya yükleniyor… %0'; }
        body.classList.add('busy');
        var xhr = new XMLHttpRequest();
        xhr.open('POST', inp.getAttribute('data-of-url'));
        xhr.setRequestHeader('X-Requested-With', 'fetch');
        xhr.upload.onprogress = function (e) {
            if (!prog) return;
            var p = Math.min(99, Math.round((e.lengthComputable ? e.loaded / e.total : e.loaded / (total || 1)) * 100));
            bar.style.width = p + '%'; txt.textContent = files.length + ' dosya yükleniyor… %' + p;
        };
        xhr.onload = function () {
            body.classList.remove('busy');
            if (xhr.status >= 200 && xhr.status < 300) apply(body, xhr.responseText);
            else { if (prog) prog.hidden = true; toast(xhr.status === 413 ? 'Dosyalar çok büyük. Daha az dosyayla tekrar deneyin.' : 'Dosyalar yüklenemedi.'); }
        };
        xhr.onerror = function () { body.classList.remove('busy'); if (prog) prog.hidden = true; toast('Dosyalar yüklenemedi. Bağlantıyı kontrol edin.'); };
        xhr.send(fd);
    }

    document.addEventListener('change', function (e) {
        var t = e.target, body;
        if (t.matches && t.matches('[data-of-file]') && (body = bodyOf(t))) { upload(body, t.files); return; }
        if (t.matches && t.matches('[data-of-opt]') && (body = bodyOf(t))) {
            var fd = new FormData(); fd.append('on', t.checked ? 'true' : 'false');
            post(body, t.getAttribute('data-of-opt'), fd);
            return;
        }
        // Özel linkin geçerlilik süresi
        if (t.matches && t.matches('[data-of-life]') && (body = bodyOf(t))) {
            var fl = new FormData(); fl.append('days', t.value);
            post(body, t.getAttribute('data-of-life'), fl);
        }
    });

    document.addEventListener('click', async function (e) {
        var b = e.target.closest && e.target.closest('[data-of-post],[data-of-copy],[data-of-ext],[data-of-wa]'); if (!b) return;
        var body = bodyOf(b); if (!body) return;
        if (b.hasAttribute('data-of-post')) {
            e.preventDefault();
            var go = function () { post(body, b.getAttribute('data-of-post')); };
            if (b.getAttribute('data-ask')) ask(b.getAttribute('data-ask'), b.getAttribute('data-ok'), go, b.classList.contains('danger')); else go();
        } else if (b.hasAttribute('data-of-copy')) {
            var inp = body.querySelector('input[data-of-share-url]'), ok = false;
            try { await navigator.clipboard.writeText(inp.value); ok = true; }
            catch (x) { inp.select(); try { ok = document.execCommand('copy'); } catch (y) { } }
            toast(ok ? 'Link kopyalandı.' : 'Kopyalanamadı; linki seçip kopyalayın.');
        } else if (b.hasAttribute('data-of-ext')) {
            var typed = (body.querySelector('[data-of-ext-in]') || {}).value || '', fd = new FormData(); fd.append('url', typed);
            await post(body, b.getAttribute('data-of-ext'), fd);
            var again = body.querySelector('[data-of-err="1"]') && body.querySelector('[data-of-ext-in]');   // eklenemedi: yazılan link kaybolmasın
            if (again) { again.value = typed; again.focus(); }
        } else if (b.hasAttribute('data-of-wa')) {
            // Bağlantı kendi sekmesinde açılır; yalnız hareket kaydı için arka planda bildirilir
            var f2 = new FormData(); f2.append('__RequestVerificationToken', token());
            fetch(b.getAttribute('data-of-wa'), { method: 'POST', body: f2, credentials: 'same-origin' }).catch(function () { });
        }
    });

    // Harici link kutusunda Enter = Ekle
    document.addEventListener('keydown', function (e) {
        if (e.key !== 'Enter' || !e.target.matches || !e.target.matches('[data-of-ext-in]')) return;
        e.preventDefault(); var body = bodyOf(e.target), b = body && body.querySelector('[data-of-ext]'); if (b) b.click();
    });
    // Salt okunur link kutusuna tıklayınca tamamı seçilir
    document.addEventListener('focusin', function (e) { if (e.target.matches && e.target.matches('input[data-of-share-url]')) e.target.select(); });

    // Karta sürükle-bırak
    function dropTarget(e) { var d = e.target.closest && e.target.closest('.of-card'); return d && d.querySelector('[data-of-body]'); }
    document.addEventListener('dragover', function (e) {
        var body = dropTarget(e); if (!body || !e.dataTransfer || Array.prototype.indexOf.call(e.dataTransfer.types || [], 'Files') < 0) return;
        e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; body.classList.add('drag');
    });
    document.addEventListener('dragleave', function (e) {
        var body = dropTarget(e); if (body && !body.contains(e.relatedTarget)) body.classList.remove('drag');
    });
    document.addEventListener('drop', function (e) {
        var body = dropTarget(e); if (!body) return;
        e.preventDefault(); e.stopPropagation(); body.classList.remove('drag');
        if (e.dataTransfer && e.dataTransfer.files.length) upload(body, e.dataTransfer.files);
    }, true);
})();
