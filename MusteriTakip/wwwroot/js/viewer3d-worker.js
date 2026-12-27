/* 3B önizleme — arka plan işçisi (Web Worker): sayfa donmadan dosyayı okur ve çizime hazırlar.
   Girdi : { buf: ArrayBuffer, obj: bool }
   Çıktı : { ok, pos, nor, idx, smp, hull, vox, rH, h, tris, size } ya da { ok:false }
   Model ortalanır, yarıçapı 1 olacak şekilde ölçeklenir. STL'de Z yukarıdır; OBJ olduğu gibi alınır (Y yukarı). */
'use strict';

self.onmessage = function (e) {
    var out;
    try { out = build(e.data.obj ? parseOBJ(new Uint8Array(e.data.buf)) : parseSTL(e.data.buf), !e.data.obj); }
    catch (err) { out = null; }
    if (!out) { self.postMessage({ ok: false }); return; }
    self.postMessage(out, [out.pos.buffer, out.nor.buffer, out.idx.buffer, out.smp.buffer, out.hull.buffer, out.vox.buffer]);
};

// ---------------- Büyüyen dizi ----------------
function Grow(T, n) { this.T = T; this.a = new T(n || 65536); this.n = 0; }
Grow.prototype.need = function (k) {
    if (this.n + k <= this.a.length) return;
    var b = new this.T(Math.max(this.a.length * 2, this.n + k)); b.set(this.a); this.a = b;
};
Grow.prototype.push3 = function (x, y, z) { this.need(3); var a = this.a, n = this.n; a[n] = x; a[n + 1] = y; a[n + 2] = z; this.n = n + 3; };
Grow.prototype.done = function () { return this.a.slice(0, this.n); };

// ---------------- Metinden sayı okuma (büyük dosyada metne çevirmeden, doğrudan baytlardan) ----------------
var P = 0;   // okuma konumu
function skipSp(b) { while (P < b.length && (b[P] === 32 || b[P] === 9)) P++; }
function num(b) {
    skipSp(b);
    var neg = false, c = b[P], m = 0, exp = 0, any = false;
    if (c === 45) { neg = true; P++; } else if (c === 43) P++;
    while ((c = b[P]) >= 48 && c <= 57) { m = m * 10 + c - 48; P++; any = true; }
    if (c === 46) { P++; while ((c = b[P]) >= 48 && c <= 57) { if (m < 1e15) { m = m * 10 + c - 48; exp--; } P++; any = true; } }
    if (!any) return NaN;
    if (c === 101 || c === 69) {
        P++; var en = false, x = 0; c = b[P];
        if (c === 45) { en = true; P++; } else if (c === 43) P++;
        while ((c = b[P]) >= 48 && c <= 57) { x = x * 10 + c - 48; P++; }
        exp += en ? -x : x;
    }
    if (exp) m = exp < 0 ? m / Math.pow(10, -exp) : m * Math.pow(10, exp);
    return neg ? -m : m;
}

// ---------------- STL ----------------
function parseSTL(buf) {
    var len = buf.byteLength; if (len < 15) return null;
    var dv = new DataView(buf), b = new Uint8Array(buf), n = len >= 84 ? dv.getUint32(80, true) : 0;
    if (len < 84 || 84 + n * 50 !== len) {
        var head = ''; for (var i = 0; i < Math.min(len, 1000); i++) head += String.fromCharCode(b[i]);
        if (/^\s*solid/i.test(head) && /facet/i.test(head)) return parseAscii(b);
        if (len < 134) return null;
        if (84 + n * 50 > len || n === 0) {                 // sayaç tutmuyor
            if ((len - 84) % 50) return null;               // yarım kalmış / bozuk dosya
            n = (len - 84) / 50;
        }
    }
    if (!n) return null;
    var pos = new Float32Array(n * 9), o = 84, k = 0;
    for (var t = 0; t < n; t++) { o += 12; for (var j = 0; j < 9; j++) { pos[k++] = dv.getFloat32(o, true); o += 4; } o += 2; }
    return pos;
}
function parseAscii(b) {
    var g = new Grow(Float32Array, Math.max(9216, b.length >> 4)), L = b.length;
    P = 0;
    while (P < L) {
        // "vertex" sözcüğünü bul (v e r t e x)
        if ((b[P] | 32) === 118 && (b[P + 1] | 32) === 101 && (b[P + 2] | 32) === 114 && (b[P + 5] | 32) === 120 && b[P + 6] <= 32) {
            P += 6; g.push3(num(b), num(b), num(b));
        } else P++;
    }
    return g.n && g.n % 9 === 0 ? g.done() : null;          // üçgen yarım kaldıysa dosya eksiktir
}

