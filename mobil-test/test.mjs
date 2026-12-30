// Müşteri Takip — mobil görünüm testi (yalnız inceleme; kopya veritabanına karşı çalışır)
import { chromium, webkit, devices } from 'playwright';
import fs from 'node:fs';
import path from 'node:path';

const BASE = 'http://localhost:5180';
const OUT = 'D:/Müşteri Takip/docs/mobil-test';
const ADMIN = { user: 'mobiltest', pass: 'admin123' };
const PORTAL = { user: 'portaltest', pass: 'admin123' };
const RICH_CUST = 1004; // en çok kaydı olan müşteri (kopya DB)
fs.mkdirSync(OUT, { recursive: true });

const DEVICES = [
  { key: 'iphone13', name: 'iPhone 13', bt: webkit },
  { key: 'pixel7', name: 'Pixel 7', bt: chromium },
];
const only = process.argv[2];
const results = [];

// ---------------- sayfa içi ölçümler ----------------
const AUDIT_FN = (scope) => {
  const vw = innerWidth, vh = innerHeight, de = document.documentElement;
  const root = scope ? document.querySelector(scope) : document.body;
  const sel = el => { let s = el.tagName.toLowerCase(); if (el.id) s += '#' + el.id; const c = [...el.classList].slice(0, 3).join('.'); if (c) s += '.' + c; return s; };
  const pth = el => { const p = []; let e = el; for (let i = 0; i < 3 && e && e !== document.body; i++) { p.unshift(sel(e)); e = e.parentElement; } return p.join(' > '); };
  const vis = el => { const r = el.getBoundingClientRect(); if (r.width < 1 || r.height < 1) return false; for (let e = el; e; e = e.parentElement) { const cs = getComputedStyle(e); if (cs.display === 'none' || cs.visibility === 'hidden' || cs.opacity === '0') return false; } return true; };
  const inClosedModal = el => { const m = el.closest('.confirm-modal, .img-modal, .lock-screen, .note-pop, [hidden]'); return m && !(m.classList.contains('open')); };
  const inOpenModal = el => !!el.closest('.confirm-modal.open, .img-modal.open');
  const txt = el => (el.innerText || el.value || el.getAttribute('aria-label') || el.title || '').trim().replace(/\s+/g, ' ').slice(0, 40);
  const res = { vw, vh, scrollW: de.scrollWidth, bodyScrollW: document.body.scrollWidth, docH: de.scrollHeight, overflowX: de.scrollWidth > vw };

  // Ekrandan sağa taşan öğeler (en dıştakiler)
  const over = [];
  root.querySelectorAll('*').forEach(el => {
    if (!vis(el) || inClosedModal(el)) return;
    if (!scope && inOpenModal(el)) return;
    const cs = getComputedStyle(el); if (cs.position === 'fixed') return;
    const r = el.getBoundingClientRect();
    if (r.right <= vw + 1) return;
    for (let p = el.parentElement; p && p !== document.body; p = p.parentElement) {
      const pcs = getComputedStyle(p);
      if (/(hidden|auto|scroll|clip)/.test(pcs.overflowX) && p.getBoundingClientRect().right <= vw + 1) return; // kapsayıcı kesiyor/kaydırıyor
    }
    const pr = el.parentElement && el.parentElement.getBoundingClientRect();
    if (pr && pr.right > vw + 1 && el.parentElement !== document.body && el.parentElement !== root) return; // ebeveyni zaten taşıyor
    over.push({ el: pth(el), right: Math.round(r.right), width: Math.round(r.width), text: txt(el) });
  });
  res.overflowEls = over.slice(0, 15);

  // Yatay kaydırmalı kapsayıcılar (tablolar vb.)
  res.hScrollBoxes = [...root.querySelectorAll('*')].filter(el => { if (!vis(el) || inClosedModal(el)) return false; const cs = getComputedStyle(el); return /(auto|scroll)/.test(cs.overflowX) && el.scrollWidth > el.clientWidth + 2; })
    .slice(0, 10).map(el => ({ el: pth(el), scrollW: el.scrollWidth, clientW: el.clientWidth }));

  // Küçük dokunma alanları
  const tap = [];
  root.querySelectorAll('a[href], button, [role=button], [role=tab], input:not([type=hidden]), select, textarea, summary, [data-href], [onclick]').forEach(el => {
    if (!vis(el) || inClosedModal(el)) return;
    if (!scope && inOpenModal(el)) return;
    if (el.matches('input[type=checkbox], input[type=radio]') && el.closest('label')) { /* label ile birlikte ölç */ el = el.closest('label'); }
    const r = el.getBoundingClientRect();
    if (el.matches('.mb-card')) return; // kart bütünü büyük
    if (r.width < 44 || r.height < 44) tap.push({ el: pth(el), w: Math.round(r.width), h: Math.round(r.height), text: txt(el), inline: getComputedStyle(el).display === 'inline' });
  });
  // aynı seçiciyi grupla
  const g = {};
  tap.forEach(t => { const k = t.el.replace(/#[\w-]+/g, ''); (g[k] = g[k] || { el: t.el, n: 0, w: t.w, h: t.h, text: t.text, inline: t.inline }).n++; });
  res.smallTaps = Object.values(g).sort((a, b) => Math.min(a.w, a.h) - Math.min(b.w, b.h));

  // 16px'ten küçük giriş alanları
  res.smallInputs = [...root.querySelectorAll('input:not([type=hidden]):not([type=checkbox]):not([type=radio]):not([type=file]):not([type=range]):not([type=color]):not([type=submit]):not([type=button]), select, textarea')]
    .filter(el => vis(el) && !inClosedModal(el) && (scope || !inOpenModal(el)))
    .map(el => ({ el: pth(el), font: getComputedStyle(el).fontSize, type: el.type || el.tagName.toLowerCase(), ph: (el.placeholder || el.name || el.id || '').slice(0, 30) }))
    .filter(x => parseFloat(x.font) < 16);

  // Kesilen metinler (overflow hidden, üç nokta yok)
  res.clipped = [...root.querySelectorAll('*')].filter(el => {
    if (!vis(el) || inClosedModal(el) || el.children.length > 0 || !(el.textContent || '').trim()) return false;
    const cs = getComputedStyle(el);
    return /(hidden|clip)/.test(cs.overflowX) && cs.textOverflow !== 'ellipsis' && el.scrollWidth > el.clientWidth + 2;
  }).slice(0, 10).map(el => ({ el: pth(el), text: txt(el), scrollW: el.scrollWidth, clientW: el.clientWidth }));
  // Üç noktayla kısaltılan metinler (bilgi amaçlı)
  res.ellipsis = [...root.querySelectorAll('*')].filter(el => { if (!vis(el) || inClosedModal(el)) return false; const cs = getComputedStyle(el); return cs.textOverflow === 'ellipsis' && el.scrollWidth > el.clientWidth + 2; }).length;
  return res;
};

// Sabit (fixed/sticky) öğelerin altında kalan dokunulabilir öğeler — sayfanın en üstünde ve en altında
const COVER_FN = (where) => {
  const vh = innerHeight, out = [];
  if (document.querySelector('.confirm-modal.open, .img-modal.open')) return out;
  const sel = el => { let s = el.tagName.toLowerCase(); if (el.id) s += '#' + el.id; const c = [...el.classList].slice(0, 2).join('.'); if (c) s += '.' + c; return s; };
  document.querySelectorAll('a[href], button, input:not([type=hidden]), select, textarea, summary, .mv-switch').forEach(el => {
    if (el.closest('.confirm-modal:not(.open), [hidden], .img-modal:not(.open), .lock-screen, .note-pop')) return;
    const r = el.getBoundingClientRect(); if (r.width < 1 || r.height < 1 || r.top < 0 || r.bottom > vh) return;
    const cx = r.left + r.width / 2, cy = r.top + r.height / 2;
    if (cx < 0 || cx > innerWidth) return;
    const top = document.elementFromPoint(cx, cy);
    if (!top || el.contains(top) || top.contains(el)) return;
    let f = top; while (f && f !== document.body) { const p = getComputedStyle(f).position; if (p === 'fixed' || p === 'sticky') break; f = f.parentElement; }
    if (!f || f === document.body) return;
    const fr = f.getBoundingClientRect();
    // sayfa başında yalnız üstteki, sayfa sonunda yalnız alttaki sabit öğe gerçek örtmedir (ortadakiler kaydırılarak açılır)
    if (where === 'top' && fr.top > vh / 2) return;
    if (where === 'bottom' && fr.bottom < vh / 2) return;
    // kapalı açılır bölümlerin (yüksekliği 0'a kesilmiş) içindekiler sayılmaz
    for (let p = el.parentElement; p && p !== document.body; p = p.parentElement) { const cs = getComputedStyle(p); if (/(hidden|clip)/.test(cs.overflowY)) { const pr = p.getBoundingClientRect(); if (cy < pr.top || cy > pr.bottom) return; } }
    if (f && f !== document.body) out.push({ el: sel(el), text: (el.innerText || el.getAttribute('aria-label') || '').trim().slice(0, 30), coveredBy: sel(f) });
  });
  return out;
};

// Açık pencere ölçümü
const MODAL_FN = () => {
  const vw = innerWidth, vh = innerHeight;
  const ms = [...document.querySelectorAll('.confirm-modal.open, .img-modal.open')];
  const m = ms[ms.length - 1]; if (!m) return null;
  const card = m.querySelector('.confirm-card, .modal-inner') || m;
  const r = card.getBoundingClientRect();
  const box = el => { if (!el) return null; const b = el.getBoundingClientRect(); return { top: Math.round(b.top), bottom: Math.round(b.bottom), left: Math.round(b.left), right: Math.round(b.right), w: Math.round(b.width), h: Math.round(b.height) }; };
  const x = m.querySelector('.x-close, [data-close], .modal-close, #rdX');
  const inView = b => b && b.top >= 0 && b.left >= 0 && b.bottom <= vh && b.right <= vw;
  const hit = el => { if (!el) return null; const b = el.getBoundingClientRect(); const t = document.elementFromPoint(b.left + b.width / 2, b.top + b.height / 2); return !!t && (el === t || el.contains(t) || t.contains(el)); };
  const cs = getComputedStyle(card), ms_ = getComputedStyle(m);
  return {
    id: m.id || [...m.classList].join('.'), vw, vh,
    card: box(card), cardScrollH: card.scrollHeight, cardClientH: card.clientHeight, cardOverflowY: cs.overflowY, modalOverflowY: ms_.overflowY, modalScrollH: m.scrollHeight, modalClientH: m.clientHeight,
    cardWiderThanScreen: r.width > vw + 1 || r.left < -1 || r.right > vw + 1,
    close: box(x), closeInView: inView(box(x)), closeClickable: hit(x),
  };
};

// Gönder düğmesine ulaşılabiliyor mu (kaydırınca görünür ve üstü kapalı değil mi)
async function submitReach(page) {
  return page.evaluate(() => {
    const ms = [...document.querySelectorAll('.confirm-modal.open')]; const m = ms[ms.length - 1]; if (!m) return null;
    const b = [...m.querySelectorAll('button[type=submit], .save-record, #pickGo')].filter(e => e.offsetParent)[0];
    if (!b) return { found: false };
    b.scrollIntoView({ block: 'nearest' });
    const r = b.getBoundingClientRect(); const t = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2);
    return { found: true, text: b.innerText.trim(), top: Math.round(r.top), bottom: Math.round(r.bottom), h: Math.round(r.height), w: Math.round(r.width), inView: r.top >= 0 && r.bottom <= innerHeight, clickable: !!t && (b === t || b.contains(t)) };
  });
}

// ---------------- yardımcılar ----------------
function bucket(dev, name) { const b = { device: dev.name, page: name, console: [], pageErrors: [], failed: [], steps: [], audits: {} }; results.push(b); return b; }
function hook(page, getB) {
  page.on('console', m => { if (m.type() === 'error' || m.type() === 'warning') getB().console.push(`[${m.type()}] ${m.text().slice(0, 300)}`); });
  page.on('pageerror', e => getB().pageErrors.push(String(e.message || e).slice(0, 300)));
  page.on('requestfailed', r => { const u = r.url(); if (!/favicon/.test(u)) getB().failed.push(`${r.method()} ${u} → ${r.failure()?.errorText}`); });
  page.on('response', r => { if (r.status() >= 400) getB().failed.push(`${r.request().method()} ${r.url()} → HTTP ${r.status()}`); });
}
async function shot(page, file, full = true) {
  const p = path.join(OUT, file);
  try { await page.screenshot({ path: p, fullPage: full, timeout: 20000 }); }
  catch (e) { await page.screenshot({ path: p, timeout: 15000 }).catch(() => {}); return file + ' (tam sayfa alınamadı, yalnız ekran)'; }
  return file;
}
setInterval(() => { try { fs.writeFileSync(`results${process.argv[2] ? '-' + process.argv[2] : ''}.json`, JSON.stringify(results, null, 1)); } catch { } }, 5000).unref();
async function audit(page, b, label, file, full = true) {
  await page.waitForTimeout(400);
  const a = await page.evaluate(AUDIT_FN, null);
  await page.evaluate(() => scrollTo(0, 0)); await page.waitForTimeout(150);
  const covTop = await page.evaluate(COVER_FN, 'top');
  await page.evaluate(() => scrollTo(0, document.documentElement.scrollHeight)); await page.waitForTimeout(250);
  const covBottom = await page.evaluate(COVER_FN, 'bottom');
  if (file) await page.screenshot({ path: path.join(OUT, file.replace('.png', '-sayfa-sonu.png')), timeout: 15000 }).catch(() => {});
  await page.evaluate(() => scrollTo(0, 0));
  a.coveredTop = covTop; a.coveredBottom = covBottom;
  a.layout = await page.evaluate(() => document.querySelector('.mb-body') ? 'mobil' : (document.querySelector('.mb-pt, html.mb') ? 'mobil' : 'masaüstü'));
  a.url = page.url();
  if (file) a.screenshot = await shot(page, file, full);
  b.audits[label] = a;
  return a;
}
async function modalAudit(page, b, label, file) {
  await page.waitForTimeout(500);
  const m = await page.evaluate(MODAL_FN);
  if (!m) { b.steps.push(`${label}: pencere açılmadı`); return null; }
  const inner = await page.evaluate(AUDIT_FN, '.confirm-modal.open:last-of-type, .img-modal.open').catch(() => null);
  const scopeSel = m.id && !m.id.includes('.') ? '#' + m.id : null;
  const a2 = scopeSel ? await page.evaluate(AUDIT_FN, scopeSel) : inner;
  m.smallInputs = a2?.smallInputs || []; m.smallTaps = a2?.smallTaps || []; m.clipped = a2?.clipped || []; m.overflowEls = a2?.overflowEls || [];
  m.pageOverflowX = await page.evaluate(() => document.documentElement.scrollWidth > innerWidth);
  if (file) m.screenshot = await shot(page, file, false);
  m.submit = await submitReach(page);
  if (m.submit && m.submit.found && !m.submit.inView) { /* ulaşılamıyor */ }
  if (file && m.submit?.found) { await shot(page, file.replace('.png', '-alt.png'), false); m.screenshotBottom = file.replace('.png', '-alt.png'); }
  b.audits[label] = { modal: m };
  return m;
}
async function closeModal(page) {
  const x = page.locator('.confirm-modal.open').last().locator('.x-close, [data-close]').first();
  if (await x.count()) { await x.click({ timeout: 3000 }).catch(() => page.keyboard.press('Escape')); }
  else await page.keyboard.press('Escape');
  await page.waitForTimeout(400);
}
async function step(b, name, fn) {
  try { const r = await fn(); b.steps.push(`✔ ${name}${r ? ': ' + r : ''}`); return true; }
  catch (e) { b.steps.push(`✘ ${name}: ${String(e.message || e).split('\n')[0].slice(0, 250)}`); return false; }
}
async function toastText(page) { return page.evaluate(() => { const t = document.querySelector('#toast'); return t ? t.innerText.trim() : ''; }); }

// ---------------- senaryolar ----------------
async function runDevice(dev) {
  const browser = await dev.bt.launch();
  const ctxOpts = { ...devices[dev.name], locale: 'tr-TR', timezoneId: 'Europe/Istanbul' };
  const K = dev.key;
  const stamp = K.toUpperCase();
  let cur;
  const ctx = await browser.newContext(ctxOpts);
  const page = await ctx.newPage();
  page.setDefaultTimeout(15000);
  hook(page, () => cur);

  // 4) Giriş sayfası
  cur = bucket(dev, 'Giriş sayfası');
  await page.goto(BASE + '/Account/Login');
  cur.ua = await page.evaluate(() => navigator.userAgent);
  await audit(page, cur, 'giris', `giris-${K}.png`);
  await step(cur, 'Hatalı şifreyle giriş denemesi', async () => {
    await page.fill('#UserName', 'yanlis-kullanici'); await page.fill('#Password', 'x'); await page.click('button[type=submit]');
    await page.waitForLoadState('networkidle');
    const e = await page.locator('.error').allInnerTexts(); return e.join(' ').trim().slice(0, 80);
  });
  await audit(page, cur, 'giris-hata', `giris-hata-${K}.png`);
  await step(cur, 'Yönetici girişi', async () => {
    await page.fill('#UserName', ADMIN.user); await page.fill('#Password', ADMIN.pass);
    await Promise.all([page.waitForNavigation(), page.click('button[type=submit]')]);
    return page.url();
  });
  await ctx.storageState({ path: `state-${K}.json` });

  // 1a) Ana sayfa
  cur = bucket(dev, 'Ana sayfa (Home/Index.Mobile)');
  await page.goto(BASE + '/');
  await audit(page, cur, 'sayfa', `anasayfa-${K}.png`);
  await step(cur, 'Arama: "koy"', async () => {
    await page.fill('#mbHomeSearch', 'koy'); await page.waitForTimeout(300);
    const n = await page.locator('#mbHomeList [data-s]:visible').count(); await shot(page, `anasayfa-arama-${K}.png`, false); return `${n} kart görünür`;
  });
  await step(cur, 'Arama: sonuçsuz', async () => {
    await page.fill('#mbHomeSearch', 'zzzzqqq'); await page.waitForTimeout(300);
    const t = await page.locator('#mbHomeEmpty').innerText(); await page.fill('#mbHomeSearch', ''); return t;
  });
  await step(cur, 'Sipariş kartına dokun → ayrıntı penceresi', async () => {
    const c = page.locator('#mbHomeList .mb-rec:visible .mb-l1').first(); await c.click();
    const m = await modalAudit(page, cur, 'pencere-siparis-ayrinti', `anasayfa-siparis-ayrinti-${K}.png`); await closeModal(page); return m ? `kart ${m.card.w}x${m.card.h}` : 'açılmadı';
  });
  await step(cur, 'Alttaki "Sipariş" → yeni sipariş penceresi', async () => {
    await page.click('#mbTabbar .mb-order'); const m = await modalAudit(page, cur, 'pencere-yeni-siparis', `anasayfa-yeni-siparis-${K}.png`); return m ? `kart ${m.card.w}x${m.card.h}` : '';
  });
  await step(cur, 'Yeni sipariş: müşteri seç → sipariş formu', async () => {
    await page.click('#pickCust'); await page.waitForTimeout(300);
    await shot(page, `anasayfa-musteri-listesi-${K}.png`, false);
    await page.fill('#pickCust', 'ŞEMSEDDİN'); await page.waitForTimeout(300);
    const li = page.locator('#pickCustList li:visible').first(); if (await li.count()) await li.click();
    await page.click('#pickGo'); await page.waitForTimeout(1200);
    const m = await modalAudit(page, cur, 'pencere-siparis-formu', `anasayfa-siparis-formu-${K}.png`);
    return m ? `${m.id} kart ${m.card.w}x${m.card.h}, kart kaydırma ${m.cardScrollH}/${m.cardClientH}` : 'form açılmadı';
  });
  await step(cur, 'Sipariş formu: kayıt ekle', async () => {
    const f = page.locator('.confirm-modal.open').last();
    await f.locator('[name=Model]').fill(`MOBIL TEST ${stamp}`);
    await f.locator('[name=Cizim]').fill('5');   // yeni siparişte zorunlu
    const price = f.locator('[name=Price]'); if (await price.count()) await price.fill('10');
    await f.locator('button[type=submit]').first().click(); await page.waitForTimeout(1500);
    const still = await page.locator('.confirm-modal.open').count();
    const err = await page.locator('.confirm-modal.open .field-validation-error, .confirm-modal.open .pm-error, .confirm-modal.open .error').allInnerTexts().catch(() => []);
    return `pencere ${still ? 'açık kaldı' : 'kapandı'}; ${err.join(' ').trim().slice(0, 100)} toast: ${await toastText(page)}; url ${page.url()}`;
  });
  await closeModal(page); await page.goto(BASE + '/');

  // 1b) Müşteri listesi
  cur = bucket(dev, 'Müşteri listesi (Customers/Index.Mobile)');
  await page.goto(BASE + '/Customers');
  await audit(page, cur, 'sayfa', `musteriler-${K}.png`);
  await step(cur, 'Arama: "kaya"', async () => { await page.fill('#mbCustSearch', 'kaya'); await page.waitForTimeout(300); const n = await page.locator('#mbCustList [data-s]:visible').count(); await page.fill('#mbCustSearch', ''); return `${n} müşteri`; });
  await step(cur, 'Sıralama: borcu çok olan', async () => { await Promise.all([page.waitForNavigation(), page.selectOption('#mbCustSort select', 'debt')]); return page.url(); });
  await step(cur, '"+ Yeni Müşteri" penceresi', async () => {
    await page.click('#mbCustomers .mb-headrow a.btn'); const m = await modalAudit(page, cur, 'pencere-yeni-musteri', `musteriler-yeni-${K}.png`); return m ? `kart ${m.card.w}x${m.card.h}` : '';
  });
  await step(cur, 'Yeni müşteri kaydet', async () => {
    const f = page.locator('.confirm-modal.open').last();
    await f.locator('[name=Name]').fill(`MOBİL TEST ${stamp}`);
    await f.locator('[name=Phone]').fill('0555 000 00 0' + (K === 'pixel7' ? '7' : '3'));
    await Promise.all([page.waitForLoadState('networkidle'), f.locator('button[type=submit]').first().click()]); await page.waitForTimeout(1200);
    return `url ${page.url()} · pencere ${await page.locator('.confirm-modal.open').count() ? 'açık' : 'kapalı'} · toast ${await toastText(page)}`;
  });
  await closeModal(page);
  await page.goto(BASE + '/Customers');
  await step(cur, '✎ Düzenle penceresi', async () => {
    await page.locator('#mbCustList .mb-act.edit').first().click(); const m = await modalAudit(page, cur, 'pencere-duzenle', `musteriler-duzenle-${K}.png`); await closeModal(page); return m ? `kart ${m.card.w}x${m.card.h}` : '';
  });
  const testCustId = await page.evaluate((n) => { const c = [...document.querySelectorAll('#mbCustList .mb-card')].find(x => x.innerText.includes(n)); return c ? c.dataset.href.split('/').pop() : null; }, `MOBİL TEST ${stamp}`);
  cur.steps.push(`Test müşterisi kimliği: ${testCustId}`);

  // 1c) Müşteri detayı (dolu müşteri)
  cur = bucket(dev, 'Müşteri detayı (Customers/Details.Mobile)');
  await page.goto(`${BASE}/Customers/Details/${RICH_CUST}`);
  await audit(page, cur, 'sayfa', `musteri-detay-${K}.png`);
  await step(cur, 'Arama: siparişler', async () => { await page.fill('#mbRecSearch', 'altın'); await page.waitForTimeout(300); const n = await page.locator('#mbRecList [data-s]:visible').count(); await page.fill('#mbRecSearch', ''); return `${n} kart`; });
  await step(cur, 'Dönem filtresi: bu ay', async () => { const s = page.locator('#recPeriod'); if (!(await s.count())) return 'dönem kutusu yok'; const opts = await s.locator('option').evaluateAll(o => o.map(x => x.value)); if (opts.includes('m0')) await s.selectOption('m0'); await page.waitForTimeout(400); const n = await page.locator('#mbRecList [data-s]:visible').count(); await s.selectOption(opts[0]); return `seçenekler ${opts.join(',')} · bu ay ${n} kart`; });
  await step(cur, 'Sekme: Hesap hareketleri', async () => { await page.click('[data-tab=cari]'); await page.waitForTimeout(300); await audit(page, cur, 'sekme-cari', `musteri-detay-hareketler-${K}.png`); await page.click('[data-tab=records]'); return page.url(); });
  await step(cur, 'Sipariş kartı → ayrıntı', async () => { await page.locator('#mbRecList .mb-rec .mb-l2').first().click(); const m = await modalAudit(page, cur, 'pencere-ayrinti', `musteri-detay-ayrinti-${K}.png`); await closeModal(page); return m ? `kart ${m.card.w}x${m.card.h}` : ''; });
  for (const [btn, lbl, f] of [['+ Sipariş', 'pencere-siparis', 'siparis'], ['+ Ödeme', 'pencere-odeme', 'odeme'], ['+ Borç', 'pencere-borc', 'borc']]) {
    await step(cur, `"${btn}" penceresi`, async () => { await page.locator('.mb-actions a', { hasText: btn }).click(); const m = await modalAudit(page, cur, lbl, `musteri-detay-${f}-${K}.png`); await closeModal(page); return m ? `kart ${m.card.w}x${m.card.h}, gönder: ${m.submit?.inView ? 'görünür' : 'GÖRÜNMEZ'}` : ''; });
  }
  await step(cur, '✎ Sipariş düzenle penceresi', async () => { await page.locator('#mbRecList .mb-act.edit').first().click(); const m = await modalAudit(page, cur, 'pencere-siparis-duzenle', `musteri-detay-siparis-duzenle-${K}.png`); await closeModal(page); return m ? `kart ${m.card.w}x${m.card.h}` : ''; });
  await step(cur, '✎ Müşteri düzenle penceresi', async () => { await page.locator('.mb-custhead .mb-act.edit').click(); const m = await modalAudit(page, cur, 'pencere-musteri-duzenle', null); await closeModal(page); return m ? `kart ${m.card.w}x${m.card.h}` : ''; });

  // 1c-2) Test müşterisi üzerinde ekle / düzenle / sil
  if (testCustId) {
    const cb = bucket(dev, 'Müşteri detayı — kayıt ekle/düzenle/sil (test müşterisi)'); cur = cb;
    await page.goto(`${BASE}/Customers/Details/${testCustId}`);
    await audit(page, cb, 'bos-musteri', `musteri-detay-bos-${K}.png`);
    await step(cb, 'Sipariş ekle', async () => {
      await page.locator('.mb-actions a', { hasText: '+ Sipariş' }).click(); await page.waitForTimeout(800);
      const f = page.locator('.confirm-modal.open').last();
      await f.locator('[name=Model]').fill('TEST YÜZÜK'); await f.locator('[name=Cizim]').fill('5'); await f.locator('[name=Price]').fill('25');
      await f.locator('button[type=submit]').first().click(); await page.waitForTimeout(1500);
      const ask = page.locator('#mtAskModal.open #mtAskNo'); if (await ask.count()) await ask.click();
      await page.waitForTimeout(800);
      return `liste: ${await page.locator('#mbRecList .mb-card').count()} kart · toast "${await toastText(page)}" · pencere ${await page.locator('.confirm-modal.open').count() ? 'açık' : 'kapalı'}`;
    });
    await closeModal(page);
    await step(cb, 'Sipariş düzenle', async () => {
      await page.locator('#mbRecList .mb-act.edit').first().click(); await page.waitForTimeout(800);
      const f = page.locator('.confirm-modal.open').last();
      await f.locator('[name=Model]').fill('TEST YÜZÜK 2');
      await f.locator('button[type=submit]').first().click(); await page.waitForTimeout(1000);
      const ask = page.locator('#mtAskModal.open #mtAskNo'); const asked = await ask.count(); if (asked) { await shot(page, `musteri-detay-soru-${K}.png`, false); await ask.click(); }
      await page.waitForTimeout(1200);
      const t = await page.locator('#mbRecList .mb-title').first().innerText();
      return `soru kartı ${asked ? 'çıktı' : 'çıkmadı'} · ilk kart "${t}" · toast "${await toastText(page)}"`;
    });
    await closeModal(page);
    await step(cb, 'Ödeme ekle', async () => {
      await page.locator('.mb-actions a', { hasText: '+ Ödeme' }).click(); await page.waitForTimeout(800);
      const f = page.locator('.confirm-modal.open').last();
      const usd = f.locator('#dnUsd'); if (await usd.count()) await usd.fill('5'); else throw new Error('#dnUsd yok');
      await f.locator('button[type=submit]').first().click(); await page.waitForTimeout(1800);
      return `toast "${await toastText(page)}" · pencere ${await page.locator('.confirm-modal.open').count() ? 'açık' : 'kapalı'} · kalan ${await page.locator('#mbCustStats .res b').first().innerText()}`;
    });
    await closeModal(page);
    await audit(page, cb, 'dolu-musteri', `musteri-detay-test-${K}.png`);
    await step(cb, 'Sipariş sil (onay kartıyla)', async () => {
      const before = await page.locator('#mbRecList .mb-card').count();
      await page.locator('#mbRecList .mb-act.del').first().click(); await page.waitForTimeout(400);
      await shot(page, `musteri-detay-sil-onay-${K}.png`, false);
      await page.locator('#mtAskOk').click(); await page.waitForTimeout(1800);
      const after = await page.locator('#mbRecList .mb-card').count();
      const undo = await page.locator('#undoBar:visible, .toast:visible').allInnerTexts().catch(() => []);
      await shot(page, `musteri-detay-sil-sonra-${K}.png`, false);
      return `kart ${before} → ${after} · ${undo.join(' ').slice(0, 80)}`;
    });
  }

  // 1d) Kasa
  cur = bucket(dev, 'Kasa (Kasa/Index.Mobile)');
  await page.goto(BASE + '/Kasa');
  await audit(page, cur, 'sayfa', `kasa-${K}.png`);
  await step(cur, 'Arama', async () => { await page.fill('#mbKasaSearch', 'ödeme'); await page.waitForTimeout(300); const n = await page.locator('#mbKasaList [data-s]:visible').count(); await page.fill('#mbKasaSearch', ''); return `${n} kart`; });
  await step(cur, 'Dönem: son 3 ay', async () => { const s = page.locator('#kasaPeriod'); const opts = await s.locator('option').evaluateAll(o => o.map(x => x.value)); if (opts.includes('m3')) await s.selectOption('m3'); await page.waitForTimeout(500); const n = await page.locator('#mbKasaList [data-s]:visible').count(); return `${n} kart · ${page.url()}`; });
  await page.goto(BASE + '/Kasa');
  await step(cur, '"+ Ödeme Ekle" penceresi', async () => { await page.locator('.mb-actions a', { hasText: 'Ödeme' }).click(); const m = await modalAudit(page, cur, 'pencere-odeme', `kasa-odeme-${K}.png`); await closeModal(page); return m ? `kart ${m.card.w}x${m.card.h}, gönder ${m.submit?.inView ? 'görünür' : 'GÖRÜNMEZ'}` : ''; });
  await step(cur, '"+ Gider Ekle" penceresi', async () => { await page.locator('.mb-actions a', { hasText: 'Gider' }).click(); const m = await modalAudit(page, cur, 'pencere-gider', `kasa-gider-${K}.png`); await closeModal(page); return m ? `kart ${m.card.w}x${m.card.h}` : ''; });
  await step(cur, 'Hareket kartına dokun', async () => { const c = page.locator('#mbKasaList .mb-card:visible').first(); await c.locator('.mb-body').first().click(); await page.waitForTimeout(800); const m = await page.evaluate(MODAL_FN); if (m) { await shot(page, `kasa-kart-${K}.png`, false); await closeModal(page); return `pencere ${m.id}`; } return `gidilen: ${page.url()}`; });

  // 1e) Giderler
  cur = bucket(dev, 'Giderler (Expenses/Index.Mobile)');
  await page.goto(BASE + '/Expenses');
  await audit(page, cur, 'sayfa', `giderler-${K}.png`);
  await step(cur, '"+ Gider Ekle" penceresi', async () => { await page.locator('#mbGiderler .mb-actions a', { hasText: 'Gider' }).click(); const m = await modalAudit(page, cur, 'pencere-ekle', `giderler-ekle-${K}.png`); return m ? `kart ${m.card.w}x${m.card.h}` : 'açılmadı'; });
  await step(cur, 'Gider kaydet', async () => {
    const before = await page.locator('#expenseList .mb-card').count();
    const c = page.locator('#expModal');
    await c.locator('[name="Form.Amount"]').fill('123'); const rate = c.locator('[name="Form.Rate"]'); if (await rate.isVisible()) await rate.fill('40');
    await c.locator('[name="Form.Note"]').fill(`mobil test ${K}`);
    const tag = c.locator('[name="Form.ExpenseTagId"]'); if (await tag.count() && await tag.isVisible()) { const o = await tag.locator('option').evaluateAll(x => x.map(y => y.value).filter(Boolean)); if (o.length) await tag.selectOption(o[0]); }
    await c.locator('button[type=submit]').click(); await page.waitForTimeout(1800);
    const err = await c.locator('.field-validation-error, .pm-error, .error').allInnerTexts().catch(() => []);
    return `kart ${before} → ${await page.locator('#expenseList .mb-card').count()} · toast "${await toastText(page)}" ${err.join(' ').trim()}`;
  });
  await step(cur, 'Arama', async () => { await page.fill('#mbExpSearch', `mobil test ${K}`); await page.waitForTimeout(300); const n = await page.locator('#expenseList [data-s]:visible').count(); return `${n} kart`; });
  await step(cur, 'Gider düzenle (✎)', async () => {
    await page.locator('#expenseList [data-s]:visible .mb-act.edit').first().click(); await page.waitForTimeout(1000);
    const m = await page.evaluate(MODAL_FN);
    if (m) { await modalAudit(page, cur, 'pencere-duzenle', `giderler-duzenle-${K}.png`); }
    else await shot(page, `giderler-duzenle-${K}.png`, false);
    const box = page.locator('.confirm-modal.open').last();
    await box.locator('[name="Form.Amount"]').fill('124');
    await box.locator('button[type=submit]').first().click(); await page.waitForTimeout(1800);
    return `${m ? 'pencerede' : '?'} açıldı · toast "${await toastText(page)}" · tutar ${await page.locator('#expenseList [data-s]:visible .mb-amt').first().innerText().catch(() => '?')}`;
  });
  await closeModal(page);
  await step(cur, 'Gider sil', async () => {
    await page.fill('#mbExpSearch', `mobil test ${K}`); await page.waitForTimeout(300);
    const before = await page.locator('#expenseList [data-s]:visible').count();
    await page.locator('#expenseList [data-s]:visible .mb-act.del').first().click(); await page.waitForTimeout(400);
    await page.locator('#mtAskOk').click(); await page.waitForTimeout(1800);
    return `görünür ${before} → ${await page.locator('#expenseList [data-s]:visible').count()}`;
  });

  // 2) Mobil sürümü olmayan sayfalar
  const firstRec = await page.evaluate(async (id) => { const r = await fetch(`/Customers/Details/${id}`); const h = await r.text(); const m = h.match(/Orders\/Edit\/(\d+)/); return m ? m[1] : null; }, RICH_CUST);
  const plain = [
    ['Siparişler (Yeni sipariş, Orders/New)', '/Orders/New', 'siparisler'],
    ['Sipariş detayı (Orders/Edit)', firstRec ? `/Orders/Edit/${firstRec}` : null, 'siparis-detay'],
    ['Sipariş dosyaları (Orders/Files)', firstRec ? `/Orders/Files/${firstRec}` : null, 'siparis-dosyalar'],
    ['Ödemeler (Payments/Create)', `/Payments/Create?customerId=${RICH_CUST}`, 'odemeler'],
    ['Ekstre (Customers/Statement)', `/Customers/Statement/${RICH_CUST}`, 'ekstre'],
    ['Raporlar', '/Reports', 'raporlar'],
    ['Ayarlar', '/Settings', 'ayarlar'],
    ['Çöp kutusu', '/Trash', 'cop-kutusu'],
    ['Yedekleme', '/Backup', 'yedekleme'],
    ['Erişim (Müşteri Yönetimi)', '/Access', 'erisim'],
    ['Erişim kayıtları', '/Access/Logs', 'erisim-kayitlar'],
  ];
  for (const [name, url, f] of plain) {
    if (!url) continue;
    cur = bucket(dev, name);
    await step(cur, 'Aç', async () => { const r = await page.goto(BASE + url); await page.waitForLoadState('networkidle'); return `HTTP ${r.status()}`; });
    await audit(page, cur, 'sayfa', `${f}-${K}.png`);
    const m = await page.evaluate(MODAL_FN);
    if (m) await modalAudit(page, cur, 'acik-pencere', `${f}-pencere-${K}.png`);
    if (f === 'erisim') {
      await step(cur, 'Müşteri kartı / panel aç', async () => {
        const btn = page.locator('[data-panel], .ac-row, .ac-card, [data-open]').first();
        if (!(await btn.count())) return 'açılacak öğe bulunamadı';
        await btn.click(); await page.waitForTimeout(1000); await shot(page, `erisim-panel-${K}.png`, false);
        const a = await page.evaluate(AUDIT_FN, null); return `yatay taşma ${a.overflowX ? 'VAR' : 'yok'} (scrollW ${a.scrollW})`;
      });
    }
    if (f === 'ayarlar') {
      await step(cur, 'Ayarlar sekmeleri', async () => {
        const tabs = page.locator('.set-tabs button, .seg-tabs button, [role=tab]');
        const n = await tabs.count(); const out = [];
        for (let i = 0; i < Math.min(n, 8); i++) { const t = tabs.nth(i); if (!(await t.isVisible())) continue; const lbl = (await t.innerText()).trim(); await t.click().catch(() => {}); await page.waitForTimeout(300); const a = await page.evaluate(AUDIT_FN, null); out.push(`${lbl}: ${a.overflowX ? 'TAŞMA ' + a.scrollW : 'ok'}`); await shot(page, `ayarlar-sekme${i + 1}-${K}.png`); }
        return `${n} sekme · ${out.join(' | ')}`;
      });
    }
  }
  // Ana sayfadaki yan menüye (masaüstü iskeleti) bakış: mobil sürümü olmayan sayfada menü
  cur = bucket(dev, 'Masaüstü iskeleti menüsü (mobil sürümü olmayan sayfalarda)');
  await page.goto(BASE + '/Reports');
  await step(cur, 'Menü düğmesi', async () => {
    const b = page.locator('#menuBtn, .menu-btn, .hamburger, [aria-label*=enü]').first();
    if (!(await b.count()) || !(await b.isVisible())) return 'menü düğmesi görünmüyor';
    await b.click(); await page.waitForTimeout(500); await shot(page, `menu-acik-${K}.png`, false);
    const a = await page.evaluate(AUDIT_FN, null); return `açıldı · taşma ${a.overflowX ? 'VAR' : 'yok'}`;
  });
  await step(cur, 'Alt sekme çubuğu / Mobil sürüme dönüş yolu', async () => {
    const t = await page.evaluate(() => { const nav = document.querySelector('.mob-nav, .bottom-nav, nav.mobile-nav, .m-tabbar, #mbTabbar'); const sw = document.querySelector('.mv-switch'); return `alt çubuk: ${nav ? nav.className || nav.id : 'yok'} · geçiş bağlantısı: ${sw ? sw.innerText.trim() : 'yok'}`; });
    return t;
  });

  // 3) Masaüstü / mobil geçişi
  cur = bucket(dev, 'Masaüstü ↔ Mobil sürüm geçişi');
  await page.goto(BASE + '/Kasa');
  await step(cur, 'Mobil sayfada bağlantı', async () => { const t = await page.locator('.mv-switch a').innerText(); await shot(page, `gecis-mobil-${K}.png`); return t; });
  await step(cur, 'Masaüstüne geç', async () => {
    await Promise.all([page.waitForNavigation(), page.click('.mv-switch a')]);
    const lay = await page.evaluate(() => document.querySelector('.mb-body') ? 'mobil' : 'masaüstü');
    const ck = (await ctx.cookies()).find(c => c.name === 'mt_view');
    await audit(page, cur, 'kasa-masaustu', `gecis-masaustu-kasa-${K}.png`);
    return `${page.url()} · iskelet ${lay} · çerez mt_view=${ck?.value} (bitiş ${ck ? new Date(ck.expires * 1000).toISOString().slice(0, 10) : '-'})`;
  });
  await step(cur, 'Başka sayfada tercih korunuyor mu', async () => {
    await page.goto(BASE + '/Customers'); const lay = await page.evaluate(() => document.querySelector('.mb-body') ? 'mobil' : 'masaüstü');
    await audit(page, cur, 'musteriler-masaustu', `gecis-masaustu-musteriler-${K}.png`);
    return `Müşteriler: ${lay} · bağlantı "${await page.locator('.mv-switch a').innerText().catch(() => 'YOK')}"`;
  });
  await step(cur, 'Masaüstü ana sayfa', async () => { await page.goto(BASE + '/'); await audit(page, cur, 'anasayfa-masaustu', `gecis-masaustu-anasayfa-${K}.png`); return `bağlantı "${await page.locator('.mv-switch a').innerText().catch(() => 'YOK')}"`; });
  await step(cur, 'Yeni oturumda (tarayıcı kapanıp açılınca) tercih', async () => {
    const st = await ctx.storageState(); const c2 = await browser.newContext({ ...ctxOpts, storageState: st }); const p2 = await c2.newPage();
    await p2.goto(BASE + '/'); const lay = await p2.evaluate(() => document.querySelector('.mb-body') ? 'mobil' : 'masaüstü'); await c2.close(); return lay;
  });
  await step(cur, 'Mobile geri dön', async () => {
    await page.goto(BASE + '/Customers');
    const a = page.locator('.mv-switch a'); if (!(await a.count())) return 'bağlantı yok';
    await Promise.all([page.waitForNavigation(), a.click()]);
    const lay = await page.evaluate(() => document.querySelector('.mb-body') ? 'mobil' : 'masaüstü');
    await page.goto(BASE + '/Kasa'); const lay2 = await page.evaluate(() => document.querySelector('.mb-body') ? 'mobil' : 'masaüstü');
    return `${page.url()} · Müşteriler ${lay}, Kasa ${lay2} · çerez ${(await ctx.cookies()).find(c => c.name === 'mt_view')?.value}`;
  });
  await step(cur, 'Mobil sürümü olmayan sayfada bağlantı', async () => { await page.goto(BASE + '/Reports'); return `"${await page.locator('.mv-switch a').innerText().catch(() => 'YOK')}"`; });
  await step(cur, 'Giriş sayfasında bağlantı', async () => { const c3 = await browser.newContext(ctxOpts); const p3 = await c3.newPage(); await p3.goto(BASE + '/Account/Login'); const t = await p3.locator('.mv-switch a').innerText().catch(() => 'YOK'); await c3.close(); return `"${t}"`; });

  // Alt sekme çubuğu: "Sipariş" düğmesi
  cur = bucket(dev, 'Alt sekme çubuğu');
  await page.goto(BASE + '/Kasa');
  await step(cur, 'Sekme düğmeleri', async () => { const r = await page.evaluate(() => [...document.querySelectorAll('#mbTabbar a')].map(a => { const b = a.getBoundingClientRect(); return `${a.innerText.trim()} ${Math.round(b.width)}x${Math.round(b.height)}`; }).join(', ')); return r; });
  await step(cur, '"Sipariş" penceresi', async () => { await page.click('#mbTabbar .mb-order'); const m = await modalAudit(page, cur, 'pencere', `tabbar-siparis-${K}.png`); await closeModal(page); return m ? `kart ${m.card.w}x${m.card.h}` : ''; });
  await step(cur, 'Koyu görünüm', async () => { await page.click('#fmMode'); await page.waitForTimeout(400); await shot(page, `kasa-koyu-${K}.png`); const th = await page.evaluate(() => document.documentElement.dataset.theme); await page.click('#fmMode'); return th; });
  await step(cur, 'Kullanıcı menüsü', async () => { await page.click('#fmUser .av'); await page.waitForTimeout(300); await shot(page, `kullanici-menu-${K}.png`, false); const b = await page.evaluate(() => { const m = document.querySelector('#fmUser .fm-umenu'); const r = m.getBoundingClientRect(); return `${Math.round(r.left)}..${Math.round(r.right)} (ekran ${innerWidth}) görünür:${getComputedStyle(m).display !== 'none'}`; }); await page.mouse.click(5, 300); return b; });

  // Çıkış
  await step(cur, 'Çıkış', async () => { await page.click('#fmUser .av'); await page.waitForTimeout(200); await Promise.all([page.waitForNavigation(), page.click('#logoutForm button')]); return page.url(); });

  // 1f) Müşteri portalı
  cur = bucket(dev, 'Müşteri portalı (Portal/Index.Mobile)');
  await step(cur, 'Müşteri girişi', async () => {
    await page.goto(BASE + '/Account/Login'); await page.fill('#UserName', PORTAL.user); await page.fill('#Password', PORTAL.pass);
    await Promise.all([page.waitForNavigation(), page.click('button[type=submit]')]); return page.url();
  });
  await audit(page, cur, 'sayfa', `portal-${K}.png`);
  await step(cur, 'Arama (siparişler)', async () => { const s = page.locator('input[data-mb-search]:visible').first(); if (!(await s.count())) return 'arama kutusu yok'; await s.fill('yüzük'); await page.waitForTimeout(300); const n = await page.locator('[data-s]:visible').count(); await s.fill(''); return `${n} kart`; });
  await step(cur, 'Sipariş kartı → ayrıntı', async () => { const c = page.locator('.mb-rec:visible .mb-l1').first(); if (!(await c.count())) return 'kart yok'; await c.click(); const m = await modalAudit(page, cur, 'pencere-ayrinti', `portal-ayrinti-${K}.png`); await closeModal(page); return m ? `kart ${m.card.w}x${m.card.h}` : 'açılmadı'; });
  await step(cur, 'Resim büyütme', async () => { const i = page.locator('.mb-rec:visible img[data-zoom]').first(); if (!(await i.count())) return 'resimli kart yok'; await i.click(); await page.waitForTimeout(600); const m = await modalAudit(page, cur, 'pencere-resim', `portal-resim-${K}.png`); await page.keyboard.press('Escape'); await page.locator('.img-modal.open .modal-close').click().catch(() => {}); return m ? `kapat düğmesi ${m.closeInView ? 'görünür' : 'GÖRÜNMEZ'} ${m.close?.w}x${m.close?.h}` : ''; });
  await step(cur, 'Dosya düğmeleri', async () => { const b = await page.evaluate(() => [...document.querySelectorAll('.mb-files a, .mb-files button, [data-v3]')].slice(0, 6).map(x => { const r = x.getBoundingClientRect(); return `${(x.innerText || x.title || '').trim().slice(0, 15)} ${Math.round(r.width)}x${Math.round(r.height)}`; }).join(', ')); return b || 'yok'; });
  await step(cur, 'Sekme: Ödemelerim', async () => { const t = page.locator('[data-tab=cari]'); if (!(await t.count())) return 'sekme yok'; await t.click(); await page.waitForTimeout(300); await audit(page, cur, 'sekme-odemeler', `portal-odemeler-${K}.png`); return page.url(); });
  await step(cur, 'Hesap ekstresi', async () => {
    const a = page.locator('.mb-actions a', { hasText: 'ekstre' }); if (!(await a.count())) return 'yok';
    await Promise.all([page.waitForURL(/\/Portal\/Statement/), a.click()]); await page.waitForLoadState('networkidle');   // aynı sekmede açılır
    const r = await page.evaluate(AUDIT_FN, null); await page.screenshot({ path: path.join(OUT, `portal-ekstre-${K}.png`), fullPage: true }); cur.audits['ekstre'] = { ...r, screenshot: `portal-ekstre-${K}.png`, url: page.url() }; await page.goto(BASE + '/Portal');
    return `yatay taşma ${r.overflowX ? 'VAR ' + r.scrollW : 'yok'}`;
  });
  await step(cur, 'Kullanıcı menüsü → çıkış', async () => { await page.click('#fmUser .av'); await page.waitForTimeout(300); await shot(page, `portal-menu-${K}.png`, false); await Promise.all([page.waitForNavigation(), page.locator('#fmUser button[data-a=out]').click()]); return page.url(); });

  await browser.close();
}

for (const d of DEVICES) {
  if (only && d.key !== only) continue;
  console.log('== ' + d.name);
  try { await runDevice(d); } catch (e) { console.error(d.name, e); results.push({ device: d.name, page: 'BETİK HATASI', fatal: String(e.stack || e) }); }
}
fs.writeFileSync(`results${only ? '-' + only : ''}.json`, JSON.stringify(results, null, 1));
console.log('bitti', results.length);

