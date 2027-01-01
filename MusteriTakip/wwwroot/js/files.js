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
            return !body.querySelector('[data-of-err="1"]');
        } catch (e) {
            toast('İşlem yapılamadı. Sayfayı yenileyip tekrar deneyin.');
            return false;
        } finally { body.classList.remove('busy'); }
    }

    // Yükleme: XHR ile (ilerleme yüzdesi için)
    function upload(body, files) {
        var inp = body.querySelector('[data-of-file]'); if (!inp || !files || !files.length || body.__xhr) return;
        var fd = new FormData();
        Array.prototype.forEach.call(files, function (f) { fd.append('files', f, f.name); });
        fd.append('__RequestVerificationToken', token());
        var total = Array.prototype.reduce.call(files, function (s, f) { return s + f.size; }, 0);
        var prog = body.querySelector('[data-of-prog]'), bar = prog && prog.querySelector('i'), txt = prog && prog.querySelector('span');
        if (prog) { prog.hidden = false; bar.style.width = '0%'; txt.textContent = files.length + ' dosya yükleniyor… %0'; }
        body.classList.add('busy');
        var xhr = body.__xhr = new XMLHttpRequest();
        xhr.open('POST', inp.getAttribute('data-of-url'));
        xhr.setRequestHeader('X-Requested-With', 'fetch');
        xhr.upload.onprogress = function (e) {
            if (!prog) return;
            var p = Math.min(99, Math.round((e.lengthComputable ? e.loaded / e.total : e.loaded / (total || 1)) * 100));
            bar.style.width = p + '%'; txt.textContent = files.length + ' dosya yükleniyor… %' + p;
        };
        xhr.onloadend = function () { body.__xhr = null; };
        xhr.onload = function () {
            body.classList.remove('busy');
            if (xhr.status >= 200 && xhr.status < 300) apply(body, xhr.responseText);
            else { if (prog) prog.hidden = true; toast(xhr.status === 413 ? 'Dosyalar çok büyük. Daha az dosyayla tekrar deneyin.' : 'Dosyalar yüklenemedi.'); }
        };
        xhr.onerror = function () { body.classList.remove('busy'); if (prog) prog.hidden = true; toast('Dosyalar yüklenemedi. Bağlantıyı kontrol edin.'); };
        xhr.send(fd);
    }

    // ---- Çıkış koruması: eklenen dosyalar ve harici linkler müşteriye bildirilsin mi? ----
    // Kart kapatılırken (site.js → mtCloseGuard) ve başka sayfaya geçilirken sorulur. Sekme / tarayıcı kapatılırken
    // özel soru gösterilemez, tarayıcının kendi uyarısı çıkar; yine de kapatılırsa şerit sonraki açılışta durur.
    function waiting(m) {
        var body = m && m.querySelector('[data-of-body]');
        return body && !body.__leave && (body.__xhr || body.querySelector('[data-of-pending]')) ? body : null;
    }
    function openCard() { return waiting(document.querySelector('.of-modal.open')); }
    // WhatsApp'ta gönderildiği programdan anlaşılamaz: dönünce sorulur. "Evet" denmedikçe şerit durur, kart açık kalır
    function askWaSent(yes) {
        window.mtAsk('WhatsApp mesajını gönderdiniz mi?', { okLabel: 'Evet, gönderdim', cancelLabel: 'Hayır, göndermedim', onOk: yes });
    }
    function askLeave(body, go) {
        if (!window.mtAsk) return;
        if (body.__xhr) {
            window.mtAsk('Dosyalar hâlâ yükleniyor. Çıkarsanız yükleme iptal edilir.', {
                okLabel: 'Yüklemeyi iptal et', cancelLabel: 'Bekle', danger: true,
                // Soru açıkken yükleme bitmiş olabilir: o zaman asıl soruya geçilir
                onOk: function () { if (body.__xhr) { body.__xhr.abort(); body.__leave = true; go(); } else if (waiting(body.parentNode)) askLeave(body, go); else go(); }
            });
            return;
        }
        var strip = body.querySelector('[data-of-pending]'), names = strip.getAttribute('data-of-pending').split('\n');
        var list = names.slice(0, 3).join(', ') + (names.length > 3 ? ' ve ' + (names.length - 3) + ' tane daha' : '');
        var run = async function (sel, force) {
            var b = body.querySelector(sel), ok = !b || await post(body, b.getAttribute('data-of-wan') || b.getAttribute('data-of-post'));
            if (!ok && !force) return;   // e-posta gönderilemedi: kart açık kalır
            body.__leave = true; go();
        };
        var wa = body.querySelector('[data-of-wan]'), mail = body.querySelector('[data-of-send]');
        var byMail = function () { run('[data-of-send]', false); };
        var byWa = function () { window.open(wa.href, '_blank', 'noopener'); askWaSent(function () { run('[data-of-wan]', false); }); };   // tıklama anında: açılır pencere engeline takılmasın
        window.mtAsk('Eklediğiniz ' + strip.getAttribute('data-of-what') + ' müşteriye bildirilsin mi? (' + list + ')', {
            okLabel: !wa ? 'Evet, gönder' : mail ? 'Mail ile gönder' : 'WhatsApp ile gönder', alt2Label: wa && mail ? 'WhatsApp ile gönder' : '', onAlt2: byWa, altLabel: 'Hayır, gönderme', cancelLabel: 'Karta dön',
            onOk: mail ? byMail : byWa, onAlt: function () { run('[data-of-skip]', true); }
        });
    }
    window.mtCloseGuard = function (m, close) {
        var body = waiting(m); if (!body) return false;
        askLeave(body, close);
        return true;
    };
    // Menü ve bağlantılar (window, yakalama: site.js'in sayfa değiştirmesinden önce)
    window.addEventListener('click', function (e) {
        var t = e.target.closest && e.target.closest('a[href], [data-href], [data-back]:not(.confirm-modal)');
        if (!t || e.ctrlKey || e.metaKey || e.shiftKey || t.target === '_blank' || t.hasAttribute('download') || t.closest('.confirm-modal, #lockScreen')) return;
        var body = openCard(); if (!body) return;
        e.preventDefault(); e.stopImmediatePropagation();
        askLeave(body, function () {
            var lost = !t.isConnected; if (lost) document.body.appendChild(t);   // kısayolun geçici bağlantısı
            t.click(); if (lost) t.remove();
        });
    }, true);
    window.addEventListener('beforeunload', function (e) { if (openCard()) { e.preventDefault(); e.returnValue = ''; } });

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
        var b = e.target.closest && e.target.closest('[data-of-post],[data-of-copy],[data-of-ext],[data-of-wa],[data-of-wan]'); if (!b) return;
        var body = bodyOf(b); if (!body) return;
        if (b.hasAttribute('data-of-post')) {
            e.preventDefault();
            var go = function () { post(body, b.getAttribute('data-of-post')); };
            if (b.getAttribute('data-ask')) ask(b.getAttribute('data-ask'), b.getAttribute('data-ok'), go, b.classList.contains('danger')); else go();
        } else if (b.hasAttribute('data-of-wan')) {
            askWaSent(function () { post(body, b.getAttribute('data-of-wan')); });   // WhatsApp kendi sekmesinde açılır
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
