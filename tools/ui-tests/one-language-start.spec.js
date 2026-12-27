// The phone app's panel starts with the texts of its own language and English alone, kept from an earlier start (index.html
// TEXTS, i18n.js keepForNextStart): the packs with all 25 languages are most of its script.
const { test, expect } = require('@playwright/test');

const config = (language) => JSON.stringify({ night: { enabled: false }, rules: [], display: { language },
  pages: [{ id: 'one', title: 'One', enabled: true, widgets: [{ id: 'm', type: 'meters', x: 0, y: 0, w: 3, h: 2, options: {} }] }] });

async function open(browser, language, stamp = '1000') {
  const page = await (await browser.newContext({ locale: 'en-US' })).newPage();
  const packs = [];
  page.on('request', (r) => { if (/\/locale-[^/]*\.js/.test(r.url())) packs.push(r.url()); });
  await page.goto('/panel/style.css');
  await page.evaluate(([lang, cfg]) => { localStorage.setItem('pb-lang', lang); localStorage.setItem('pb-demo-config', cfg); }, [language, config(language)]);
  await page.addInitScript(() => { const s = sessionStorage.getItem('stamp'); if (s) window.__phoneboxStamp = s; });
  await page.evaluate((s) => { if (s) sessionStorage.setItem('stamp', s); }, stamp);
  const start = async () => {
    packs.length = 0;
    await page.goto('/panel/');
    await ready(page);
    return packs.length;
  };
  return { page, start };
}
const ready = async (page) => {
  await expect(page.locator('.w-meters')).toBeVisible();
  await page.waitForFunction(() => window.__pbLocalesReady === true);
};
const settle = (page) => page.evaluate(() => PhoneBoxI18n.keepActiveOnly());
const texts = (page) => page.evaluate(() => {
  const I = PhoneBoxI18n, lang = I.getLang(), sorted = (d) => Object.fromEntries(Object.entries(d || {}).sort(([a], [b]) => (a < b ? -1 : 1)));
  return JSON.stringify(['STRINGS', 'CATALOG', 'PANEL'].flatMap((d) => [sorted(I[d].en), sorted(I[d][lang])]));
});

for (const language of ['de', 'tr', 'ar', 'zh-Hant', 'en']) {
  test(`the second start in ${language} loads no pack and has every text of the first`, async ({ browser }) => {
    const { page, start } = await open(browser, language);
    expect(await start()).toBeGreaterThan(150);
    const full = await texts(page);
    await settle(page);
    expect(await start()).toBe(0);
    await expect(page.locator('html')).toHaveAttribute('lang', language);
    expect(await texts(page) === full).toBe(true);
    expect(await page.evaluate(() => Object.keys(PhoneBoxI18n.STRINGS).length)).toBe(language === 'en' ? 1 : 2);
    expect(await start()).toBe(0); // and the third
    await page.context().close();
  });
}

