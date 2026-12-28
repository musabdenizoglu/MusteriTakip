/* 3B önizleme — sahne: metal, stüdyo ışığı, gölge ve hareket (Three.js).
   Yalnız önizleme açılınca viewer3d.js tarafından yüklenir. Kamera ve ışık sabittir, model elde çevrilir gibi döner:
   ışık hep iyi yerden gelir, gölge hep altta kalır, model ters çevrilince görüntüyü kapatmaz. */
import * as T from '../lib/three/three-0.188.0.min.js';

// Metaller: renk, metal oranı, pürüzlülük, ortam ışığı
const METALS = [
    { c: '#F9D998', m: 1, r: 0.09, e: 1.0 },     // Sarı altın
    { c: '#EDECEB', m: 1, r: 0.085, e: 0.9 },   // Beyaz altın / gümüş
    { c: '#F4CBB8', m: 1, r: 0.09, e: 1.0 },     // Rose altın
    { c: '#7FA9CF', m: 0, r: 0.66, e: 0.92 }    // Mum (döküm)
];
const FOV = 28, TAN = Math.tan(FOV * Math.PI / 360), Z_MIN = 0.75, Z_MAX = 16, IDLE = 4000, YAW0 = -0.62;
const X = new T.Vector3(1, 0, 0), Y = new T.Vector3(0, 1, 0);
const clamp = (v, a, b) => Math.min(b, Math.max(a, v)), ease = t => 1 - Math.pow(1 - t, 3), inOut = t => t < .5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2;

// ---------------- Stüdyo: geniş, kenarları yumuşak ışık yüzeyleri (dosya değil, kodla) ----------------
const STUDIO = `
varying vec3 vD;
float box(vec3 d, vec3 c, vec2 h, float s){
  c = normalize(c); vec3 t = normalize(cross(abs(c.y) > .95 ? vec3(0.,0.,1.) : vec3(0.,1.,0.), c)), b = cross(c, t);
  float f = dot(d, c); if (f <= 0.) return 0.;
  vec2 p = abs(vec2(dot(d, t), dot(d, b)) / f);
  return smoothstep(h.x + s, h.x - s, p.x) * smoothstep(h.y + s, h.y - s, p.y);
}
void main(){
  vec3 d = normalize(vD);
  float up = smoothstep(-.9, .9, d.y);
  vec3 c = mix(vec3(.285,.27,.25), vec3(.5,.495,.495), up);
  c += vec3(1.,.985,.96) * 1.7 * box(d, vec3(.1,1.,.35), vec2(.95,.6), .22);
  c += vec3(1.,.98,.95) * (1.45 + .75 * d.y) * box(d, vec3(-1.,.35,.55), vec2(.36,.95), .1);
  c += vec3(.95,.975,1.) * (1.1 + .6 * d.y) * box(d, vec3(1.,.25,.4), vec2(.24,.9), .09);
  c += vec3(1.) * 1.1 * box(d, vec3(.15,.4,-1.), vec2(1.1,.3), .16);
  c += vec3(1.,.98,.95) * .34 * box(d, vec3(.2,.15,1.), vec2(.55,.4), .3);
  c *= 1. - .5 * box(d, vec3(-.35,-.05,1.), vec2(.12,1.2), .1);
  c *= 1. - .45 * box(d, vec3(.62,-.1,1.), vec2(.1,1.2), .1);
  gl_FragColor = vec4(c, 1.);
}`;
function studio(renderer) {
    const sc = new T.Scene(), g = new T.SphereGeometry(5, 48, 32);
    const m = new T.ShaderMaterial({ side: T.BackSide, toneMapped: false, fragmentShader: STUDIO, vertexShader: 'varying vec3 vD;void main(){vD=position;gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.);}' });
    sc.add(new T.Mesh(g, m));
    const p = new T.PMREMGenerator(renderer), rt = p.fromScene(sc, 0.006, 0.1, 20, { size: 512 });
    p.dispose(); g.dispose(); m.dispose();
    return rt;
}