// ---------------- OBJ ----------------
function parseOBJ(b) {
    var v = new Grow(Float32Array), out = new Grow(Float32Array), L = b.length, f = [];
    function pt(i) { i *= 3; if (i < 0 || i + 2 >= v.n) { out.push3(NaN, NaN, NaN); return; } out.push3(v.a[i], v.a[i + 1], v.a[i + 2]); }
    P = 0;
    while (P < L) {
        while (P < L && b[P] <= 32) P++;
        var c = b[P], d = b[P + 1];
        if (c === 118 && (d === 32 || d === 9)) { P += 2; v.push3(num(b), num(b), num(b)); }
        else if (c === 102 && (d === 32 || d === 9)) {
            P += 2; f.length = 0;
            for (;;) {
                skipSp(b); if (P >= L || b[P] === 10 || b[P] === 13) break;
                var i = num(b); if (i !== i) break;
                f.push(i < 0 ? v.n / 3 + i : i - 1);
                while (P < L && b[P] > 32) P++;             // "/doku/normal" bölümü atlanır
            }
            for (var k = 1; k + 1 < f.length; k++) { pt(f[0]); pt(f[k]); pt(f[k + 1]); }
        }
        while (P < L && b[P] !== 10) P++;
    }
    return out.n ? out.done() : null;
}

