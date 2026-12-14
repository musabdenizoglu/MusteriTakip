/* 3B önizleme (STL ikili/ASCII ve OBJ) — bağımlılıksız WebGL.
   Yönetici 📎 kartı, müşteri portalı ve siparişe özel link sayfası ortak kullanır:
   Viewer3D.open({ url: 'dosya verisinin adresi', name: 'yuzuk.stl' })
   Kendi penceresini açar; açık başka pencerelerin üstünde durur, Esc / ✕ / boş alana tıklama yalnız bunu kapatır. */
(function () {
    'use strict';
    if (window.Viewer3D) return;

    function parseSTL(buf) {
        var dv = new DataView(buf), len = buf.byteLength, bin = true;
        if (len >= 84) {
            var n0 = dv.getUint32(80, true);
            if (84 + n0 * 50 !== len) {
                var head = new TextDecoder().decode(new Uint8Array(buf, 0, Math.min(len, 1000)));
                if (/^\s*solid/i.test(head) && /facet/i.test(head)) bin = false;
            }
        } else bin = false;
        if (bin) {
            var n = Math.min(dv.getUint32(80, true), Math.floor((len - 84) / 50));
            var pos = new Float32Array(n * 9), o = 84;
            for (var i = 0; i < n; i++) { o += 12; for (var k = 0; k < 9; k++) { pos[i * 9 + k] = dv.getFloat32(o, true); o += 4; } o += 2; }
            return pos;
        }
        var txt = new TextDecoder().decode(buf), re = /vertex\s+(\S+)\s+(\S+)\s+(\S+)/g, a = [], m;
        while ((m = re.exec(txt))) a.push(+m[1], +m[2], +m[3]);
        return new Float32Array(a.slice(0, a.length - a.length % 9));
    }

    function parseOBJ(buf) {
        var txt = new TextDecoder().decode(buf), v = [], out = [];
        txt.split(/\r?\n/).forEach(function (line) {
            var l = line.trim();
            if (l.indexOf('v ') === 0) { var p = l.split(/\s+/); v.push(+p[1], +p[2], +p[3]); }
            else if (l.indexOf('f ') === 0) {
                var nv = v.length / 3;
                var q = l.split(/\s+/).slice(1).map(function (s) { var i = parseInt(s, 10); return i < 0 ? nv + i : i - 1; });
                for (var k = 1; k + 1 < q.length; k++) [q[0], q[k], q[k + 1]].forEach(function (ix) { out.push(v[ix * 3] || 0, v[ix * 3 + 1] || 0, v[ix * 3 + 2] || 0); });
            }
        });
        return new Float32Array(out);
    }

    // Yumuşak gölgeleme: aynı noktayı paylaşan ve açısı 40°'den küçük yüzlerin normalleri ortalanır
    function buildNormals(pos) {
        var n = pos.length / 9, fn = new Float32Array(n * 3), nor = new Float32Array(pos.length), i, c;
        for (i = 0; i < n; i++) {
            var o = i * 9;
            var ux = pos[o + 3] - pos[o], uy = pos[o + 4] - pos[o + 1], uz = pos[o + 5] - pos[o + 2];
            var vx = pos[o + 6] - pos[o], vy = pos[o + 7] - pos[o + 1], vz = pos[o + 8] - pos[o + 2];
            var x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx, l = Math.hypot(x, y, z) || 1;
            fn[i * 3] = x / l; fn[i * 3 + 1] = y / l; fn[i * 3 + 2] = z / l;
        }
        if (n > 400000) { // çok büyük modelde düz gölgeleme (hız için)
            for (c = 0; c < n * 3; c++) { var f0 = Math.floor(c / 3); nor[c * 3] = fn[f0 * 3]; nor[c * 3 + 1] = fn[f0 * 3 + 1]; nor[c * 3 + 2] = fn[f0 * 3 + 2]; }
            return nor;
        }
        var mn = Infinity, mx = -Infinity;
        for (i = 0; i < pos.length; i++) { if (pos[i] < mn) mn = pos[i]; if (pos[i] > mx) mx = pos[i]; }
        var q = 1 / (((mx - mn) || 1) * 1e-6), groups = new Map();
        for (c = 0; c < n * 3; c++) {
            var key = Math.round(pos[c * 3] * q) + ',' + Math.round(pos[c * 3 + 1] * q) + ',' + Math.round(pos[c * 3 + 2] * q);
            var g = groups.get(key); if (!g) { g = []; groups.set(key, g); } g.push(c);
        }
        var COS = Math.cos(40 * Math.PI / 180);
        groups.forEach(function (g) {
            for (var a = 0; a < g.length; a++) {
                var f = Math.floor(g[a] / 3), ax = fn[f * 3], ay = fn[f * 3 + 1], az = fn[f * 3 + 2], sx = 0, sy = 0, sz = 0;
                for (var b = 0; b < g.length; b++) {
                    var h = Math.floor(g[b] / 3), bx = fn[h * 3], by = fn[h * 3 + 1], bz = fn[h * 3 + 2];
                    if (ax * bx + ay * by + az * bz >= COS) { sx += bx; sy += by; sz += bz; }
                }
                var ll = Math.hypot(sx, sy, sz) || 1, cc = g[a];
                nor[cc * 3] = sx / ll; nor[cc * 3 + 1] = sy / ll; nor[cc * 3 + 2] = sz / ll;
            }
        });
        return nor;
    }

    function mMul(a, b) { var o = new Float32Array(16); for (var i = 0; i < 4; i++) for (var j = 0; j < 4; j++) { var s = 0; for (var k = 0; k < 4; k++) s += a[k * 4 + j] * b[i * 4 + k]; o[i * 4 + j] = s; } return o; }
    function mT(x, y, z) { return new Float32Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, y, z, 1]); }
    function mS(s) { return new Float32Array([s, 0, 0, 0, 0, s, 0, 0, 0, 0, s, 0, 0, 0, 0, 1]); }
    function mRX(a) { var c = Math.cos(a), s = Math.sin(a); return new Float32Array([1, 0, 0, 0, 0, c, s, 0, 0, -s, c, 0, 0, 0, 0, 1]); }
    function mRY(a) { var c = Math.cos(a), s = Math.sin(a); return new Float32Array([c, 0, -s, 0, 0, 1, 0, 0, s, 0, c, 0, 0, 0, 0, 1]); }
    function mP(fov, asp, n, f) { var t = 1 / Math.tan(fov / 2); return new Float32Array([t / asp, 0, 0, 0, 0, t, 0, 0, 0, 0, (f + n) / (n - f), -1, 0, 0, 2 * f * n / (n - f), 0]); }

    var COLORS = [['Sarı altın', [0.93, 0.76, 0.40]], ['Beyaz altın / gümüş', [0.84, 0.86, 0.89]], ['Rose altın', [0.91, 0.64, 0.55]], ['Mum (döküm)', [0.36, 0.62, 0.86]]];
    function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }

    // Dosyayı ilerleme yüzdesiyle indirir
    async function fetchBuf(url, onPct) {
        var res = await fetch(url, { credentials: 'same-origin' });
        if (!res.ok) throw new Error(res.status === 404 ? 'yok' : 'hata');
        var total = +res.headers.get('Content-Length') || 0;
        if (!res.body || !total) return await res.arrayBuffer();
        var reader = res.body.getReader(), got = 0, out = new Uint8Array(total);
        for (;;) {
            var r = await reader.read(); if (r.done) break;
            if (got + r.value.length > out.length) { var bigger = new Uint8Array(Math.max(out.length * 2, got + r.value.length)); bigger.set(out); out = bigger; }
            out.set(r.value, got); got += r.value.length; onPct(Math.min(99, Math.round(got * 100 / total)));
        }
        return out.buffer.slice(0, got);
    }

    var cleanup = null;
    function close() { if (cleanup) { var c = cleanup; cleanup = null; c(); } }

    async function open(o) {
        close();
        var name = o.name || '';
        var m = document.createElement('div');
        m.className = 'confirm-modal open v3-modal';
        m.innerHTML = '<div class="confirm-card v3-card" role="dialog" aria-modal="true" aria-label="3B önizleme">'
            + '<div class="pay-head"><h2>3B önizleme — ' + esc(o.title || name) + '</h2><button type="button" class="x-close" data-v3-x aria-label="Kapat">✕</button></div>'
            + '<div class="v3-stage"><canvas></canvas><div class="v3-load">Model indiriliyor…</div></div>'
            + '<div class="v3-bar"><div class="v3-cols">' + COLORS.map(function (c, i) {
                return '<button type="button" data-c="' + i + '" class="' + (i ? '' : 'on') + '" title="' + c[0] + '" aria-label="' + c[0] + '" style="--c:rgb(' + c[1].map(function (x) { return Math.round(x * 255); }).join(',') + ')"></button>';
            }).join('') + '</div><span class="v3-info"></span><button type="button" class="btn secondary sm" data-v3-reset>Başa dön</button></div>'
            + '<p class="v3-hint">Döndürmek için sürükleyin, yakınlaştırmak için fare tekerleğini (telefonda iki parmağı) kullanın. Çift tıklama başa döner. Ölçüler modelin birimiyle (genelde mm) gösterilir.</p>'
            + '</div>';
        document.body.appendChild(m);
        var cv = m.querySelector('canvas'), load = m.querySelector('.v3-load'), info = m.querySelector('.v3-info');
        var dead = false, ro = null, gl = null;
        function onKey(e) { if (e.key === 'Escape') { e.preventDefault(); e.stopImmediatePropagation(); close(); } }
        window.addEventListener('keydown', onKey, true);
        var downBg = false;
        m.addEventListener('mousedown', function (e) { downBg = e.target === m; });
        m.addEventListener('click', function (e) {
            e.stopPropagation();   // alttaki pencere tıklamayı "boş alana tıklandı" sanmasın
            if (e.target.closest('[data-v3-x]') || (e.target === m && downBg)) close();
        });
        cleanup = function () {
            dead = true; window.removeEventListener('keydown', onKey, true);
            if (ro) ro.disconnect();
            if (gl) { var x = gl.getExtension('WEBGL_lose_context'); if (x) x.loseContext(); }
            m.classList.remove('open'); setTimeout(function () { m.remove(); }, 200);
        };

        var pos;
        try {
            var buf = await fetchBuf(o.url, function (p) { if (!dead) load.textContent = 'Model indiriliyor… %' + p; });
            if (dead) return;
            load.textContent = 'Model hazırlanıyor…';
            await new Promise(function (r) { setTimeout(r, 20); });
            pos = /\.obj$/i.test(name) ? parseOBJ(buf) : parseSTL(buf);
        } catch (e) {
            if (!dead) load.textContent = e && e.message === 'yok' ? 'Dosya bulunamadı.' : 'Bu dosya okunamadı. İndirip kendi programınızda açabilirsiniz.';
            return;
        }
        if (dead) return;
        if (!pos || pos.length < 9) { load.textContent = 'Bu dosya okunamadı. İndirip kendi programınızda açabilirsiniz.'; return; }
        var nor = buildNormals(pos);
        gl = cv.getContext('webgl', { antialias: true, preserveDrawingBuffer: true });
        if (!gl) { load.textContent = 'Tarayıcınız 3B önizlemeyi desteklemiyor.'; return; }

        function sh(t, src) { var s = gl.createShader(t); gl.shaderSource(s, src); gl.compileShader(s); return s; }
        var pr = gl.createProgram();
        gl.attachShader(pr, sh(gl.VERTEX_SHADER, 'attribute vec3 aP;attribute vec3 aN;uniform mat4 uMV;uniform mat4 uP;varying vec3 vN;varying vec3 vV;void main(){vec4 p=uMV*vec4(aP,1.0);vV=p.xyz;vN=mat3(uMV)*aN;gl_Position=uP*p;}'));
        gl.attachShader(pr, sh(gl.FRAGMENT_SHADER, 'precision mediump float;varying vec3 vN;varying vec3 vV;uniform vec3 uC;void main(){vec3 N=normalize(vN);vec3 V=normalize(-vV);if(dot(N,V)<0.0)N=-N;vec3 L1=normalize(vec3(0.5,0.8,0.6));vec3 L2=normalize(vec3(-0.7,-0.1,0.4));vec3 L3=normalize(vec3(0.1,0.4,-1.0));float d=max(dot(N,L1),0.0)*0.62+max(dot(N,L2),0.0)*0.3+max(dot(N,L3),0.0)*0.22;float s=pow(max(dot(N,normalize(L1+V)),0.0),48.0)*0.75+pow(max(dot(N,normalize(L2+V)),0.0),18.0)*0.2;float fr=pow(1.0-max(dot(N,V),0.0),3.0)*0.3;vec3 col=uC*(0.2+d)+mix(vec3(1.0),uC,0.45)*s+uC*fr;gl_FragColor=vec4(col,1.0);}'));
        gl.linkProgram(pr); gl.useProgram(pr);
        function vbuf(data, nm) { var b = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, b); gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW); var l = gl.getAttribLocation(pr, nm); gl.enableVertexAttribArray(l); gl.vertexAttribPointer(l, 3, gl.FLOAT, false, 0, 0); }
        vbuf(pos, 'aP'); vbuf(nor, 'aN');
        var uMV = gl.getUniformLocation(pr, 'uMV'), uP = gl.getUniformLocation(pr, 'uP'), uC = gl.getUniformLocation(pr, 'uC');

        var mn = [Infinity, Infinity, Infinity], mx = [-Infinity, -Infinity, -Infinity];
        for (var i = 0; i < pos.length; i += 3) for (var k = 0; k < 3; k++) { var v = pos[i + k]; if (v < mn[k]) mn[k] = v; if (v > mx[k]) mx[k] = v; }
        var ctr = [0, 1, 2].map(function (k) { return (mn[k] + mx[k]) / 2; });
        var rad = Math.hypot(mx[0] - mn[0], mx[1] - mn[1], mx[2] - mn[2]) / 2 || 1;
        function nf(x) { return x.toLocaleString('tr-TR', { maximumFractionDigits: 1 }); }
        info.textContent = (pos.length / 9).toLocaleString('tr-TR') + ' üçgen · ' + nf(mx[0] - mn[0]) + ' × ' + nf(mx[1] - mn[1]) + ' × ' + nf(mx[2] - mn[2]);

        var base = /\.obj$/i.test(name) ? mS(1) : mRX(-Math.PI / 2);   // STL'de genelde Z yukarı
        var yaw = 0.6, pitch = 0.35, dist = 2.9, col = COLORS[0][1], raf = 0;
        gl.enable(gl.DEPTH_TEST); gl.clearColor(0, 0, 0, 0);
        function draw() {
            raf = 0; if (dead) return;
            var dpr = window.devicePixelRatio || 1;
            var w = Math.max(1, Math.round(cv.clientWidth * dpr)), h = Math.max(1, Math.round(cv.clientHeight * dpr));
            if (cv.width !== w || cv.height !== h) { cv.width = w; cv.height = h; }
            gl.viewport(0, 0, w, h); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
            var mv = mMul(mS(1 / rad), mT(-ctr[0], -ctr[1], -ctr[2]));
            mv = mMul(base, mv); mv = mMul(mRY(yaw), mv); mv = mMul(mRX(pitch), mv); mv = mMul(mT(0, 0, -dist), mv);
            gl.uniformMatrix4fv(uMV, false, mv); gl.uniformMatrix4fv(uP, false, mP(0.62, w / h, 0.05, 50)); gl.uniform3fv(uC, col);
            gl.drawArrays(gl.TRIANGLES, 0, pos.length / 3);
        }
        function ask() { if (!raf) raf = requestAnimationFrame(draw); }
        var ptrs = new Map(), pinch = 0;
        cv.addEventListener('pointerdown', function (e) { cv.setPointerCapture(e.pointerId); ptrs.set(e.pointerId, { x: e.clientX, y: e.clientY }); pinch = 0; });
        cv.addEventListener('pointermove', function (e) {
            var p = ptrs.get(e.pointerId); if (!p) return;
            if (ptrs.size === 1) { yaw += (e.clientX - p.x) * 0.01; pitch = Math.max(-1.55, Math.min(1.55, pitch + (e.clientY - p.y) * 0.01)); }
            p.x = e.clientX; p.y = e.clientY;
            if (ptrs.size === 2) {
                var vals = Array.from(ptrs.values()), d = Math.hypot(vals[0].x - vals[1].x, vals[0].y - vals[1].y);
                if (pinch) dist = Math.max(1.1, Math.min(12, dist * pinch / d)); pinch = d;
            }
            ask();
        });
        function up(e) { ptrs.delete(e.pointerId); pinch = 0; }
        cv.addEventListener('pointerup', up); cv.addEventListener('pointercancel', up);
        cv.addEventListener('wheel', function (e) { e.preventDefault(); dist = Math.max(1.1, Math.min(12, dist * Math.exp(e.deltaY * 0.0012))); ask(); }, { passive: false });
        function reset() { yaw = 0.6; pitch = 0.35; dist = 2.9; ask(); }
        cv.addEventListener('dblclick', reset);
        m.querySelector('[data-v3-reset]').addEventListener('click', reset);
        m.querySelectorAll('.v3-cols button').forEach(function (b) {
            b.addEventListener('click', function () {
                m.querySelectorAll('.v3-cols button').forEach(function (x) { x.classList.toggle('on', x === b); });
                col = COLORS[+b.dataset.c][1]; ask();
            });
        });
        ro = new ResizeObserver(ask); ro.observe(cv);
        load.remove(); draw();
    }

    window.Viewer3D = { open: open, close: close };

    // Her sayfada ortak: data-v3="adres" data-name="ad" işaretli düğmeler önizlemeyi açar (portal ve özel link sayfası)
    document.addEventListener('click', function (e) {
        var b = e.target.closest && e.target.closest('[data-v3]'); if (!b) return;
        e.preventDefault();
        open({ url: b.getAttribute('data-v3'), name: b.getAttribute('data-name') || '' });
    });
})();