// ---------------- Parçaların birbirine gölgesi ----------------
// Model açılırken bir kez hesaplanır: her noktanın hangi yönlere açık olduğu 96 yönden bakılarak bulunur ve dokuya yazılır
// (a = açıklık, rgb = açık yönlerin ortalaması). Çizimde yansıma yönü kapalıysa stüdyo yerine metalin kendi koyu tonu görünür.
const BW = 2048, BN = 96, BD = 1024;
function addOcclusion(mat, tex) {
    mat.onBeforeCompile = s => {
        s.uniforms.tOcc = { value: tex };
        s.vertexShader = s.vertexShader.replace('#include <common>', '#include <common>\nprecision highp sampler2D; uniform sampler2D tOcc; varying vec4 vOc; varying vec3 vON, vOV;')
            .replace('#include <project_vertex>', `#include <project_vertex>
                vOc = texelFetch(tOcc, ivec2(gl_VertexID % ${BW}, gl_VertexID / ${BW}), 0); vON = normal;
                vOV = (cameraPosition - (modelMatrix * vec4(position, 1.)).xyz) * mat3(modelMatrix);`);
        s.fragmentShader = s.fragmentShader.replace('#include <common>', '#include <common>\nvarying vec4 vOc; varying vec3 vON, vOV;')
            .replace('#include <aomap_fragment>', `
            vec3 oN = normalize(vON), oV = normalize(vOV); float back = step(dot(oN, oV), 0.); oN *= 1. - 2. * back;
            float aD = mix(clamp(vOc.a, 0., 1.), .6, back);
            float aS = mix(clamp(vOc.a + 2.4 * dot(vOc.rgb - vOc.a * oN * .5, reflect(-oV, oN)), 0., 1.), .6, back);
            aS = smoothstep(-.05, .95, aS);
            reflectedLight.indirectDiffuse *= mix(vec3(.3), vec3(1.), aD);
            reflectedLight.indirectSpecular *= mix(diffuseColor.rgb * vec3(.58, .58, .62), vec3(1.), aS * mix(.75, 1., aD));`);
    };
}
function occlusion(renderer, geo) {
    const n = geo.attributes.position.count, h = Math.ceil(n / BW);
    const opt = { type: T.HalfFloatType, minFilter: T.NearestFilter, magFilter: T.NearestFilter };
    const rt = new T.WebGLRenderTarget(BW, h, { ...opt, depthBuffer: false }), dep = new T.WebGLRenderTarget(BD, BD, opt);
    const dm = new T.ShaderMaterial({ side: T.DoubleSide, toneMapped: false, vertexShader: 'varying float vZ; void main(){ gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.); vZ = gl_Position.z; }', fragmentShader: 'varying float vZ; void main(){ gl_FragColor = vec4(vZ, 0., 0., 1.); }' });
    const vm = new T.ShaderMaterial({
        depthTest: false, depthWrite: false, transparent: true, toneMapped: false, blending: T.CustomBlending, blendEquation: T.AddEquation, blendSrc: T.OneFactor, blendDst: T.OneFactor,
        uniforms: { tD: { value: dep.texture }, uM: { value: null }, uL: { value: new T.Vector3() } },
        vertexShader: `precision highp sampler2D; uniform sampler2D tD; uniform mat4 uM; uniform vec3 uL; varying vec4 vC;
            void main(){ vec2 t = (vec2(float(gl_VertexID % ${BW}), float(gl_VertexID / ${BW})) + .5) / vec2(${BW}., ${h}.);
              gl_Position = vec4(t * 2. - 1., 0., 1.); gl_PointSize = 1.; vC = vec4(0.);
              vec3 N = normalize(normal); if (dot(N, uL) > 0.) { vec3 p = (uM * vec4(position + N * .012, 1.)).xyz; vec2 u = p.xy * .5 + .5; float e = 1. / ${BD}., v = 0.;
                for (int i = 0; i < 4; i++) v += step(p.z - .008, texture2D(tD, u + vec2(i % 2 == 0 ? -e : e, i < 2 ? -e : e)).r);
                vC = vec4(uL, 1.) * v * .25 * ${(2 / BN).toFixed(6)}; } }`,
        fragmentShader: 'varying vec4 vC; void main(){ gl_FragColor = vC; }'
    });
    const ds = new T.Scene(), me = new T.Mesh(geo, dm), pg = new T.BufferGeometry(), vs = new T.Scene(), oc = new T.OrthographicCamera(-1.03, 1.03, 1.03, -1.03, 0, 4);
    pg.setAttribute('position', geo.attributes.position); pg.setAttribute('normal', geo.attributes.normal);
    const pt = new T.Points(pg, vm); me.frustumCulled = pt.frustumCulled = false; ds.add(me); vs.add(pt);
    const M = oc.projectionMatrix.clone(), L = vm.uniforms.uL.value; vm.uniforms.uM.value = M;
    let k = 0;
    return {
        rt, done: () => k >= BN,
        step(m) {
            const ac = renderer.autoClear, col = renderer.getClearColor(new T.Color()), al = renderer.getClearAlpha(); renderer.autoClear = false;
            if (!k) { renderer.setRenderTarget(rt); renderer.setClearColor(0, 0); renderer.clear(); }
            for (; m-- && k < BN; k++) {
                // Yönler karşılıklı çiftlerdir: her nokta için yarısı hep yüzeyin üst tarafında kalır
                const i = k >> 1, y = 1 - (i + 0.5) / (BN / 2), r = Math.sqrt(1 - y * y), a = i * 2.399963, g = k & 1 ? -1 : 1;
                L.set(Math.cos(a) * r * g, y * g, Math.sin(a) * r * g);
                oc.position.copy(L).multiplyScalar(2); oc.up.set(0, Math.abs(L.y) > 0.9 ? 0 : 1, Math.abs(L.y) > 0.9 ? 1 : 0); oc.lookAt(0, 0, 0); oc.updateMatrixWorld();
                M.multiplyMatrices(oc.projectionMatrix, oc.matrixWorldInverse);
                renderer.setRenderTarget(dep); renderer.setClearColor(0xffffff, 1); renderer.clear(); renderer.render(ds, oc);
                renderer.setRenderTarget(rt); renderer.render(vs, oc);
            }
            renderer.setRenderTarget(null); renderer.setClearColor(col, al); renderer.autoClear = ac;
        },
        end() { dep.dispose(); dm.dispose(); vm.dispose(); pg.dispose(); }
    };
}