// ---------------- Çizime hazırlama ----------------
function build(src, zUp) {
    if (!src || src.length < 9) return null;
    var T = src.length / 9, i, j, c, o;

    // Bozuk (sayı olmayan / akıl dışı) ve alanı sıfır üçgenleri at
    var keep = 0, bad = 0, fn = new Float32Array(T * 3);
    for (i = 0; i < T; i++) {
        o = i * 9; var good = true;
        for (j = 0; j < 9; j++) if (!(Math.abs(src[o + j]) < 1e9)) { good = false; break; }
        if (!good) { bad++; continue; }
        var ux = src[o + 3] - src[o], uy = src[o + 4] - src[o + 1], uz = src[o + 5] - src[o + 2];
        var vx = src[o + 6] - src[o], vy = src[o + 7] - src[o + 1], vz = src[o + 8] - src[o + 2];
        var x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx, l = Math.sqrt(x * x + y * y + z * z);
        if (!(l > 0)) continue;
        if (keep !== i) for (j = 0; j < 9; j++) src[keep * 9 + j] = src[o + j];
        fn[keep * 3] = x / l; fn[keep * 3 + 1] = y / l; fn[keep * 3 + 2] = z / l; keep++;
    }
    if (!keep || bad > T * 0.01) return null;
    var N = keep, C = N * 3;

    // Ölçüler (dosyanın kendi birimi ve eksenleriyle)
    var mn = [Infinity, Infinity, Infinity], mx = [-Infinity, -Infinity, -Infinity];
    for (i = 0; i < C; i++) for (j = 0; j < 3; j++) { var q0 = src[i * 3 + j]; if (q0 < mn[j]) mn[j] = q0; if (q0 > mx[j]) mx[j] = q0; }
    var size = [mx[0] - mn[0], mx[1] - mn[1], mx[2] - mn[2]], ext = Math.max(size[0], size[1], size[2]);
    if (!(ext > 0)) return null;
    var cx = (mn[0] + mx[0]) / 2, cy = (mn[1] + mx[1]) / 2, cz = (mn[2] + mx[2]) / 2;

    // Aynı noktaları birleştir (karma tablo)
    var tab = 1; while (tab < C * 1.5) tab *= 2;
    var hash = new Int32Array(tab), mask = tab - 1, vid = new Int32Array(C), first = new Int32Array(C), V = 0, qs = 1e6 / ext;
    var qx = new Int32Array(C), qy = new Int32Array(C), qz = new Int32Array(C);
    for (c = 0; c < C; c++) {
        var a = qx[c] = Math.round((src[c * 3] - mn[0]) * qs), b = qy[c] = Math.round((src[c * 3 + 1] - mn[1]) * qs), d = qz[c] = Math.round((src[c * 3 + 2] - mn[2]) * qs);
        var h = Math.imul(a, 73856093) ^ Math.imul(b, 19349663) ^ Math.imul(d, 83492791); h = (h ^ (h >>> 15)) & mask;
        for (;;) {
            var s = hash[h];
            if (!s) { hash[h] = V + 1; first[V] = c; vid[c] = V++; break; }
            var fc = first[s - 1];
            if (qx[fc] === a && qy[fc] === b && qz[fc] === d) { vid[c] = s - 1; break; }
            h = (h + 1) & mask;
        }
    }
    qx = qy = qz = hash = null;
    var start = new Int32Array(V + 1), list = new Int32Array(C);
    for (c = 0; c < C; c++) start[vid[c] + 1]++;
    for (i = 0; i < V; i++) start[i + 1] += start[i];
    var at = start.slice(0, V);
    for (c = 0; c < C; c++) list[at[vid[c]]++] = c;

    // Köşe açısı ağırlığı (ince uzun üçgenler yüzeyi dalgalı göstermesin)
    var ang = new Float32Array(C);
    for (i = 0; i < N; i++) for (j = 0; j < 3; j++) {
        var p0 = (i * 3 + j) * 3, p1 = (i * 3 + (j + 1) % 3) * 3, p2 = (i * 3 + (j + 2) % 3) * 3;
        var ax = src[p1] - src[p0], ay = src[p1 + 1] - src[p0 + 1], az = src[p1 + 2] - src[p0 + 2];
        var bx = src[p2] - src[p0], by = src[p2 + 1] - src[p0 + 1], bz = src[p2 + 2] - src[p0 + 2];
        var dn = Math.sqrt((ax * ax + ay * ay + az * az) * (bx * bx + by * by + bz * bz));
        ang[i * 3 + j] = dn > 0 ? Math.acos(Math.max(-1, Math.min(1, (ax * bx + ay * by + az * bz) / dn))) + 1e-4 : 1e-4;
    }

    // Yarıçap ve eksen dönüşümü
    var r2 = 0;
    for (i = 0; i < V; i++) { o = first[i] * 3; var rx = src[o] - cx, ry = src[o + 1] - cy, rz = src[o + 2] - cz, rr = rx * rx + ry * ry + rz * rz; if (rr > r2) r2 = rr; }
    var k = 1 / Math.sqrt(r2);

    // Yumuşak gölgeleme: aynı noktadaki yüzlerden arası 40°'den küçük olanların normalleri ortalanır; keskin kenar keskin kalır
    var COS = Math.cos(40 * Math.PI / 180), idx = new Uint32Array(C), pos = new Grow(Float32Array, V * 4), nor = new Grow(Float32Array, V * 4), M = 0;
    for (i = 0; i < V; i++) {
        var s0 = start[i], s1 = start[i + 1], m0 = M, flat = s1 - s0 > 600;
        o = first[i] * 3;
        var X = (src[o] - cx) * k, Y = (src[o + 1] - cy) * k, Z = (src[o + 2] - cz) * k;
        for (var g = s0; g < s1; g++) {
            c = list[g]; var f = ((c / 3) | 0) * 3, fx = fn[f], fy = fn[f + 1], fz = fn[f + 2], sx = fx, sy = fy, sz = fz;
            if (!flat) {
                sx = sy = sz = 0;
                for (var g2 = s0; g2 < s1; g2++) {
                    var c2 = list[g2], f2 = ((c2 / 3) | 0) * 3;
                    if (fx * fn[f2] + fy * fn[f2 + 1] + fz * fn[f2 + 2] >= COS) { var w = ang[c2]; sx += fn[f2] * w; sy += fn[f2 + 1] * w; sz += fn[f2 + 2] * w; }
                }
                var sl = Math.sqrt(sx * sx + sy * sy + sz * sz) || 1; sx /= sl; sy /= sl; sz /= sl;
            }
            if (zUp) { var tmp = sy; sy = sz; sz = -tmp; }
            var hit = -1;
            for (var u = m0; u < M; u++) if (nor.a[u * 3] * sx + nor.a[u * 3 + 1] * sy + nor.a[u * 3 + 2] * sz > 0.9998) { hit = u; break; }
            if (hit < 0) { hit = M++; if (zUp) pos.push3(X, Z, -Y); else pos.push3(X, Y, Z); nor.push3(sx, sy, sz); }
            idx[c] = hit;
        }
    }
    var ps = pos.done(), ni = new Int16Array(M * 4);
    for (i = 0; i < M; i++) for (j = 0; j < 3; j++) ni[i * 4 + j] = Math.round(nor.a[i * 3 + j] * 32767);

    // Dikey eksende dönerken kaplayacağı en geniş yarıçap ve yarı yükseklik (kadraj için)
    var rH = 0, hh = 0;
    for (i = 0; i < M; i++) { var px = ps[i * 3], py = Math.abs(ps[i * 3 + 1]), pz = ps[i * 3 + 2], ph = px * px + pz * pz; if (ph > rH) rH = ph; if (py > hh) hh = py; }

    // Yüzeyden alana göre eşit dağılmış örnek noktalar: yumuşak gölge ve yakınlaştırma derinliği bunlarla hesaplanır
    var S = 3000, smp = new Float32Array(S * 3), cum = new Float64Array(N), tot = 0;
    for (i = 0; i < N; i++) {
        var i0 = idx[i * 3] * 3, i1 = idx[i * 3 + 1] * 3, i2 = idx[i * 3 + 2] * 3;
        var e1x = ps[i1] - ps[i0], e1y = ps[i1 + 1] - ps[i0 + 1], e1z = ps[i1 + 2] - ps[i0 + 2], e2x = ps[i2] - ps[i0], e2y = ps[i2 + 1] - ps[i0 + 1], e2z = ps[i2 + 2] - ps[i0 + 2];
        var nx = e1y * e2z - e1z * e2y, ny = e1z * e2x - e1x * e2z, nz = e1x * e2y - e1y * e2x;
        tot += Math.sqrt(nx * nx + ny * ny + nz * nz); cum[i] = tot;
    }
    var seed = 12345; function rnd() { seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0; return seed / 4294967296; }
    for (i = 0, j = 0; i < S; i++) {
        var goal = (i + rnd()) / S * tot; while (j < N - 1 && cum[j] < goal) j++;
        var r1 = Math.sqrt(rnd()), r3 = rnd(), wa = 1 - r1, wb = r1 * (1 - r3), wc = r1 * r3;
        var a0 = idx[j * 3] * 3, a1 = idx[j * 3 + 1] * 3, a2 = idx[j * 3 + 2] * 3;
        for (c = 0; c < 3; c++) smp[i * 3 + c] = ps[a0 + c] * wa + ps[a1 + c] * wb + ps[a2 + c] * wc;
    }
    // Doluluk haritası (64³): girinti ve dip köşelerdeki yumuşak koyuluk bundan hesaplanır
    var G = 64, vox = new Uint8Array(G * G * G), gs = G / 2.2;
    for (i = 0; i < N; i++) {
        var v0 = idx[i * 3] * 3, v1 = idx[i * 3 + 1] * 3, v2 = idx[i * 3 + 2] * 3, me = 0;
        var o0 = [ps[v0], ps[v0 + 1], ps[v0 + 2]], d1 = [ps[v1] - o0[0], ps[v1 + 1] - o0[1], ps[v1 + 2] - o0[2]], d2 = [ps[v2] - o0[0], ps[v2 + 1] - o0[1], ps[v2 + 2] - o0[2]];
        me = Math.max(Math.hypot(d1[0], d1[1], d1[2]), Math.hypot(d2[0], d2[1], d2[2]), Math.hypot(d1[0] - d2[0], d1[1] - d2[1], d1[2] - d2[2]));
        var st = Math.min(200, Math.ceil(me * gs / 0.7));
        for (var ia = 0; ia <= st; ia++) for (var ib = 0; ib <= st - ia; ib++) {
            var fa = ia / st, fb = ib / st;
            vox[(((o0[2] + d1[2] * fa + d2[2] * fb + 1.1) * gs) | 0) * G * G + (((o0[1] + d1[1] * fa + d2[1] * fb + 1.1) * gs) | 0) * G + (((o0[0] + d1[0] * fa + d2[0] * fb + 1.1) * gs) | 0)] = 255;
        }
    }
    // Uç noktalar: model çevrilince en alt nokta (gölgenin yeri) bunlardan bulunur
    var H = 64, hull = new Float32Array(H * 3);
    for (i = 0; i < H; i++) {
        var yy = 1 - 2 * (i + 0.5) / H, rrr = Math.sqrt(1 - yy * yy), th = i * 2.399963, dx = Math.cos(th) * rrr, dz = Math.sin(th) * rrr, best = -9, bi = 0;
        for (j = 0; j < M; j++) { var dt = ps[j * 3] * dx + ps[j * 3 + 1] * yy + ps[j * 3 + 2] * dz; if (dt > best) { best = dt; bi = j; } }
        hull[i * 3] = ps[bi * 3]; hull[i * 3 + 1] = ps[bi * 3 + 1]; hull[i * 3 + 2] = ps[bi * 3 + 2];
    }
    return { ok: true, pos: ps, nor: ni, idx: idx, smp: smp, hull: hull, vox: vox, rH: Math.sqrt(rH), h: hh, tris: N, size: size };
}
