import { chromium, devices } from 'playwright';
const b = await chromium.launch();
const ctx = await b.newContext({ ...devices['Pixel 7'], storageState: 'state-pixel7.json', locale: 'tr-TR' });
const p = await ctx.newPage();
await p.goto('http://localhost:5180/Customers');
await p.waitForTimeout(800);
if (await p.locator('#lockScreen.open').count()) {
  await p.screenshot({ path: 'D:/Müşteri Takip/docs/mobil-test/kilit-ekrani-pixel7.png' });
  const li = await p.evaluate(() => { const i = document.querySelector('#lockPass'); const c = document.querySelector('#lockForm'); const r = c.getBoundingClientRect(); return { font: getComputedStyle(i).fontSize, card: `${Math.round(r.width)}x${Math.round(r.height)} top ${Math.round(r.top)}`, sw: document.documentElement.scrollWidth, vw: innerWidth }; });
  console.log('kilit ekranı', JSON.stringify(li));
  await p.fill('#lockPass', 'admin123'); await p.click('#lockForm button[type=submit]'); await p.waitForTimeout(1200);
  console.log('kilit açıldı mı:', !(await p.locator('#lockScreen.open').count()));
}
await p.click('#mbCustomers .mb-headrow a.btn'); await p.waitForTimeout(700);
const f = p.locator('.confirm-modal.open').last();
await f.locator('[name=Name]').fill('MOBİL TEST PIXEL7'); await f.locator('[name=Phone]').fill('0555 000 00 07');
await f.locator('button[type=submit]').first().click(); await p.waitForTimeout(1500);
const info = await p.evaluate(() => {
  const errs = [...document.querySelectorAll('.field-validation-error, .validation-summary-errors, .error, .pm-error, .flash.err')].filter(e => e.offsetParent && e.innerText.trim()).map(e => { const r = e.getBoundingClientRect(); return `${e.className}: "${e.innerText.trim()}" y=${Math.round(r.top)}`; });
  return { url: location.href, layout: document.querySelector('.mb-body') ? 'mobil' : 'masaüstü', modal: !!document.querySelector('.confirm-modal.open'), errs };
});
console.log(JSON.stringify(info, null, 1));
await p.screenshot({ path: 'D:/Müşteri Takip/docs/mobil-test/musteriler-ayni-ad-sunucu-hata-pixel7.png' });
await b.close();