export function create(o) {
    const cv = o.canvas, reduce = !!o.reduce;
    const renderer = new T.WebGLRenderer({ canvas: cv, antialias: true, alpha: true, powerPreference: 'high-performance' });
    renderer.setClearColor(0, 0);
    renderer.toneMapping = T.NeutralToneMapping;
    renderer.toneMappingExposure = 1;
    const scene = new T.Scene(), cam = new T.PerspectiveCamera(FOV, 1, 0.1, 30), group = new T.Group();
    let env = studio(renderer); scene.environment = env.texture; scene.add(group);

    // ---------------- Durum ----------------
    let mesh = null, geo = null, mat = null, occ = null, smp = null, hull = null, prof = [];
    let W = 1, H = 1, ins = { t: 0, r: 0, b: 0, l: 0 }, cxp = 0, cyp = 0, dist = 5, pitch = 0.3;
    const q = new T.Quaternion(), q0 = new T.Quaternion(), off = new T.Vector3();       // modelin duruşu ve ekran merkezine göre yeri
    let zoom = 1, zGoal = 1, zAt = null;                                               // yakınlaştırma (hedefe yumuşakça gider)
    const spin = new T.Vector2();                                                      // bırakınca süren dönüş (rad/sn)
    let auto = 0, autoAt = 0, anim = null, intro = 0, tint = null, metal = 0;
    let raf = 0, timer = 0, lostT = 0, last = 0, dead = false, hidden = document.hidden, lost = false, shadowDirty = true;
    const camR = new T.Vector3(), camU = new T.Vector3(), camF = new T.Vector3();      // kameranın sağ / üst / bakan yönü
    const tq = new T.Quaternion(), tv = new T.Vector3(), piv = new T.Vector3();

    // ---------------- Gölge: örnek noktalar tepeden bulanık lekeler olarak küçük bir dokuya çizilir ----------------
    const SR = 144, SE = 1.9;
    const shRT = new T.WebGLRenderTarget(SR, SR, { type: T.HalfFloatType, depthBuffer: false, minFilter: T.LinearFilter, magFilter: T.LinearFilter });
    const shScene = new T.Scene(), shCam = new T.OrthographicCamera(-1, 1, 1, -1, 0, 1);
    const shPM = new T.ShaderMaterial({
        depthTest: false, depthWrite: false, transparent: true, toneMapped: false, blending: T.CustomBlending, blendEquation: T.AddEquation, blendSrc: T.OneFactor, blendDst: T.OneFactor,
        uniforms: { uR: { value: group.matrix.clone() }, uF: { value: -1 } },
        vertexShader: `uniform mat4 uR; uniform float uF; varying float vW;
            void main(){ vec3 p = mat3(uR) * position; float h = max(p.y - uF, 0.); float s = .13 + .2 * h;
              gl_Position = vec4(p.x / ${SE}, p.z / ${SE}, 0., 1.); gl_PointSize = s * 2. / ${SE} * ${SR}.; vW = (1. + 7. * exp(-h * 8.)) / (s * s) / (1. + 3. * h); }`,
        fragmentShader: 'varying float vW; void main(){ vec2 c = gl_PointCoord * 2. - 1.; float r = dot(c, c); if (r > 1.) discard; float g = 1. - r; gl_FragColor = vec4(g * g * vW * .001); }'
    });
    let shPts = null;
    const shMat = new T.ShaderMaterial({
        transparent: true, depthWrite: false, toneMapped: false, premultipliedAlpha: true, blending: T.CustomBlending, blendSrc: T.OneFactor, blendDst: T.OneMinusSrcAlphaFactor,
        uniforms: { tS: { value: shRT.texture }, uC: { value: new T.Color() }, uA: { value: 0 } },
        vertexShader: 'varying vec2 vU; void main(){ vU = uv; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.); }',
        fragmentShader: `uniform sampler2D tS; uniform vec3 uC; uniform float uA; varying vec2 vU;
            void main(){ float d = texture2D(tS, vU).r; float r = length(vU * 2. - 1.); float a = uA * (1. - exp(-d * .42)) * smoothstep(1., .55, r); gl_FragColor = vec4(uC * a, a); }`
    });
    const shPlane = new T.Mesh(new T.PlaneGeometry(SE * 2, SE * 2), shMat);
    shPlane.rotation.x = -Math.PI / 2; shPlane.scale.y = -1; shMat.side = T.DoubleSide; shPlane.visible = false; scene.add(shPlane);
    let shA = 0.5;
    function setDark(d) { shMat.uniforms.uC.value.set(d ? '#000000' : '#3A3A3E').convertLinearToSRGB(); shA = d ? 0.72 : 0.5; kick(); }

    function floorY() {
        let m = 9; const r = tv;
        for (let i = 0; i < hull.length; i += 3) { r.set(hull[i], hull[i + 1], hull[i + 2]).applyQuaternion(q); if (r.y < m) m = r.y; }
        return m - 0.035;
    }

    // ---------------- Kadraj ----------------
    function layout() {
        const c = Math.cos(pitch), s = Math.sin(pitch);
        camF.set(0, -s, -c); camR.copy(X); camU.set(0, c, -s);
        const aw = Math.max(60, W - ins.l - ins.r), ah = Math.max(60, H - ins.t - ins.b);
        cxp = ins.l + aw / 2; cyp = ins.t + ah / 2;
        // Dikey eksende dönerken kapladığı alanın tamamı boş alana sığsın
        const tH = TAN * aw / H * 0.95, tV = TAN * ah / H * 0.95; let d = 0;
        for (const [r, y] of prof) for (let i = 0; i < 24; i++) {
            const a = i / 12 * Math.PI, x = Math.cos(a) * r, z = Math.sin(a) * r;
            const vy = y * c - z * s, vz = y * s + z * c;
            d = Math.max(d, Math.abs(x) / tH + vz, Math.abs(vy) / tV + vz);
        }
        dist = Math.max(d, 1.3);
        cam.aspect = W / H; cam.near = Math.max(0.05, dist - 2.4); cam.far = dist + 4;
        cam.position.set(0, s * dist, c * dist); cam.quaternion.setFromAxisAngle(X, -pitch);
        cam.setViewOffset(W, H, W / 2 - cxp, H / 2 - cyp, W, H);
    }

    // Ekrandaki noktanın altındaki yüzeyin derinliği (kameraya doğru +); boşluksa model merkezi
    function depthAt(px, py) {
        let best = -9; const rr = Math.pow(Math.min(W, H) * 0.045, 2), v = tv;
        for (let i = 0; i < smp.length; i += 3) {
            v.set(smp[i], smp[i + 1], smp[i + 2]).applyQuaternion(q).add(off);
            const d = -v.dot(camF), k = H * zoom / (2 * TAN * (dist - d));
            const sx = cxp + v.dot(camR) * k - px, sy = cyp - v.dot(camU) * k - py;
            if (sx * sx + sy * sy < rr && d > best) best = d;
        }
        return best > -9 ? best : -off.dot(camF);
    }
    const perPx = d => 2 * TAN * (dist - d) / (H * zoom);
    const pan = (dx, dy, d) => { const k = perPx(d); off.addScaledVector(camR, dx * k).addScaledVector(camU, -dy * k); };

    // Model ekrandan kaybolmasın: uzaklaştıkça merkeze döner, yakındayken kenarlarına kadar gezilebilir
    function bound() {
        const lim = 0.3 + 0.7 * clamp((zoom - 1) / 1.5, 0, 1), l = off.length();
        if (l > lim) off.multiplyScalar(lim / l);
    }
    // Yakınlaştırma: gösterilen nokta yerinde kalır
    function zoomTo(z, px, py, d) {
        z = clamp(z, Z_MIN, Z_MAX);
        const k = 1 / z - 1 / zoom, w = 2 * TAN * (dist - d) / H;
        off.addScaledVector(camR, (px - cxp) * w * k).addScaledVector(camU, -(py - cyp) * w * k);
        zoom = z; bound();
    }

    // Dönüş merkezi: genel görünümde modelin ortası, yakındayken ekranın ortasındaki ayrıntı
    let pivK = 0;
    function setPivot() {
        pivK = clamp((zoom - 1.15) / 0.8, 0, 1);
        if (pivK > 0) piv.copy(camF).multiplyScalar(-depthAt(cxp, cyp));
    }
    function rotate(axis, a) {
        tq.setFromAxisAngle(axis, a); q.premultiply(tq).normalize();
        if (pivK > 0) { tv.copy(off).sub(piv).applyQuaternion(tq).add(piv); off.lerp(tv, pivK); bound(); }
        shadowDirty = true;
    }

    // ---------------- Çizim ----------------
    // Çözünürlük: zorlanınca hareket sırasında düşürülür, durunca tam kaliteye döner
    const LV = [1, 0.8, 0.62, 0.5]; let lv = 0, cap = LV.length - 1, applied = 0, dts = [], base = 0, goodN = 0;
    const dprMax = () => Math.min(window.devicePixelRatio || 1, 2);
    function applyRes(full) {
        const p = dprMax() * (full ? 1 : LV[lv]);
        if (p !== applied) { applied = p; renderer.setPixelRatio(p); renderer.setSize(W, H, false); }
    }
    function measure(dt) {
        if (dt > 1000) { dts.length = 0; return; }
        dts.push(dt); const n = dts.length;
        if (n < 24 && (n < 6 || dts.reduce((a, b) => a + b, 0) < 600)) return;      // çok yavaşsa 24 kare beklenmez
        const med = dts.sort((a, b) => a - b)[n >> 1]; dts.length = 0;
        if (med > 19.5 && lv < cap) { if (!lv) base = med; lv++; goodN = 0; }
        else if (med > 19.5 && lv && lv === cap && med > base * 0.85) { lv = 0; cap = 0; }   // çözünürlükle ilgisi yok (ör. pil tasarrufunda 30 kare sınırı)
        else if (med < 17.5 && lv && ++goodN > 25) { lv--; goodN = -50; }                     // uzun süre rahatsa bir basamak geri aç
    }
    function draw(full) {
        if (dead || lost || !mesh) return;
        applyRes(full);
        const it = intro < 1 ? ease(intro) : 1;
        cam.zoom = zoom; cam.updateProjectionMatrix();
        group.quaternion.copy(q); group.position.copy(off);
        if (intro < 1) { group.quaternion.premultiply(tq.setFromAxisAngle(Y, (1 - it) * -0.8)); shadowDirty = true; }
        group.scale.setScalar(0.92 + 0.08 * it);
        group.updateMatrixWorld();
        const fy = floorY();
        if (shadowDirty) {
            shadowDirty = false;
            shPM.uniforms.uR.value.makeRotationFromQuaternion(group.quaternion); shPM.uniforms.uF.value = fy;
            renderer.setRenderTarget(shRT); renderer.clear(); renderer.render(shScene, shCam); renderer.setRenderTarget(null);
        }
        shPlane.position.set(off.x, off.y + fy, off.z); shMat.uniforms.uA.value = shA * it; shPlane.visible = true;
        renderer.render(scene, cam);
    }

    // Durunca: aynı görüntü 16 kez piksel altı kaymalarla çizilip ortalanır; kenarlar ve ince parıltılar pürüzsüzleşir
    const SN = 16; let sup = null, supK = SN;
    const qScene = new T.Scene(), qCam = new T.OrthographicCamera(-1, 1, 1, -1, 0, 1), QV = 'void main(){ gl_Position = vec4(position.xy, 0., 1.); }';
    const addM = new T.ShaderMaterial({ depthTest: false, depthWrite: false, transparent: true, toneMapped: false, blending: T.CustomBlending, blendEquation: T.AddEquation, blendSrc: T.OneFactor, blendDst: T.OneFactor,
        uniforms: { t: { value: null } }, vertexShader: QV, fragmentShader: `uniform sampler2D t; void main(){ gl_FragColor = texelFetch(t, ivec2(gl_FragCoord.xy), 0) * ${(1 / SN).toFixed(6)}; }` });
    const outM = new T.ShaderMaterial({ depthTest: false, depthWrite: false, toneMapped: false, blending: T.NoBlending,
        uniforms: { t: { value: null }, k: { value: 1 } }, vertexShader: QV, fragmentShader: 'uniform sampler2D t; uniform float k; void main(){ gl_FragColor = texelFetch(t, ivec2(gl_FragCoord.xy), 0) * k; }' });
    const quad = new T.Mesh(new T.PlaneGeometry(2, 2), addM); quad.frustumCulled = false; qScene.add(quad);
    function refine() {
        const w = cv.width, h = cv.height;
        if (!sup || sup.w !== w || sup.h !== h) {
            if (sup) { sup.t.dispose(); sup.rt.dispose(); }
            sup = { w, h, t: new T.FramebufferTexture(w, h), rt: new T.WebGLRenderTarget(w, h, { type: T.HalfFloatType, depthBuffer: false, minFilter: T.NearestFilter, magFilter: T.NearestFilter }) };
            addM.uniforms.t.value = sup.t; outM.uniforms.t.value = sup.rt.texture;
        }
        const jx = (supK * 0.754877) % 1 - 0.5, jy = (supK * 0.569840) % 1 - 0.5;
        cam.setViewOffset(W, H, W / 2 - cxp + jx / applied, H / 2 - cyp + jy / applied, W, H);
        renderer.render(scene, cam); renderer.copyFramebufferToTexture(sup.t);
        cam.setViewOffset(W, H, W / 2 - cxp, H / 2 - cyp, W, H);
        renderer.setRenderTarget(sup.rt); if (!supK) renderer.clear();
        const ac = renderer.autoClear; renderer.autoClear = false; quad.material = addM; renderer.render(qScene, qCam); renderer.autoClear = ac;
        renderer.setRenderTarget(null); supK++; outM.uniforms.k.value = SN / supK; quad.material = outM; renderer.render(qScene, qCam);
    }
    function refineLoop() { raf = 0; if (dead || lost || hidden || !mesh) return; refine(); if (supK < SN) raf = requestAnimationFrame(refineLoop); }

    function frame(now) {
        raf = 0; if (dead || lost || hidden || !mesh) return;
        const raw = last ? now - last : 16, dt = Math.min(raw, 50) / 1000; if (last) measure(raw); last = now;
        let live = false;
        if (intro < 1) { intro = Math.min(1, intro + dt / (reduce ? 0.15 : 1.15)); live = true; }
        if (anim) {
            anim.t = Math.min(1, anim.t + dt / anim.d); const k = inOut(anim.t);
            q.slerpQuaternions(anim.q, q0, k); off.copy(anim.o).multiplyScalar(1 - k); zoom = zGoal = Math.exp(Math.log(anim.z) * (1 - k));
            shadowDirty = true; if (anim.t >= 1) anim = null; live = true;
        }
        if (zAt && zoom !== zGoal) {
            let z = Math.exp(Math.log(zoom) + Math.log(zGoal / zoom) * (1 - Math.exp(-dt * (reduce ? 40 : 13))));
            if (Math.abs(z / zGoal - 1) < 0.0008) z = zGoal;
            zoomTo(z, zAt.x, zAt.y, zAt.d); live = true;
        }
        if (!ptrs.size && spin.lengthSq() > 0.0004) {
            rotate(camU, spin.x * dt); rotate(camR, spin.y * dt); spin.multiplyScalar(Math.exp(-dt * (reduce ? 14 : 3.4))); live = true;
        } else if (!ptrs.size) spin.set(0, 0);
        if (!reduce) {
            const on = !ptrs.size && !anim && now >= autoAt;
            if (on && !auto) setPivot();
            auto = on ? Math.min(1, auto + dt / 1.8) : 0;
            if (on) { rotate(Y, inOut(auto) * 0.3 / Math.pow(Math.max(1, zoom), 0.7) * dt); live = true; }
        }
        if (tint) {
            tint.t = Math.min(1, tint.t + dt / (reduce ? 0.12 : 0.55)); const k = inOut(tint.t), a = tint.a, b = tint.b;
            mat.color.lerpColors(a.c, b.c, k); mat.metalness = a.m + (b.m - a.m) * k; mat.roughness = a.r + (b.r - a.r) * k; mat.envMapIntensity = a.e + (b.e - a.e) * k;
            if (tint.t >= 1) tint = null; live = true;
        }
        if (ptrs.size && moved) { live = true; moved = false; }
        draw(!live && !ptrs.size);
        if (live) raf = requestAnimationFrame(frame);
        else {
            last = 0; dts.length = 0; if (!ptrs.size) { supK = 0; raf = requestAnimationFrame(refineLoop); }
            if (!reduce && !ptrs.size) { clearTimeout(timer); timer = setTimeout(kick, Math.max(0, autoAt - performance.now()) + 5); } }
    }
    function kick() { if (raf && supK < SN) { cancelAnimationFrame(raf); raf = 0; } supK = SN; if (!raf && !dead && !hidden && mesh) raf = requestAnimationFrame(frame); }
    function touch() { autoAt = performance.now() + IDLE; auto = 0; anim = null; }

    // ---------------- Fare / dokunma ----------------
    const ptrs = new Map(); let mode = '', moved = false, pinch = null, tap = null, down = null, vel = [], on = new AbortController();
    const loc = e => { const r = cv.getBoundingClientRect(); return { x: e.clientX - r.left, y: e.clientY - r.top }; };
    const two = () => { const [a, b] = [...ptrs.values()]; return { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2, d: Math.max(20, Math.hypot(a.x - b.x, a.y - b.y)) }; };
    function L(el, t, f, opt) { el.addEventListener(t, f, Object.assign({ signal: on.signal }, opt)); }
    L(cv, 'pointerdown', e => {
        if (!mesh || (e.pointerType === 'mouse' && e.button > 2) || ptrs.size >= 2) return;
        try { cv.setPointerCapture(e.pointerId); } catch (x) { }
        const p = loc(e); touch(); intro = 1; spin.set(0, 0); zGoal = zoom; zAt = null; vel = [];
        ptrs.set(e.pointerId, p);
        if (ptrs.size === 1) {
            mode = e.pointerType === 'mouse' && e.button ? 'pan' : 'rot'; setPivot();
            down = { x: p.x, y: p.y, t: e.timeStamp, far: false, d: mode === 'pan' ? depthAt(p.x, p.y) : 0 };
        } else { mode = 'two'; pinch = two(); pinch.dep = depthAt(pinch.x, pinch.y); down = tap = null; }
        cv.classList.add('v3-hold'); if (o.onTouch) o.onTouch(); kick();
    });
    L(cv, 'pointermove', e => {
        const p = ptrs.get(e.pointerId); if (!p) return;
        const n = loc(e), dx = n.x - p.x, dy = n.y - p.y; if (!dx && !dy) return;
        p.x = n.x; p.y = n.y; autoAt = performance.now() + IDLE;
        if (down && Math.hypot(n.x - down.x, n.y - down.y) > 8) down.far = true;
        if (mode === 'rot') {
            const k = Math.PI * 1.15 / Math.min(W, H, 900) / Math.pow(Math.max(1, zoom), 0.75);
            rotate(camU, dx * k); rotate(camR, dy * k);
            vel.push({ t: e.timeStamp, x: dx * k, y: dy * k }); if (vel.length > 12) vel.shift();
        } else if (mode === 'pan') { pan(dx, dy, down.d); bound(); }
        else if (mode === 'two' && ptrs.size === 2) {
            const c = two(); pan(c.x - pinch.x, c.y - pinch.y, pinch.dep);
            zoomTo(zoom * c.d / pinch.d, c.x, c.y, pinch.dep); zGoal = zoom; c.dep = pinch.dep; pinch = c;
        }
        moved = true; kick();
    });
    const up = e => {
        const p = ptrs.get(e.pointerId); if (!p) return;
        ptrs.delete(e.pointerId); autoAt = performance.now() + IDLE;
        if (ptrs.size) { mode = 'rot'; vel = []; setPivot(); return; }       // iki parmaktan biri kalktı: kalan parmak döndürür
        cv.classList.remove('v3-hold');
        if (e.type === 'pointerup' && mode === 'rot') {
            const v = vel.filter(s => e.timeStamp - s.t < 90);
            if (v.length > 1) { const T0 = Math.max(16, e.timeStamp - v[0].t) / 1000; spin.set(v.reduce((s, a) => s + a.x, 0) / T0, v.reduce((s, a) => s + a.y, 0) / T0).clampLength(0, 9); }
            if (down && !down.far && e.timeStamp - down.t < 300) {
                spin.set(0, 0);
                if (tap && e.timeStamp - tap.t < 380 && Math.hypot(p.x - tap.x, p.y - tap.y) < 32) { tap = null; reset(); }
                else tap = { x: p.x, y: p.y, t: e.timeStamp };
            } else tap = null;
        }
        down = null; kick();
    };
    L(cv, 'pointerup', up); L(cv, 'pointercancel', up);
    L(cv, 'contextmenu', e => e.preventDefault());
    L(cv, 'wheel', e => {
        e.preventDefault(); if (!mesh || ptrs.size) return;
        touch(); intro = 1; spin.set(0, 0); if (o.onTouch) o.onTouch(true);
        const p = loc(e), u = e.deltaMode === 1 ? 32 : e.deltaMode === 2 ? 300 : 1, dy = clamp(e.deltaY * u, -240, 240) * (e.ctrlKey ? 4 : 1);
        if (!zAt || Math.hypot(zAt.x - p.x, zAt.y - p.y) > 3) zAt = { x: p.x, y: p.y, d: depthAt(p.x, p.y) };
        zGoal = clamp(zGoal * Math.exp(-dy * 0.0017), Z_MIN, Z_MAX); kick();
    }, { passive: false });

    function reset() {
        if (!mesh) return;
        touch(); spin.set(0, 0); intro = 1; zAt = null;
        anim = { t: 0, d: reduce ? 0.15 : 0.85, q: q.clone(), o: off.clone(), z: zoom }; kick();
    }
    // Klavye: oklar döndürür, + / − yakınlaştırır, 0 / Home ilk görünüm
    function key(k) {
        if (!mesh) return false;
        const a = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[k];
        if (a) { touch(); setPivot(); if (reduce) { rotate(camU, a[0] * 0.2); rotate(camR, a[1] * 0.2); } else spin.set(clamp(spin.x + a[0] * 0.9, -2.5, 2.5), clamp(spin.y + a[1] * 0.9, -2.5, 2.5)); }
        else if (k === '+' || k === '=' || k === '-') { touch(); zAt = { x: cxp, y: cyp, d: depthAt(cxp, cyp) }; zGoal = clamp(zGoal * (k === '-' ? 0.75 : 1.33), Z_MIN, Z_MAX); }
        else if (k === '0' || k === 'Home') reset();
        else return false;
        kick(); return true;
    }

    L(document, 'visibilitychange', () => { hidden = document.hidden; if (hidden) { cancelAnimationFrame(raf); raf = 0; clearTimeout(timer); } else { last = 0; kick(); } });
    // Tarayıcı ekran kartı bağlamını geri alırsa beklenir; geri gelmezse kullanıcıya söylenir
    L(cv, 'webglcontextlost', e => { e.preventDefault(); lost = true; clearTimeout(lostT); lostT = setTimeout(() => { if (!dead && lost && o.onLost) o.onLost(); }, 6000); });
    L(cv, 'webglcontextrestored', () => { clearTimeout(lostT); env = studio(renderer); scene.environment = env.texture; lost = false; shadowDirty = true;
        if (mat) { const oc = occlusion(renderer, geo), old = occ; oc.step(BN); oc.end(); occ = oc.rt; addOcclusion(mat, occ.texture); mat.needsUpdate = true; if (old) old.dispose(); }
        kick(); });

    const val = i => ({ c: new T.Color(METALS[i].c), m: METALS[i].m, r: METALS[i].r, e: METALS[i].e });
    function setMetal(i) {
        metal = i; if (!mat) return;
        tint = { t: 0, a: { c: mat.color.clone(), m: mat.metalness, r: mat.roughness, e: mat.envMapIntensity }, b: val(i) }; kick();
    }

    return {
        reset, key, setMetal, setDark,
        resize(w, h, insets) {
            if (dead || !(w > 0 && h > 0)) return;
            W = w; H = h; ins = insets; applied = 0; layout(); if (mesh) { draw(true); kick(); }
        },
        async setModel(d) {
            geo = new T.BufferGeometry();
            geo.setAttribute('position', new T.BufferAttribute(d.pos, 3));
            geo.setAttribute('normal', new T.BufferAttribute(d.nor, 4, true));
            geo.setIndex(new T.BufferAttribute(d.idx, 1));
            const v = val(metal);
            mat = new T.MeshPhysicalMaterial({ color: v.c, metalness: v.m, roughness: v.r, envMapIntensity: v.e, side: T.DoubleSide });
            // Sayfa donmasın diye birkaç kareye bölünür
            const oc = occlusion(renderer, geo); occ = oc.rt;
            while (!oc.done()) { oc.step(8); await new Promise(ok => setTimeout(ok, 0)); if (dead) { oc.end(); occ && occ.dispose(); return; } if (lost) break; }
            oc.end(); addOcclusion(mat, occ.texture);
            const me = new T.Mesh(geo, mat); me.frustumCulled = false; group.add(me);
            smp = d.smp; hull = d.hull;
            prof = []; for (let i = 0; i < hull.length; i += 3) prof.push([Math.hypot(hull[i], hull[i + 2]), hull[i + 1]]);
            const sg = new T.BufferGeometry(); sg.setAttribute('position', new T.BufferAttribute(smp, 3));
            shPts = new T.Points(sg, shPM); shPts.frustumCulled = false; shScene.add(shPts);
            // Yatık duran ince modele (kolye ucu, plaka) biraz daha yukarıdan bakılır
            pitch = 0.3 + 0.55 * clamp((0.45 - d.h / d.rH) / 0.35, 0, 1);
            q0.setFromAxisAngle(Y, YAW0); q.copy(q0); layout();
            // Bağlam bu sırada kaybolursa derleme beklemesi hiç bitmez: en çok 4 sn beklenir
            await Promise.race([renderer.compileAsync(scene, cam), new Promise(ok => setTimeout(ok, 4000))]);
            if (dead) return;
            mesh = me; autoAt = 0; intro = 0; last = 0; draw(true); kick();
        },
        dispose() {
            if (dead) return; dead = true;
            cancelAnimationFrame(raf); clearTimeout(timer); clearTimeout(lostT); on.abort(); ptrs.clear();
            [geo, mat, occ, sup && sup.t, sup && sup.rt, addM, outM, quad.geometry, shPts && shPts.geometry, shPM, shMat, shPlane.geometry, shRT, env].forEach(x => x && x.dispose());
            scene.environment = null; scene.clear(); group.clear(); shScene.clear();
            renderer.dispose(); renderer.forceContextLoss();
            mesh = geo = mat = occ = smp = hull = shPts = null;
        }
    };
}
