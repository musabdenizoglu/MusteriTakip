// Hesap ekstresi: dönem seçme kartı, önizleme (PDF / JPG) ve Ekstre Arşivi kartı.
// Müşteri sayfası (_CustActions), Kasa ve müşteri girişi (Views/Portal) ortak kullanır; site.js'e bağlı değildir (müşteri girişinde yüklenmez).
// PDF ve JPG sunucuda aynı tasarımdan üretilir (Services/StatementPdf.cs). Yöneticide ekstre oluşturulunca arşive YAZILMAZ;
// yalnız Kaydet, WhatsApp'ta paylaş ya da Mail ile gönder yapılınca yazılır. Müşteri girişinde arşiv ve mail yoktur.
// Telefondaki model kolajı da aynı önizlemede açılır (collage): metinleri WORDS'ten gelir, arşive hiç yazılmaz.
window.mtStmtPrev = window.mtStmtPrev || (function () {
    'use strict';
    var cur = null, busy = false, zoom = null, toastT = 0, drawNo = 0;
    var EXPIRED = 'Oturumunuz sona erdi. Sayfayı yenileyip yeniden giriş yapın.';
    // Önizlemedeki belgenin adı geçen metinler
    var WORDS = {
        stmt: { name: 'Ekstre', title: 'Hesap Ekstresi', text: 'hesap ekstreniz ektedir.', file: 'ekstre', mail: '/Statements/Mail' },
        collage: { name: 'Kolaj', title: 'Kolaj', text: 'model kolajınız ektedir.', file: 'kolaj', mail: '/Collage/Mail' }
    };
    function el(id) { return document.getElementById(id); }
    function toast(msg) {
        var t = el('mtToast');
        if (!t) {
            t = document.createElement('div'); t.id = 'mtToast'; t.setAttribute('role', 'status'); t.setAttribute('aria-live', 'polite');
            t.style.cssText = 'position:fixed;left:50%;bottom:26px;transform:translateX(-50%);z-index:3000;background:#222;color:#fff;padding:12px 18px;border-radius:6px;font-size:.92rem;box-shadow:0 6px 20px rgba(0,0,0,.25);max-width:90vw;display:none';
            document.body.appendChild(t);
        }
        t.textContent = msg; t.style.display = ''; clearTimeout(toastT); toastT = setTimeout(function () { t.style.display = 'none'; }, 4500);
    }
    function isOpen(m) { return m && m.classList.contains('open'); }
    // Kartın ✕ düğmesi, Kapat / Vazgeç ile aynı işi yapar (yönetici sayfalarında bunu site.js de yapar: iki kez çalışmasın)
    function wireX(m, hide) { m.querySelector('.x-close').addEventListener('click', function (e) { e.stopPropagation(); hide(); }); }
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
    // Ekrandaki dosya: { blob, name, archiveId, url }. PDF ve JPG ayrı tutulur, arşivde de ayrı kayıttır
    function doc(o) { return o.docs[o.kind]; }
    function addDoc(o, kind, blob, name, archiveId) {
        o.docs[kind] = { kind: kind, blob: blob, name: name || fileName(o.cust, kind), archiveId: archiveId, url: URL.createObjectURL(blob) };
    }
    function mails(o) { return !o.portal && !!o.cust.id; }          // mail: yalnız yönetici, tek müşteri
    function keeps(o) { return mails(o) && o.w === WORDS.stmt; }   // arşiv: ayrıca yalnız ekstre

    // Ekstreyi sunucudan alır. Olmazsa kullanıcıya gösterilecek mesajla hata verir (e.say)
    async function load(url, kind) {
        function fail(msg) { var e = new Error(msg || 'hata'); e.say = msg; return e; }
        var res = await fetch(url + (kind === 'jpg' ? (url.indexOf('?') < 0 ? '?' : '&') + 'jpg=true' : ''), { credentials: 'same-origin', headers: { 'X-Requested-With': 'fetch' } });
        if (res.status === 401 || res.redirected) throw fail(EXPIRED);
        if (res.status === 403) throw fail('Hesap ekstresini görme izniniz yok.');
        if (res.status === 422) throw fail((await res.json()).msg);
        if (!res.ok || (res.headers.get('content-type') || '').indexOf(kind === 'jpg' ? 'image/jpeg' : 'application/pdf') < 0) throw fail();
        return { blob: await res.blob(), empty: res.headers.has('X-Stmt-Empty') };
    }
    async function post(url, o, d, extra) {
        var fd = new FormData();
        fd.append('__RequestVerificationToken', window.mtToken());
        fd.append('customerId', o.cust.id);
        if (d.archiveId) fd.append('archiveId', d.archiveId);
        fd.append('file', d.blob, o.w.file + '.' + d.kind);
        Object.keys(extra).forEach(function (k) { fd.append(k, extra[k]); });
        var res = await fetch(url, { method: 'POST', body: fd, credentials: 'same-origin' });
        if (!res.ok) throw new Error('HTTP ' + res.status);
        var r = await res.json();
        if (r.ok && r.id) d.archiveId = r.id;   // aynı dosyayla sonraki işlem yeni kayıt oluşturmasın
        return r;
    }
    // Arşive kaydeder; olmazsa null (indirme / paylaşım yine de sürer, kullanıcıya söylenir)
    async function archive(o, d, act) {
        try { var r = await post('/Statements/Save', o, d, { act: act }); return r.ok ? r : null; } catch (e) { return null; }
    }
    // Düğmeye art arda basılınca aynı ekstre iki kez kaydedilmesin; işlem sürerken PDF / JPG de değişmesin
    function once(fn) {
        return async function () {
            if (busy || !cur) return;
            busy = true;
            try { await fn(cur, doc(cur)); } finally { busy = false; }
        };
    }

    function modal() {
        var m = el('stmtPrev');
        if (m) return m;
        m = document.createElement('div'); m.className = 'confirm-modal'; m.id = 'stmtPrev';
        m.innerHTML = '<div class="confirm-card" role="dialog" aria-modal="true" aria-labelledby="stmtPrevTitle" style="max-width:760px;width:94vw;max-height:92vh;display:flex;flex-direction:column;gap:10px;">' +
            '<div class="pay-head"><h2 id="stmtPrevTitle"></h2><span class="stmt-tag" id="stmtPrevTag" hidden></span><button type="button" class="x-close" aria-label="Kapat">✕</button></div>' +
            '<p class="field-hint" style="margin:0;" id="stmtPrevHint"></p>' +
            '<div id="stmtPrevBody" style="overflow:auto;overscroll-behavior:contain;flex:0 1 auto;height:62vh;min-height:0;border:1px solid var(--line);border-radius:8px;background:#fff;">' +
            '<div id="stmtPrevZoom"><img id="stmtPrevImg" alt="" draggable="false" style="display:block;width:100%;height:auto;"><div id="stmtPrevPages"></div></div>' +
            '<iframe id="stmtPrevPdf" style="display:block;width:100%;height:100%;border:0;background:#fff;"></iframe></div>' +
            '<form id="stmtMailForm" novalidate hidden><label for="stmtMailTo">E-posta adresi</label>' +
            '<div style="display:flex;gap:8px;"><input type="email" id="stmtMailTo" autocomplete="off" style="flex:1 1 auto;min-width:0;"><button class="btn" id="stmtMailSend" type="submit">Gönder</button></div>' +
            '<p class="pm-error" id="stmtMailErr" role="alert"></p></form>' +
            '<div class="confirm-actions stmt-acts"><button class="btn secondary" id="stmtPrevClose" type="button">Kapat</button>' +
            '<button class="btn secondary" id="stmtPrevKind" type="button"></button>' +
            '<button class="btn secondary" id="stmtPrevPrint" type="button">Yazdır</button>' +
            '<button class="btn secondary" id="stmtPrevShare" type="button"></button>' +
            '<button class="btn secondary" id="stmtPrevMail" type="button">Mail ile gönder</button>' +
            '<button class="btn" id="stmtPrevSave" type="button">Kaydet</button></div></div>';
        document.body.appendChild(m);
        zoom = zoomer(el('stmtPrevBody'), el('stmtPrevZoom'));

        el('stmtPrevClose').addEventListener('click', close); wireX(m, close);
        m.addEventListener('click', function (e) { if (e.target === m) close(); });
        document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && isOpen(m)) close(); });

        el('stmtPrevKind').addEventListener('click', once(async function (o) {
            var b = this, kind = o.kind === 'pdf' ? 'jpg' : 'pdf';
            if (!o.docs[kind]) {
                b.disabled = true; b.textContent = 'Hazırlanıyor…';
                try {
                    var r = await load(o.src, kind);
                    if (cur !== o) return;
                    addDoc(o, kind, r.blob);
                } catch (e) { if (cur === o) { note(e.say || 'Resim oluşturulamadı. Yeniden deneyin.', true); kindBtn(o); } return; }
                finally { b.disabled = false; }
            }
            o.kind = kind; paint(o);
        }.bind(el('stmtPrevKind'))));

        el('stmtPrevPrint').addEventListener('click', once(async function (o) {
            var b = el('stmtPrevPrint'); b.disabled = true; b.textContent = 'Hazırlanıyor…';
            try { await print(o); } finally { b.disabled = false; b.textContent = 'Yazdır'; }
        }));

        el('stmtPrevSave').addEventListener('click', once(async function (o, f) {
            var d = keeps(o) ? await archive(o, f, 'indir') : null;
            download(d ? d.name : f.name, f.blob);
            toast(o.w.name + (d && !o.back ? ' indirildi ve arşive kaydedildi.' : keeps(o) && !d ? ' indirildi ama arşive kaydedilemedi.' : ' indirildi.'));
        }));

        el('stmtPrevShare').addEventListener('click', once(async function (o, f) {
            var text = o.portal ? 'Hesap ekstresi' : (o.cust.id ? 'Merhaba ' + o.cust.name + ', ' : '') + o.w.text, shared = false;
            try {
                var file = new File([f.blob], f.name, { type: f.blob.type });
                if (navigator.canShare && navigator.canShare({ files: [file] })) { await navigator.share({ files: [file], text: text }); shared = true; }
            } catch (e) { if (e && e.name === 'AbortError') return; }   // paylaşımdan vazgeçildi: arşive yazılmaz
            if (!shared) {
                download(f.name, f.blob);
                if (o.portal) { toast('Bu tarayıcı dosya paylaşamıyor. Ekstre indirildi; göndereceğiniz mesaja dosya olarak ekleyin.'); return; }
                window.open('https://wa.me/' + (o.cust.wa || '') + '?text=' + encodeURIComponent(text), '_blank');
            }
            if (o.portal) return;
            var d = keeps(o) ? await archive(o, f, 'whatsapp') : null;
            var fail = keeps(o) && !d ? ' Ekstre arşive kaydedilemedi.' : '';
            if (!shared) toast('Dosya indirildi. WhatsApp sohbetinde ataç (📎) ile ekleyip gönderin.' + fail);
            else toast(fail ? fail.trim() : o.w.name + (d && !o.back ? ' paylaşıldı ve arşive kaydedildi.' : ' paylaşıldı.'));
        }));

        el('stmtPrevMail').addEventListener('click', function () {
            var fm = el('stmtMailForm'); fm.hidden = !fm.hidden;
            if (!fm.hidden) el('stmtMailTo').focus();
        });
        el('stmtMailForm').addEventListener('submit', function (e) { e.preventDefault(); sendMail(); });
        return m;
    }

    var sendMail = once(async function (o, f) {
        var err = el('stmtMailErr'), b = el('stmtMailSend'), to = el('stmtMailTo').value.trim();
        err.textContent = '';
        if (!to) { err.textContent = 'E-posta adresini yazın.'; return; }
        b.disabled = true; b.textContent = 'Gönderiliyor…';
        try {
            var d = await post(o.w.mail, o, f, { to: to });
            if (d.ok) { toast(d.msg); if (cur === o) el('stmtMailForm').hidden = true; }
            else if (cur === o) err.textContent = d.msg; else toast(d.msg);
        } catch (e) { if (cur === o) err.textContent = 'E-posta gönderilemedi. Yeniden deneyin.'; else toast('E-posta gönderilemedi.'); }
        finally { b.disabled = false; b.textContent = 'Gönder'; }
    });

    function close() {
        var m = el('stmtPrev'); m.classList.remove('open');
        if (cur) Object.keys(cur.docs).forEach(function (k) { URL.revokeObjectURL(cur.docs[k].url); });
        clearPrint(); drawNo++;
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

    // PDF sayfalarını pdf.js ile sırayla çizer; each(tuval, sıra) false dönerse durur
    async function eachPage(blob, scale, each) {
        var lib = await import('/lib/pdfjs/pdf.min.mjs');
        lib.GlobalWorkerOptions.workerSrc = '/lib/pdfjs/pdf.worker.min.mjs';
        var d = await lib.getDocument({ data: new Uint8Array(await blob.arrayBuffer()) }).promise;
        try {
            for (var i = 1; i <= d.numPages; i++) {
                var pg = await d.getPage(i), v = pg.getViewport({ scale: scale(d.numPages) }), cv = document.createElement('canvas');
                cv.width = v.width; cv.height = v.height;
                await pg.render({ canvas: cv, canvasContext: cv.getContext('2d'), viewport: v }).promise;
                if (await each(cv, i) === false) break;
            }
        } finally { d.loadingTask.destroy(); }
    }
    // Telefonda PDF: tarayıcı çerçevede gösteremediği için sayfalar resim olarak çizilir
    async function drawPages(o) {
        var box = el('stmtPrevPages'), no = ++drawNo; box.textContent = 'Yükleniyor…';
        try {
            // büyütünce yazı net kalsın; çok sayfada telefonun belleği dolmasın
            await eachPage(o.docs.pdf.blob, function (n) { return n > 6 ? 2 : 3; }, function (cv, i) {
                if (no !== drawNo) return false;
                cv.style.cssText = 'display:block;width:100%;height:auto;';
                if (i === 1) box.textContent = '';
                box.appendChild(cv);
            });
        } catch (e) { if (no === drawNo) box.textContent = 'PDF burada gösterilemedi. Kaydet düğmesiyle indirip açabilirsiniz.'; }
    }
    // Tarayıcı PDF'i çerçevede gösterebiliyor mu? Telefon ve tablette hayır
    function phone() { return !navigator.pdfViewerEnabled || !!(window.matchMedia && matchMedia('(pointer: coarse)').matches); }

    // ---------------- Yazdırma: JPG açıkken de PDF yazdırılır ----------------
    function clearPrint() { ['printArea', 'stmtPrintFrame'].forEach(function (id) { var x = el(id); if (x && (id !== 'printArea' || x.classList.contains('stmt-print'))) x.remove(); }); }
    async function print(o) {
        clearPrint();
        var f = o.docs.pdf;
        if (f && !phone()) {
            var fr = document.createElement('iframe'); fr.id = 'stmtPrintFrame'; fr.title = o.w.name + ' yazdırma'; fr.tabIndex = -1; fr.setAttribute('aria-hidden', 'true');
            fr.style.cssText = 'position:fixed;left:-9999px;top:0;width:800px;height:600px;border:0;';
            // Tarayıcı PDF'i çerçevede açamazsa (ör. indirmeye ayarlıysa) onload hiç gelmeyebilir: 6 sn sonra yeni sekmede açılır
            var ready = await new Promise(function (ok) { fr.onload = function () { ok(true); }; setTimeout(ok, 6000); fr.src = f.url; document.body.appendChild(fr); });
            if (cur !== o) return;
            try { if (!ready) throw new Error('PDF açılmadı'); fr.contentWindow.focus(); fr.contentWindow.print(); }
            catch (e) { if (!window.open(f.url, '_blank')) note('Yazdırma penceresi açılamadı. Kaydet ile indirip dosyayı açın ve oradan yazdırın.', true); }
            return;
        }
        // Telefon (ve arşivdeki eski JPG): sayfalar resim olarak hazırlanır, sayfanın kendisi yazdırılır (mvc.css .stmt-print)
        var guide = 'Bu cihazda yazdırma açılamadı. ' + (o.portal ? 'Paylaş' : 'WhatsApp\'ta paylaş') + ' düğmesine basıp açılan listeden Yazdır\'ı seçin ya da Kaydet ile indirip dosyayı açın ve oradan yazdırın.';
        try {
            var area = document.createElement('div'); area.id = 'printArea'; area.className = 'stmt-print';
            var st = document.createElement('style'); st.textContent = '@page{margin:0}'; area.appendChild(st);
            var add = function (src, long) { var im = new Image(); im.alt = ''; if (long) im.className = 'long'; im.src = src; area.appendChild(im); return im.decode(); };
            if (f) await eachPage(f.blob, function (n) { return n > 6 ? 2 : 3; }, function (cv) { return add(cv.toDataURL('image/jpeg', 0.92)); });
            else await add(doc(o).url, true);
            if (cur !== o) return;
            document.body.appendChild(area);
            var opened = false, mark = function () { opened = true; };
            window.addEventListener('beforeprint', mark);
            try { window.print(); } finally { setTimeout(function () { window.removeEventListener('beforeprint', mark); if (!opened && cur === o) note(guide, true); }, 1200); }
        } catch (e) { if (cur === o) note(guide, true); }
    }

    function note(text, bad) { var h = el('stmtPrevHint'); h.textContent = text; h.classList.toggle('stmt-bad', !!bad); }
    function kindBtn(o) { el('stmtPrevKind').textContent = o.kind === 'pdf' ? 'JPG\'ye çevir' : 'PDF\'e dön'; }

    // Ekrana o anki türü (o.kind) koyar
    function paint(o) {
        var d = doc(o), pdf = o.kind === 'pdf', pages = pdf && phone(), img = el('stmtPrevImg');
        el('stmtPrevTitle').textContent = (o.back ? 'Arşivdeki Ekstre (' : o.w.title + ' (') + o.kind.toUpperCase() + ')';
        note((o.note ? o.note + ' ' : '') + (o.back ? d.name : o.portal ? '' : o.w === WORDS.collage ? 'Arşive eklenmez; Kaydet yalnız bu cihaza indirir.'
            : o.cust.id ? 'Kaydettiğinizde ya da gönderdiğinizde ekstre arşivine eklenir.' : 'Birden çok müşteri seçili olduğu için arşive eklenmez.'));
        kindBtn(o); zoom(); drawNo++;
        el('stmtPrevPages').textContent = '';
        img.style.display = pdf ? 'none' : 'block';
        el('stmtPrevZoom').style.display = pdf && !pages ? 'none' : 'block';
        el('stmtPrevPdf').style.display = pdf && !pages ? 'block' : 'none';
        if (!pdf) {
            // Dört sayfadan uzun resimde PDF önerilir (A4'ün boyu eninin 1,41 katıdır)
            img.onload = function () { if (cur === o && o.kind === 'jpg' && o.docs.pdf && img.naturalHeight > img.naturalWidth * 5.6) note('Uzun dönemlerde PDF daha rahat okunur. ' + el('stmtPrevHint').textContent); };
            img.src = d.url;
        }
        else if (pages) drawPages(o);
        // toolbar=0: görüntüleyicinin kendi indirme düğmesi gizlenir, oradan indirilen ekstre arşive girmezdi
        else el('stmtPrevPdf').src = d.url + '#toolbar=0&navpanes=0&view=FitH';
    }

    // o: { cust: { id, name, code, wa, email }, src (ekstrenin adresi), portal, kind, docs } · cust.id 0 ise (birden çok müşteri) arşiv ve mail yoktur
    // Arşivden açılırken src yoktur (dosya olduğu gibi gösterilir, çevrilmez), back: kapanınca listeye dönüş
    // w: metinler (WORDS), note: açıklamanın başına yazılan not, tag: başlığın yanındaki uyarı etiketi
    function show(o) {
        var m = modal();
        if (isOpen(m)) close();
        o.w = o.w || WORDS.stmt; cur = o;
        el('stmtPrevImg').alt = el('stmtPrevPdf').title = o.w.title;
        el('stmtPrevTag').hidden = !o.tag; el('stmtPrevTag').textContent = o.tag || '';
        el('stmtPrevShare').textContent = o.portal ? 'Paylaş' : 'WhatsApp\'ta paylaş';
        el('stmtPrevKind').hidden = !o.src && !(o.docs.pdf && o.docs.jpg);
        el('stmtPrevMail').hidden = !mails(o);
        el('stmtMailForm').hidden = true; el('stmtMailErr').textContent = ''; el('stmtMailTo').value = mails(o) ? o.cust.email || '' : '';
        m.classList.add('open');
        paint(o);
    }

    // Ekstreyi PDF olarak hazırlatıp önizlemede açar. x: { src, cust, portal, note }. Açılmadıysa nedenini döndürür (açıldıysa '')
    async function open(x, btn) {
        if (btn) btn.disabled = true;
        try {
            var r = await load(x.src, 'pdf');
            if (r.empty) return 'empty';
            var o = { src: x.src, cust: x.cust, portal: !!x.portal, note: x.note, kind: 'pdf', docs: {} };
            addDoc(o, 'pdf', r.blob); show(o);
            return '';
        } catch (e) { return e.say || 'Ekstre hazırlanamadı. Yeniden deneyin.'; }
        finally { if (btn) btn.disabled = false; }
    }

    // ---------------- Dönem seçme kartı ----------------
    // x: { url, cust, portal, keys: işaretli kayıtları veren işlev (yoksa "Seçili kayıtlar" seçeneği çıkmaz), where: işaretlenecek listenin adı,
    //      pick: listede seçim modunu açan işlev (yalnız telefondaki müşteri sayfası, mobile-pick.js; verilmezse "Seçilenleri ekstre yap" düğmesi hiç eklenmez) }
    var per = null;
    function perModal() {
        var m = el('stmtImgModal');
        if (m) return m;
        m = document.createElement('div'); m.className = 'confirm-modal'; m.id = 'stmtImgModal';
        var opt = function (v, t) { return '<label><input type="radio" name="stmtImgRange" value="' + v + '"> ' + t + '</label>'; };
        m.innerHTML = '<div class="confirm-card" role="dialog" aria-modal="true" aria-labelledby="stmtImgTitle" style="max-width:380px;">' +
            '<div class="pay-head"><h2 id="stmtImgTitle">Hesap Ekstresi</h2><button type="button" class="x-close" aria-label="Kapat">✕</button></div>' +
            '<p class="field-hint">Ekstreye hangi dönemin hareketleri yazılsın?</p><div class="stmt-opts">' +
            opt('7d', 'Son 7 gün') + opt('1', 'Son 1 ay') + opt('3', 'Son 3 ay') + opt('6', 'Son 6 ay') + opt('12', 'Son 12 ay') + opt('custom', 'Özel tarih aralığı') +
            '<div class="stmt-custom" id="stmtImgCustom"><input type="date" id="stmtImgFrom" aria-label="Başlangıç"> <span>–</span> <input type="date" id="stmtImgTo" aria-label="Bitiş"></div>' +
            opt('all', 'Tüm zamanlar') + opt('sel', 'Seçili kayıtlar (<span id="stmtImgSelCnt">0</span>)') + '</div>' +
            '<p class="pm-error" id="stmtImgWarn" role="alert"></p>' +
            '<div class="confirm-actions"><button type="button" class="btn secondary" id="stmtImgCancel">Vazgeç</button><button type="button" class="btn" id="stmtImgGo">Ekstreyi aç</button></div></div>';
        document.body.appendChild(m);
        var hide = function () { m.classList.remove('open'); };
        wireX(m, hide);
        el('stmtImgCancel').addEventListener('click', hide);
        m.addEventListener('click', function (e) { if (e.target === m) hide(); });
        document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && isOpen(m)) hide(); });
        m.addEventListener('change', function (e) { if (e.target.name === 'stmtImgRange') { el('stmtImgWarn').textContent = ''; pick(e.target.value); } });
        el('stmtImgGo').addEventListener('click', go);
        return m;
    }
    function pickBtn(m) {
        if (el('stmtImgPick')) return;
        var b = document.createElement('button');
        b.type = 'button'; b.id = 'stmtImgPick'; b.className = 'btn secondary'; b.textContent = 'Seçilenleri ekstre yap';
        b.style.cssText = 'width:100%;min-height:44px;margin:4px 0 0;';
        m.querySelector('.stmt-opts').insertAdjacentElement('afterend', b);
        b.addEventListener('click', function () { m.classList.remove('open'); per.pick(); });
    }
    function radio(v) { return el('stmtImgModal').querySelector('input[name="stmtImgRange"]' + (v ? '[value="' + v + '"]' : ':checked')); }
    function pick(v) { radio(v).checked = true; el('stmtImgCustom').classList.toggle('on', v === 'custom'); }
    function dialog(x) {
        var m = perModal(), n = x.keys ? x.keys().length : 0, now = radio();
        per = x;
        if (x.pick) pickBtn(m);
        radio('sel').parentNode.style.display = x.keys ? '' : 'none';
        el('stmtImgSelCnt').textContent = n;   // seçim yoksa (0) uyarı verir
        el('stmtImgWarn').textContent = '';
        pick(n ? 'sel' : now && now.value !== 'sel' ? now.value : x.portal ? 'all' : '1');
        m.classList.add('open');
    }
    async function go() {
        var x = per, warn = el('stmtImgWarn'), k = radio().value, q;
        warn.textContent = '';
        if (k === 'sel') {
            var keys = x.keys();
            if (!keys.length) { warn.textContent = 'Seçili kayıt yok. Önce ' + x.where() + ' listesinden kayıtları işaretleyin.'; return; }
            q = 'sel=' + encodeURIComponent(keys.join(','));
        } else if (k === 'custom') {
            var f = el('stmtImgFrom').value, t = el('stmtImgTo').value;
            if (!f) { warn.textContent = 'Başlangıç tarihini seçin.'; return; }
            q = 'from=' + f + (t ? '&to=' + t : '');   // ters yazılan tarihleri sunucu düzeltir
        } else if (k === 'all') q = 'all=true';
        else {
            var d = new Date(); if (k === '7d') d.setDate(d.getDate() - 7); else d.setMonth(d.getMonth() - parseInt(k, 10));
            q = 'from=' + d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate());
        }
        var no = await open({ src: x.url + '?' + q, cust: x.cust, portal: x.portal }, el('stmtImgGo'));
        if (!no) el('stmtImgModal').classList.remove('open');
        else warn.textContent = no !== 'empty' ? no : k === 'sel' ? 'Seçili kayıt yok.' : k === 'all' ? 'Henüz hesap hareketi yok.' : 'Seçilen dönemde işlem yok. Daha geniş bir dönem seçin.';
    }
    // Seçili kayıtlarla doğrudan açar (dönem sormaz). note: önizlemede yazılacak not (ör. eklenmeyen giderler)
    async function openSel(url, keys, cust, btn, note) {
        var no = await open({ src: url + '?sel=' + encodeURIComponent(keys.join(',')), cust: cust, note: note }, btn);
        if (no) toast(no === 'empty' ? 'Seçili kayıt yok.' : no);
    }
    // Hazır model kolajını açar (mobile-pick.js). x: { cust, pdf, jpg, raw: filigransız mı }
    function collage(x) {
        var o = { cust: x.cust, w: WORDS.collage, tag: x.raw ? 'Filigransız' : '', kind: 'pdf', docs: {} }, d = new Date();
        var name = ('Kolaj ' + x.cust.name).replace(/[<>:"\/\\|?*\x00-\x1f]/g, '_').trim() + ' ' + pad(d.getDate()) + '.' + pad(d.getMonth() + 1) + '.' + d.getFullYear();
        addDoc(o, 'pdf', x.pdf, name + '.pdf'); addDoc(o, 'jpg', x.jpg, name + '.jpg');
        show(o);
    }
    // Eski ekstre adresinden gelindiyse (?ekstre=1&from=..&to=..) ekstre hemen açılır; adres temizlenir ki yenileyince yeniden açılmasın
    async function auto(x) {
        var u = new URL(location.href), p = u.searchParams;
        if (p.get('ekstre') !== '1') return;
        var q = ['from', 'to'].filter(function (k) { return p.get(k); }).map(function (k) { return k + '=' + encodeURIComponent(p.get(k)); }).join('&');
        ['ekstre', 'from', 'to'].forEach(function (k) { p.delete(k); });
        history.replaceState(history.state, '', u);
        var no = await open({ src: x.url + (q ? '?' + q : ''), cust: x.cust, portal: x.portal });
        if (no) toast(no === 'empty' ? 'Seçilen dönemde işlem yok.' : no);
    }

    // ---------------- İşlemler → Ekstre Arşivi ----------------
    function archModal() {
        var m = el('stmtArch');
        if (m) return m;
        m = document.createElement('div'); m.className = 'confirm-modal'; m.id = 'stmtArch';
        m.innerHTML = '<div class="confirm-card" role="dialog" aria-modal="true" aria-labelledby="stmtArchTitle" style="max-width:560px;width:94vw;max-height:86vh;display:flex;flex-direction:column;gap:10px;">' +
            '<div class="pay-head"><h2 id="stmtArchTitle">Ekstre Arşivi</h2><button type="button" class="x-close" aria-label="Kapat">✕</button></div>' +
            '<p class="field-hint" style="margin:0;" id="stmtArchInfo" role="status"></p><div id="stmtArchList" class="stmt-arch"></div>' +
            '<div class="confirm-actions"><button class="btn secondary" id="stmtArchClose" type="button">Kapat</button></div></div>';
        document.body.appendChild(m);
        var hide = function () { m.classList.remove('open'); };
        wireX(m, hide);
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
            var kind = r.kind.toLowerCase(), o = { cust: cust, kind: kind, docs: {}, back: function () { openArchive(cust); } };
            addDoc(o, kind, blob, r.name, r.id); show(o);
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

    return { dialog: dialog, openSel: openSel, collage: collage, auto: auto, archive: openArchive, toast: toast };
})();
