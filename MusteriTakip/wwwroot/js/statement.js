// Hesap ekstresi: önizleme (PDF / JPG) ve Ekstre Arşivi kartı. Müşteri sayfası (_CustActions) ve Kasa ortak kullanır.
// Ekstre oluşturulunca arşive YAZILMAZ; yalnız Kaydet, WhatsApp'ta paylaş ya da Mail ile gönder yapılınca yazılır.
window.mtStmtPrev = window.mtStmtPrev || (function () {
    'use strict';
    var cur = null, busy = false, zoom = null;
    // JPG ekstrenin renkleri: programın Kurumsal Mavi teması (site.css). PDF (Services/StatementPdf.cs) ve yazdırma sayfası (.st-*) ile aynıdır.
    var colors = { blue: '#0072BC', name: '#005A96', ink: '#2B2F36', soft: '#4B5260', zebra: '#E7ECF0', pay: '#1D6B41', debt: '#C0392B', credit: '#15803D' };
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
            '<div id="stmtPrevBody" style="overflow:auto;overscroll-behavior:contain;flex:0 1 auto;height:62vh;min-height:0;border:1px solid var(--line);border-radius:8px;background:#fff;">' +
            '<div id="stmtPrevZoom"><img id="stmtPrevImg" alt="Hesap ekstresi" draggable="false" style="display:block;width:100%;height:auto;"><div id="stmtPrevPages"></div></div>' +
            '<iframe id="stmtPrevPdf" title="Hesap ekstresi" style="display:block;width:100%;height:100%;border:0;background:#fff;"></iframe></div>' +
            '<form id="stmtMailForm" novalidate hidden><label for="stmtMailTo">E-posta adresi</label>' +
            '<div style="display:flex;gap:8px;"><input type="email" id="stmtMailTo" autocomplete="off" style="flex:1 1 auto;min-width:0;"><button class="btn" id="stmtMailSend" type="submit">Gönder</button></div>' +
            '<p class="pm-error" id="stmtMailErr" role="alert"></p></form>' +
            '<div class="confirm-actions" style="flex-wrap:wrap;"><button class="btn secondary" id="stmtPrevClose" type="button">Kapat</button>' +
            '<button class="btn secondary" id="stmtPrevShare" type="button">WhatsApp\'ta paylaş</button>' +
            '<button class="btn secondary" id="stmtPrevMail" type="button">Mail ile gönder</button>' +
            '<button class="btn" id="stmtPrevSave" type="button">Kaydet</button></div></div>';
        document.body.appendChild(m);
        zoom = zoomer(el('stmtPrevBody'), el('stmtPrevZoom'));

        el('stmtPrevClose').addEventListener('click', close);
        m.addEventListener('click', function (e) { if (e.target === m) close(); });
        document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && isOpen(m)) close(); });

        el('stmtPrevSave').addEventListener('click', once(async function (o) {
            var d = o.cust.id ? await archive(o, 'indir') : null;
            download(d ? d.name : o.name, o.blob);
            toast(d && !o.back ? 'Ekstre indirildi ve arşive kaydedildi.' : o.cust.id && !d ? 'Ekstre indirildi ama arşive kaydedilemedi.' : 'Ekstre indirildi.');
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
            else toast(fail ? fail.trim() : d && !o.back ? 'Ekstre paylaşıldı ve arşive kaydedildi.' : 'Ekstre paylaşıldı.');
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
        var back = cur && cur.back; cur = null;
        el('stmtPrevImg').removeAttribute('src'); el('stmtPrevPdf').removeAttribute('src'); el('stmtPrevPages').textContent = '';
        if (back) setTimeout(back, 0);   // arşivden açıldıysa listeye dönülür (0: aynı Esc tuşu listeyi de kapatmasın)
    }

    // Yakınlaştırma ve gezdirme (JPG ve telefondaki PDF). Fotoğraf penceresiyle aynı: tekerlek büyütür, tık 1,75 kat büyütür / sıfırlar,
    // basılı tutup sürükleyince gezilir. Telefonda iki parmak büyütür, tek parmakla gezilir (tarayıcının kendi kaydırması).
    // Büyütme içerik kutusunun genişliğidir; böylece gezdirme kutunun kaydırmasıyla olur.
    function zoomer(box, inner) {
        var MAX = 6, z = 1, goal = 1, raf = 0, at = null, drag = null, moved = false, pinch = null;
        // Ekrandaki noktanın içerikte denk geldiği yer (0–1)
        function spot(x, y) {
            var r = box.getBoundingClientRect();
            return { fx: (box.scrollLeft + x - r.left) / (inner.offsetWidth || 1), fy: (box.scrollTop + y - r.top) / (inner.offsetHeight || 1) };
        }
        function set(v, s, x, y) {   // s noktası ekranda x, y'ye gelecek biçimde büyütür
            z = Math.min(Math.max(v, 1), MAX);
            inner.style.width = z * 100 + '%';
            box.classList.toggle('stmt-zoomed', z > 1.001);   // phone.js: büyütülmüşken aşağı çekmek kartı kapatmaz
            var r = box.getBoundingClientRect();
            box.scrollLeft = s.fx * inner.offsetWidth - (x - r.left);
            box.scrollTop = s.fy * inner.offsetHeight - (y - r.top);
        }
        function stop() { if (raf) cancelAnimationFrame(raf); raf = 0; }
        function step() {
            var d = goal - z, s = spot(at.x, at.y);
            if (Math.abs(d) < 0.002) { set(goal, s, at.x, at.y); raf = 0; return; }
            set(z + d * 0.2, s, at.x, at.y);
            raf = requestAnimationFrame(step);
        }
        function to(v, x, y) { goal = Math.min(Math.max(v, 1), MAX); at = { x: x, y: y }; if (!raf) raf = requestAnimationFrame(step); }

        box.addEventListener('wheel', function (e) {
            e.preventDefault();
            var dy = e.deltaMode === 1 ? e.deltaY * 33 : (e.deltaMode === 2 ? e.deltaY * 400 : e.deltaY);
            to(goal * Math.exp(-Math.max(-150, Math.min(150, dy)) * 0.002), e.clientX, e.clientY);
        }, { passive: false });
        inner.addEventListener('click', function (e) {
            if (moved) { moved = false; return; }
            to(goal > 1.001 ? 1 : 1.75, e.clientX, e.clientY);
        });
        inner.addEventListener('mousedown', function (e) {
            moved = false;
            if (e.button !== 0) return;
            e.preventDefault(); stop(); goal = z;
            drag = { x: e.clientX, y: e.clientY, l: box.scrollLeft, t: box.scrollTop };
            inner.style.cursor = 'grabbing';
        });
        window.addEventListener('mousemove', function (e) {
            if (!drag) return;
            if (Math.abs(e.clientX - drag.x) + Math.abs(e.clientY - drag.y) > 4) moved = true;
            box.scrollLeft = drag.l - (e.clientX - drag.x); box.scrollTop = drag.t - (e.clientY - drag.y);
        });
        window.addEventListener('mouseup', function () { if (drag) { drag = null; inner.style.cursor = 'grab'; } });

        function two(e) {
            var a = e.touches[0], b = e.touches[1];
            return { d: Math.hypot(a.clientX - b.clientX, a.clientY - b.clientY) || 1, x: (a.clientX + b.clientX) / 2, y: (a.clientY + b.clientY) / 2 };
        }
        box.addEventListener('touchstart', function (e) {
            pinch = null;
            if (e.touches.length !== 2) return;
            stop();
            var p = two(e); pinch = { d: p.d, z: z, s: spot(p.x, p.y) };
        }, { passive: true });
        box.addEventListener('touchmove', function (e) {
            if (!pinch || e.touches.length !== 2) return;
            if (e.cancelable) e.preventDefault();
            var p = two(e); set(pinch.z * p.d / pinch.d, pinch.s, p.x, p.y); goal = z;
        }, { passive: false });
        ['touchend', 'touchcancel'].forEach(function (t) { box.addEventListener(t, function () { pinch = null; }, { passive: true }); });

        return function () {   // yeni ekstre açılınca baştan: kutuya sığmış hâli
            stop(); z = goal = 1; drag = pinch = null; moved = false;
            inner.style.width = '100%'; inner.style.cursor = 'grab'; box.classList.remove('stmt-zoomed'); box.scrollLeft = box.scrollTop = 0;
        };
    }

    // Telefonda PDF: tarayıcı çerçevede gösteremediği için sayfalar pdf.js ile çizilir
    async function drawPages(o) {
        var box = el('stmtPrevPages'); box.textContent = 'Yükleniyor…';
        try {
            var lib = await import('/lib/pdfjs/pdf.min.mjs');
            lib.GlobalWorkerOptions.workerSrc = '/lib/pdfjs/pdf.worker.min.mjs';
            var doc = await lib.getDocument({ data: new Uint8Array(await o.blob.arrayBuffer()) }).promise;
            var sc = doc.numPages > 6 ? 2 : 3;   // büyütünce yazı net kalsın; çok sayfada telefonun belleği dolmasın
            for (var i = 1; i <= doc.numPages && cur === o; i++) {
                var pg = await doc.getPage(i), v = pg.getViewport({ scale: sc }), cv = document.createElement('canvas');
                cv.width = v.width; cv.height = v.height; cv.style.cssText = 'display:block;width:100%;height:auto;';
                await pg.render({ canvas: cv, canvasContext: cv.getContext('2d'), viewport: v }).promise;
                if (cur !== o) break;
                if (i === 1) box.textContent = '';
                box.appendChild(cv);
            }
            doc.loadingTask.destroy();
        } catch (e) { if (cur === o) box.textContent = 'PDF burada gösterilemedi. Kaydet düğmesiyle indirip açabilirsiniz.'; }
    }

    // o: { blob, kind: 'pdf' | 'jpg', cust: { id, name, code, wa, email } } · cust.id 0 ise (birden çok müşteri) arşiv ve mail yoktur
    // Arşivden açılırken: archiveId ve name doludur (yeniden kaydedilmez, işlem aynı kayda eklenir), back: kapanınca listeye dönüş
    function show(o) {
        var m = modal(), pdf = o.kind === 'pdf';
        if (isOpen(m)) close();
        cur = o; o.name = o.name || fileName(o.cust, o.kind); o.url = URL.createObjectURL(o.blob);
        el('stmtPrevTitle').textContent = (o.back ? 'Arşivdeki Ekstre (' : 'Ekstre Önizleme (') + o.kind.toUpperCase() + ')';
        el('stmtPrevHint').textContent = o.back ? o.name : o.cust.id ? 'Kaydettiğinizde ya da gönderdiğinizde ekstre arşivine eklenir.' : 'Birden çok müşteri seçili olduğu için arşive eklenmez.';
        zoom();
        el('stmtPrevImg').style.display = pdf ? 'none' : 'block';
        var phone = !navigator.pdfViewerEnabled || (window.matchMedia && matchMedia('(pointer: coarse)').matches), pages = pdf && phone;
        el('stmtPrevZoom').style.display = pdf && !pages ? 'none' : 'block';
        el('stmtPrevPdf').style.display = pdf && !pages ? 'block' : 'none';
        if (!pdf) el('stmtPrevImg').src = o.url;
        else if (pages) drawPages(o);
        else {
            // toolbar=0: görüntüleyicinin kendi indirme düğmesi gizlenir, oradan indirilen ekstre arşive girmezdi
            el('stmtPrevPdf').src = o.url + '#toolbar=0&navpanes=0&view=FitH';
        }
        el('stmtPrevMail').style.display = o.cust.id ? '' : 'none';
        el('stmtMailForm').hidden = true; el('stmtMailErr').textContent = ''; el('stmtMailTo').value = o.cust.email || '';
        m.classList.add('open');
    }

    // PDF sunucuda hazırlanır ve önizlemede açılır
    async function pdf(url, cust, btn) {
        if (btn) btn.disabled = true;
        try {
            var res = await fetch(url, { credentials: 'same-origin' });
            if (!res.ok || (res.headers.get('content-type') || '').indexOf('application/pdf') < 0) throw 0;
            show({ blob: await res.blob(), kind: 'pdf', cust: cust });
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
    // Arşivdeki dosya, yeni oluşturulan ekstreyle aynı önizlemede açılır; kapatılınca listeye dönülür
    async function openFile(r, cust, btn) {
        btn.disabled = true;
        try {
            var res = await fetch(r.url, { credentials: 'same-origin' });
            if (!res.ok || !/^(application\/pdf|image\/jpeg)/.test(res.headers.get('content-type') || '')) throw 0;
            var blob = await res.blob();
            if (!isOpen(el('stmtArch'))) return;   // beklerken kart kapatıldı
            el('stmtArch').classList.remove('open');
            show({ blob: blob, kind: r.kind.toLowerCase(), cust: cust, name: r.name, archiveId: r.id, back: function () { openArchive(cust); } });
        } catch (e) { toast('Ekstre açılamadı. Yeniden deneyin.'); }
        finally { btn.disabled = false; }
    }
    async function openArchive(cust) {
        var m = archModal(), list = el('stmtArchList'), info = el('stmtArchInfo');
        list.textContent = ''; info.textContent = 'Yükleniyor…'; m.classList.add('open');
        try {
            var res = await fetch('/Statements/List/' + cust.id, { credentials: 'same-origin', cache: 'no-store' });
            if (!res.ok) throw 0;
            var rows = await res.json();
            list.textContent = '';
            info.textContent = rows.length ? rows.length + ' ekstre · açmak için tıklayın' : 'Arşivde ekstre yok. İndirdiğiniz ya da WhatsApp / mail ile gönderdiğiniz ekstreler burada listelenir.';
            rows.forEach(function (r) {
                var a = document.createElement(r.url ? 'button' : 'div'); a.className = 'stmt-arch-row'; a.title = r.name;
                if (r.url) { a.type = 'button'; a.addEventListener('click', function () { openFile(r, cust, a); }); }
                [['k ' + r.kind.toLowerCase(), r.kind], ['d', r.date + '  ' + r.time], ['a', r.url ? r.actions : 'Dosya bulunamadı']].forEach(function (x) {
                    var s = document.createElement('span'); s.className = x[0]; s.textContent = x[1]; a.appendChild(s);
                });
                list.appendChild(a);
            });
        } catch (e) { info.textContent = 'Arşiv yüklenemedi. Yeniden deneyin.'; }
    }

    return { show: show, pdf: pdf, archive: openArchive, colors: colors };
})();
