const { test, expect } = require('@playwright/test');

// A start leaves the pages far from the one it shows out of the browser's work (.page.later) and takes them in afterwards.
async function open(page, extra = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate((display) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en', phoneCardEdit: true, ...display },
      pages: [1, 2, 3, 4, 5, 6].map((n) => ({ id: 'p' + n, title: 'P' + n, widgets: [{ id: 'c' + n, type: 'clock', x: 0, y: 0, w: 6, h: 4 }] })) }));
  }, extra);
  await page.goto('/panel/');
  await expect(page.locator('.w-clock').first()).toBeVisible();
}
const later = (page) => page.evaluate(() => [...document.querySelectorAll('#pager .page.later')].map((s) => s.dataset.id));

test('the far pages come in after the start, one by one', async ({ page }) => {
  await page.clock.install({ time: new Date('2026-01-01T12:00:00Z') });
  await open(page);
  await page.clock.pauseAt(new Date('2026-01-01T12:00:30Z'));
  await page.clock.runFor(4000);
  expect(await later(page)).toEqual([]);
  await page.evaluate(async () => { const m = await import('/panel/main.js'); m.buildLayout(); });
  expect(await later(page)).toEqual([]); // the same layout again builds nothing anew
  await page.evaluate(async () => { const m = await import('/panel/main.js'); m.cfg.pages[5].title = 'Other'; m.buildLayout(); });
  expect(await later(page)).toEqual(['p3', 'p4', 'p5']); // shown: p1, its neighbour p2, and p6 around the end
  await page.clock.runFor(1600);
  expect(await later(page)).toEqual(['p4', 'p5']);
  await page.clock.runFor(600);
  expect(await later(page)).toEqual([]);
});

test('a page that is opened comes in at once, with its neighbours', async ({ page }) => {
  await page.clock.install({ time: new Date('2026-01-01T12:00:00Z') });
  await open(page);
  await page.clock.pauseAt(new Date('2026-01-01T12:00:30Z'));
  await page.evaluate(async () => { const m = await import('/panel/main.js'); m.cfg.pages[5].title = 'Other'; m.buildLayout(); m.goPage(3, true); });
  expect(await later(page)).toEqual([]);
  const box = await page.locator('.page[data-id="p4"] .w-clock .clock').boundingBox();
  expect(box.height).toBeGreaterThan(10);
  expect(box.x).toBeGreaterThanOrEqual(0);
  expect(box.x).toBeLessThan(780);
});