test('a new version of the app never shows the texts of the old one', async ({ browser }) => {
  const { page, start } = await open(browser, 'de');
  await start();
  await settle(page);
  await page.evaluate(() => {
    localStorage.setItem('pb-texts', localStorage.getItem('pb-texts').replace(/"s\.opencode\.shareConversation":"(?!Show)[^"]*"/g, '"s.opencode.shareConversation":"Alt"'));
  });
  expect(await start()).toBe(0);
  expect(await page.evaluate(() => PhoneBoxI18n.t('s.opencode.shareConversation'))).toBe('Alt');
  await page.evaluate(() => sessionStorage.setItem('stamp', '2000'));
  expect(await start()).toBeGreaterThan(150);
  expect(await page.evaluate(() => PhoneBoxI18n.t('s.opencode.shareConversation'))).not.toBe('Alt');
  await page.context().close();
});

test('another language chosen on the computer is there after one new start', async ({ browser }) => {
  const { page, start } = await open(browser, 'de');
  await start();
  await settle(page);
  expect(await start()).toBe(0);
  let loads = 0;
  page.on('load', () => { loads++; });
  await page.evaluate((cfg) => { localStorage.setItem('pb-demo-config', cfg); }, config('tr'));
  await page.reload();
  await expect(page.locator('html')).toHaveAttribute('lang', 'tr');
  await ready(page);
  await page.waitForTimeout(1500);
  expect(loads).toBe(2); // the reload here, and the one the language needed
  expect(await page.evaluate(() => PhoneBoxI18n.t('panel.close'))).toBe('Kapat');
  await settle(page);
  expect(await start()).toBe(0);
  await expect(page.locator('html')).toHaveAttribute('lang', 'tr');
  await page.context().close();
});

test('a language pack that comes after the start does not bring back texts the feature packs have corrected', async ({ browser }) => {
  const corrected = (page) => page.evaluate(() => ['tr', 'ar', 'ja'].map((l) => [PhoneBoxI18n.STRINGS[l]['s.quotas.grokCliHint'], PhoneBoxI18n.CATALOG[l].Camera, PhoneBoxI18n.CATALOG[l]['Sound volume (%)']]));
  const late = await open(browser, 'en', ''), own = await open(browser, 'ar', '');
  await late.start();
  await own.start();
  expect((await corrected(late.page))[1][1]).toBe('الكاميرا');
  expect((await corrected(late.page))[1]).toEqual((await corrected(own.page))[1]);
  await late.page.context().close();
  await own.page.context().close();
});

test('a broken copy, no stamp and a language changed since the start all load the packs', async ({ browser }) => {
  const { page, start } = await open(browser, 'de');
  await start();
  await page.evaluate(() => { PhoneBoxI18n.setLang('fr'); PhoneBoxI18n.keepActiveOnly(); });
  expect(await page.evaluate(() => localStorage.getItem('pb-texts'))).toBeNull(); // the packs' texts at hand were for German
  await page.evaluate(() => localStorage.setItem('pb-lang', 'de'));
  await start();
  await settle(page);
  await page.evaluate(() => localStorage.setItem('pb-texts', localStorage.getItem('pb-texts').slice(0, 5000)));
  expect(await start()).toBeGreaterThan(150);
  expect(await page.evaluate(() => PhoneBoxI18n.t('panel.close'))).toBe('Schließen');
  await page.context().close();
  const browserPanel = await open(browser, 'de', '');
  await browserPanel.start();
  await settle(browserPanel.page);
  expect(await browserPanel.page.evaluate(() => localStorage.getItem('pb-texts'))).toBeNull();
  await browserPanel.page.context().close();
});

test('texts are not kept after a start in which a pack did not load, and an empty copy is not used', async ({ browser }) => {
  const { page, start } = await open(browser, 'de');
  await page.route('**/locale-zz-bambu.js', (r) => r.abort());
  await start();
  await settle(page);
  expect(await page.evaluate(() => localStorage.getItem('pb-texts'))).toBeNull();
  await page.unroute('**/locale-zz-bambu.js');
  await start();
  await settle(page);
  await page.evaluate(() => localStorage.setItem('pb-texts', localStorage.getItem('pb-texts').split('\n')[0] + '\n{}'));
  expect(await start()).toBeGreaterThan(150);
  await page.context().close();
});

test('a layout that finds no room takes the room of the kept texts', async ({ browser }) => {
  const { page, start } = await open(browser, 'de');
  await start();
  await settle(page);
  const [kept, stored] = await page.evaluate(async () => {
    const before = localStorage.getItem('pb-texts') !== null, set = Storage.prototype.setItem;
    Storage.prototype.setItem = function (k, v) {
      if (k !== 'probe' && this.getItem('pb-texts') !== null) throw new DOMException('full', 'QuotaExceededError');
      return set.call(this, k, v);
    };
    const { store } = await import('./main.js');
    return [before && localStorage.getItem('pb-texts') !== null, store.set('note-draft', 'x')];
  });
  expect([kept, stored]).toEqual([true, true]);
  expect(await page.evaluate(() => localStorage.getItem('pb-texts'))).toBeNull();
  await page.context().close();
});
