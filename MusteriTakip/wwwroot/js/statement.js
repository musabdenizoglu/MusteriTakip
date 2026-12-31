// Hesap ekstresi: önizleme (PDF / JPG) ve Ekstre Arşivi kartı. Müşteri sayfası (_CustActions) ve Kasa ortak kullanır.
// Ekstre oluşturulunca arşive YAZILMAZ; yalnız Kaydet, WhatsApp'ta paylaş ya da Mail ile gönder yapılınca yazılır.
window.mtStmtPrev = window.mtStmtPrev || (function () {
    'use strict';
    var cur = null, busy = false;
    function el(id) { return document.getElementById(id); }
    function toast(m) { window.mtStmt.toast(m); }
    function isOpen(m) { return m && m.classList.contains('open'); }
    function pad(v) { return (v < 10 ? '0' : '') + v; }
    function download(name, blob) {
        var a = document.createElement('a'), u = URL.createObjectURL(blob);
        a.href = u; a.download = name; document.body.appendChild(a); a.click(); a.remove();
        setTimeout(function () { URL.revokeObjectURL(u); }, 4000);
    }
    // Arşivdeki adla aynı düzen: KOD-AD-gg.aa.yyyy-SS.dd (dosya adında ":" olamaz)
    function fileName(c, kind) {
        var d = new Date();
        return ((c.code ? c.code + '-' : '') + c.name).replace(/[<>:"\/\\|?*\x00-\x1f]/g, '_').trim() +
            '-' + pad(d.getDate()) + '.' + pad(d.getMonth() + 1) + '.' + d.getFullYear() + '-' + pad(d.getHours()) + '.' + pad(d.getMinutes()) + '.' + kind;
    }
    async function post(url, o, extra) {
        var fd = new FormData();
        fd.append('__RequestVerificationToken', window.mtToken());
        fd.append('customerId', o.cust.id);
        if (o.archiveId) fd.append('archiveId', o.archiveId);
        fd.append('file', o.blob, 'ekstre.' + o.kind);
        Object.keys(extra).forEach(function (k) { fd.append(k, extra[k]); });
        var res = await fetch(url, { method: 'POST', body: fd, credentials: 'same-origin' });
        if (!res.ok) throw new Error('HTTP ' + res.status);
        var d = await res.json();
        if (d.ok && d.id) o.archiveId = d.id;   // aynı önizlemedeki sonraki işlem yeni dosya oluşturmasın
        return d;
    }
    // Arşive kaydeder; olmazsa null (indirme / paylaşım yine de sürer, kullanıcıya söylenir)
    async function archive(o, act) {
        try { var d = await post('/Statements/Save', o, { act: act }); return d.ok ? d : null; } catch (e) { return null; }
    }
    // Düğmeye art arda basılınca aynı ekstre iki kez kaydedilmesin
    function once(fn) {
        return async function () {
            if (busy || !cur) return;
            busy = true;
            try { await fn(cur); } finally { busy = false; }
        };
    }

    function modal() {
        var m = el('stmtPrev');
        if (m) return m;
        m = document.createElement('div'); m.className = 'confirm-modal'; m.id = 'stmtPrev';
        m.innerHTML = '<div class="confirm-card" role="dialog" aria-modal="true" aria-labelledby="stmtPrevTitle" style="max-width:760px;width:94vw;max-height:92vh;display:flex;flex-direction:column;gap:10px;">' +
            '<div class="pay-head"><h2 id="stmtPrevTitle"></h2><button type="button" class="x-close" data-x-for="stmtPrevClose" aria-label="Kapat">✕</button></div>' +
            '<p class="field-hint" style="margin:0;" id="stmtPrevHint"></p>' +
            '<div id="stmtPrevBody" style="overflow:auto;flex:1 1 auto;min-height:0;border:1px solid var(--line);border-radius:8px;background:#fff;">' +
            '<img id="stmtPrevImg" alt="Hesap ekstresi" style="display:block;width:100%;height:auto;">' +
            '<iframe id="stmtPrevPdf" title="Hesap ekstresi" style="display:block;width:100%;height:62vh;border:0;background:#fff;"></iframe></div>' +
            '<form id="stmtMailForm" novalidate hidden><label for="stmtMailTo">E-posta adresi</label>' +
            '<div style="display:flex;gap:8px;"><input type="email" id="stmtMailTo" autocomplete="off" style="flex:1 1 auto;min-width:0;"><button class="btn" id="stmtMailSend" type="submit">Gönder</button></div>' +
            '<p class="pm-error" id="stmtMailErr" role="alert"></p></form>' +
            '<div class="confirm-actions" style="flex-wrap:wrap;"><button class="btn secondary" id="stmtPrevClose" type="button">Kapat</button>' +
            '<button class="btn secondary" id="stmtPrevShare" type="button">WhatsApp\'ta paylaş</button>' +
            '<button class="btn secondary" id="stmtPrevMail" type="button">Mail ile gönder</button>' +
            '<button class="btn" id="stmtPrevSave" type="button">Kaydet</button></div></div>';
        document.body.appendChild(m);

        el('stmtPrevClose').addEventListener('click', close);
        m.addEventListener('click', function (e) { if (e.target === m) close(); });
        document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && isOpen(m)) close(); });

        el('stmtPrevSave').addEventListener('click', once(async function (o) {
            var d = o.cust.id ? await archive(o, 'indir') : null;
            download(d ? d.name : o.name, o.blob);
            toast(d ? 'Ekstre indirildi ve arşive kaydedildi.' : o.cust.id ? 'Ekstre indirildi ama arşive kaydedilemedi.' : 'Ekstre indirildi.');
        }));

        el('stmtPrevShare').addEventListener('click', once(async function (o) {
            var text = (o.cust.id ? 'Merhaba ' + o.cust.name + ', ' : '') + 'hesap ekstreniz ektedir.', shared = false;
            try {
                var f = new File([o.blob], o.name, { type: o.blob.type });
                if (navigator.canShare && navigator.canShare({ files: [f] })) { await navigator.share({ files: [f], text: text }); shared = true; }
            } catch (e) { if (e && e.name === 'AbortError') return; }   // paylaşımdan vazgeçildi: arşive yazılmaz
            if (!shared) {
                download(o.name, o.blob);
                window.open('https://wa.me/' + (o.cust.wa || '') + '?text=' + encodeURIComponent(text), '_blank');
            }
            var d = o.cust.id ? await archive(o, 'whatsapp') : null;
            var fail = o.cust.id && !d ? ' Ekstre arşive kaydedilemedi.' : '';
            if (!shared) toast('Dosya indirildi. WhatsApp sohbetinde ataç (📎) ile ekleyip gönderin.' + fail);
            else toast(fail ? fail.trim() : d ? 'Ekstre paylaşıldı ve arşive kaydedildi.' : 'Ekstre paylaşıldı.');
        }));

        el('stmtPrevMail').addEventListener('click', function () {
            var fm = el('stmtMailForm'); fm.hidden = !fm.hidden;
            if (!fm.hidden) el('stmtMailTo').focus();
        });
        el('stmtMailForm').addEventListener('submit', function (e) { e.preventDefault(); sendMail(); });
        return m;
    }

    var sendMail = once(async function (o) {
        var err = el('stmtMailErr'), b = el('stmtMailSend'), to = el('stmtMailTo').value.trim();
        err.textContent = '';
        if (!to) { err.textContent = 'E-posta adresini yazın.'; return; }
        b.disabled = true; b.textContent = 'Gönderiliyor…';
        try {
            var d = await post('/Statements/Mail', o, { to: to });
            if (d.ok) { toast(d.msg); if (cur === o) el('stmtMailForm').hidden = true; }
            else if (cur === o) err.textContent = d.msg; else toast(d.msg);
        } catch (e) { if (cur === o) err.textContent = 'E-posta gönderilemedi. Yeniden deneyin.'; else toast('E-posta gönderilemedi.'); }
        finally { b.disabled = false; b.textContent = 'Gönder'; }
    });

    function close() {
        var m = el('stmtPrev'); m.classList.remove('open');
        if (cur && cur.url) URL.revokeObjectURL(cur.url);
        cur = null;
        el('stmtPrevImg').removeAttribute('src'); el('stmtPrevPdf').removeAttribute('src');
    }

    // o: { blob, kind: 'pdf' | 'jpg', cust: { id, name, code, wa, email }, html } · cust.id 0 ise (birden çok müşteri) arşiv ve mail yoktur
    // html: ekstrenin sayfa hâli; PDF'i çerçevede gösteremeyen telefonlarda önizleme için
    function show(o) {
        var m = modal(), pdf = o.kind === 'pdf';
        if (isOpen(m)) close();
        cur = o; o.name = fileName(o.cust, o.kind); o.url = URL.createObjectURL(o.blob);
        el('stmtPrevTitle').textContent = 'Ekstre Önizleme (' + o.kind.toUpperCase() + ')';
        el('stmtPrevHint').textContent = o.cust.id ? 'Kaydettiğinizde ya da gönderdiğinizde ekstre arşivine eklenir.' : 'Birden çok müşteri seçili olduğu için arşive eklenmez.';
        el('stmtPrevImg').style.display = pdf ? 'none' : 'block';
        el('stmtPrevPdf').style.display = pdf ? 'block' : 'none';
        if (!pdf) el('stmtPrevImg').src = o.url;
        else {
            var phone = !navigator.pdfViewerEnabled || (window.matchMedia && matchMedia('(pointer: coarse)').matches);
            // toolbar=0: görüntüleyicinin kendi indirme düğmesi gizlenir, oradan indirilen ekstre arşive girmezdi
            el('stmtPrevPdf').src = phone && o.html ? o.html : o.url + '#toolbar=0&navpanes=0&view=FitH';
        }
        el('stmtPrevMail').style.display = o.cust.id ? '' : 'none';
        el('stmtMailForm').hidden = true; el('stmtMailErr').textContent = ''; el('stmtMailTo').value = o.cust.email || '';
        m.classList.add('open');
    }

    // PDF sunucuda hazırlanır ve önizlemede açılır
    async function pdf(url, html, cust, btn) {
        if (btn) btn.disabled = true;
        try {
            var res = await fetch(url, { credentials: 'same-origin' });
            if (!res.ok || (res.headers.get('content-type') || '').indexOf('application/pdf') < 0) throw 0;
            show({ blob: await res.blob(), kind: 'pdf', cust: cust, html: html });
        } catch (e) { toast('PDF hazırlanamadı. Yeniden deneyin.'); }
        finally { if (btn) btn.disabled = false; }
    }

    // ---------------- İşlemler → Ekstre Arşivi ----------------
    function archModal() {
        var m = el('stmtArch');
        if (m) return m;
        m = document.createElement('div'); m.className = 'confirm-modal'; m.id = 'stmtArch';
        m.innerHTML = '<div class="confirm-card" role="dialog" aria-modal="true" aria-labelledby="stmtArchTitle" style="max-width:560px;width:94vw;max-height:86vh;display:flex;flex-direction:column;gap:10px;">' +
            '<div class="pay-head"><h2 id="stmtArchTitle">Ekstre Arşivi</h2><button type="button" class="x-close" data-x-for="stmtArchClose" aria-label="Kapat">✕</button></div>' +
            '<p class="field-hint" style="margin:0;" id="stmtArchInfo" role="status"></p><div id="stmtArchList" class="stmt-arch"></div>' +
            '<div class="confirm-actions"><button class="btn secondary" id="stmtArchClose" type="button">Kapat</button></div></div>';
        document.body.appendChild(m);
        var hide = function () { m.classList.remove('open'); };
        el('stmtArchClose').addEventListener('click', hide);
        m.addEventListener('click', function (e) { if (e.target === m) hide(); });
        document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && isOpen(m)) hide(); });
        return m;
    }
    async function openArchive(custId) {
        var m = archModal(), list = el('stmtArchList'), info = el('stmtArchInfo');
        list.textContent = ''; info.textContent = 'Yükleniyor…'; m.classList.add('open');
        try {
            var res = await fetch('/Statements/List/' + custId, { credentials: 'same-origin', cache: 'no-store' });
            if (!res.ok) throw 0;
            var rows = await res.json();
            list.textContent = '';
            info.textContent = rows.length ? rows.length + ' ekstre · açmak için tıklayın' : 'Arşivde ekstre yok. İndirdiğiniz ya da WhatsApp / mail ile gönderdiğiniz ekstreler burada listelenir.';
            rows.forEach(function (r) {
                var a = document.createElement(r.url ? 'a' : 'div'); a.className = 'stmt-arch-row'; a.title = r.name;
                if (r.url) { a.href = r.url; a.target = '_blank'; a.rel = 'noopener'; }
                [['k ' + r.kind.toLowerCase(), r.kind], ['d', r.date + '  ' + r.time], ['a', r.url ? r.actions : 'Dosya bulunamadı']].forEach(function (x) {
                    var s = document.createElement('span'); s.className = x[0]; s.textContent = x[1]; a.appendChild(s);
                });
                list.appendChild(a);
            });
        } catch (e) { info.textContent = 'Arşiv yüklenemedi. Yeniden deneyin.'; }
    }

    return { show: show, pdf: pdf, archive: openArchive };
})();
