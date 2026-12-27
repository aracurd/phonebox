const { test, expect } = require('@playwright/test');

// The Clock in a narrow card (#2201): the date and the weather take a second line while the card has the height, and are
// cut only when it hasn't; and Layout can put them beside the time instead of under it.
test.use({ timezoneId: 'UTC' });

async function clock(page, { width, height, options = {}, desc = 'Thunderstorm with hail', range = '↑24° ↓17° · 💧80%', attrs = {} }) {
  await page.clock.install({ time: new Date('2026-09-23T12:15:00Z') });   // Wednesday, September 23: a long date
  await page.goto('/panel/');
  await page.clock.setFixedTime(new Date('2026-09-23T12:15:00Z'));
  await page.evaluate(async ({ width, height, options, desc, range, attrs }) => {
    await import('/panel/main.js');
    const { W } = await import('/panel/registry.js');
    for (const [k, v] of Object.entries(attrs)) document.documentElement.setAttribute(k, v);
    const box = document.createElement('section');
    box.id = 'fixture';
    box.className = 'w w-clock bare';
    box.style.cssText = `position: fixed; z-index: 99; left: 0; top: 0; width: ${width}px; height: ${height}px`;
    document.body.append(box);
    const widget = W.clock.create(box, { o: { status: false, ...options }, page: { id: 'f' }, w: { id: 'c' } });
    window.clockUpdate = (kind) => widget.update(kind);
    widget.update('tick');
    // the texts are the test's own: the demo's forecast changes with the season
    window.weatherText = (d, r) => {
      if (!box.querySelector('.wx')) return;
      box.querySelector('.wx-desc').textContent = d; box.querySelector('.wx-range').textContent = r; box.querySelector('.wx-temp').textContent = '21°';
      widget.theme();
    };
    window.weatherText(desc, range);
  }, { width, height, options, desc, range, attrs });
  await page.waitForTimeout(100);
  return page.locator('#fixture');
}
const cut = (loc) => loc.evaluate((e) => e.scrollWidth > e.clientWidth + 1 || e.scrollHeight > e.clientHeight + 1);
const lines = (loc) => loc.evaluate((e) => { const r = document.createRange(); r.selectNodeContents(e); return new Set([...r.getClientRects()].map((x) => Math.round(x.top))).size; });
async function insideTheCard(box) {
  const out = await box.evaluate((b) => {
    const room = b.getBoundingClientRect();
    return [...b.querySelectorAll('.clock, .date, .wx, .wx-meta')].filter((e) => {
      const r = e.getBoundingClientRect();
      return r.height && (r.top < room.top - 1 || r.bottom > room.bottom + 1 || r.left < room.left - 1 || r.right > room.right + 1);
    }).map((e) => e.className);
  });
  expect(out).toEqual([]);
}

test('a narrow card with height to spare shows the whole date and weather on two lines', async ({ page }) => {
  // texts that take two lines with any system font, not three
  const box = await clock(page, { width: 170, height: 280, desc: 'Partly cloudy', range: '↑24° ↓17°' });
  expect(await lines(box.locator('.date'))).toBe(2);
  for (const part of ['.date', '.wx-desc', '.wx-range']) expect(await cut(box.locator(part)), part).toBe(false);
  await insideTheCard(box);
});

test('a card with no height to spare cuts them on one line, as before', async ({ page }) => {
  const box = await clock(page, { width: 120, height: 85 });
  expect(await lines(box.locator('.date'))).toBe(1);
  expect(await cut(box.locator('.date'))).toBe(true);
  await insideTheCard(box);
});

test('a card wide enough is as it was', async ({ page }) => {
  const box = await clock(page, { width: 420, height: 220 });
  await expect(box).not.toHaveClass(/date-wrap|wx-wrap|clock-side/);
  expect(await cut(box.locator('.date'))).toBe(false);
  await expect(box.locator(':scope > .clock')).toHaveCount(1);
});

test('it decides again when the card or the weather changes', async ({ page }) => {
  const box = await clock(page, { width: 420, height: 260, desc: 'Clear', range: '↑24°' });
  await expect(box).not.toHaveClass(/-wrap/);
  await box.evaluate((e) => { e.style.width = '150px'; });
  await expect(box).toHaveClass(/date-wrap/);
  await expect(box).not.toHaveClass(/wx-wrap/);
  await page.evaluate(() => window.weatherText('Thunderstorm with hail', '↑24°'));
  await expect(box).toHaveClass(/wx-wrap/);
  await box.evaluate((e) => { e.style.width = '420px'; });
  await expect(box).not.toHaveClass(/-wrap/);
});

test('it decides again when the font changes, with the card the same size', async ({ page }) => {
  const box = await clock(page, { width: 320, height: 320, desc: 'Clear', range: '↑24°' });
  await expect(box).not.toHaveClass(/-wrap/);
  await page.addStyleTag({ content: '#fixture .date { font-size: 34px; }' });   // a font or size that comes later
  await expect(box).toHaveClass(/date-wrap/);
  await page.addStyleTag({ content: '#fixture .date { font-size: 12px; }' });
  await expect(box).not.toHaveClass(/date-wrap/);
});

test('side by side, a longer hour leaves the date less room and it wraps', async ({ page }) => {
  // wide at first, so the date is measured on one line with any system font
  const box = await clock(page, { width: 900, height: 160, options: { layout: 'side', weather: false } });
  await page.addStyleTag({ content: '#fixture .clock { font-size: 60px; }' });   // the time must not shrink with the card here
  const room = await box.locator('.date').evaluate((e) => { const r = document.createRange(); r.selectNodeContents(e); return r.getBoundingClientRect().width; });
  await box.evaluate((e) => { e.querySelector('.hh').textContent = '1'; });
  const time = (await box.locator('.clock').boundingBox()).width;
  await box.evaluate((e, w) => { e.style.width = `${w}px`; }, Math.ceil((time + room + 2) / 0.96) + 6);   // 2 px padding, a 4% gap, 6 px to spare
  await page.waitForTimeout(100);   // the size observer has decided by now: a check for no class would pass before it
  await expect(box).not.toHaveClass(/date-wrap/);
  await box.evaluate((e) => { e.querySelector('.hh').textContent = '10'; });
  await expect(box).toHaveClass(/date-wrap/);
});

for (const layout of ['stacked', 'side']) {
  test(`a second line never takes the height of the status line (${layout})`, async ({ page }) => {
    const box = await clock(page, { width: layout === 'side' ? 170 : 110, height: 300, options: { status: true, layout } });
    const seen = await box.evaluate(async (b) => {
      const status = b.querySelector('.status');
      status.textContent = 'Connected';
      const frame = () => new Promise((r) => requestAnimationFrame(() => setTimeout(r)));
      const out = [];
      for (let height = 300; height >= 82; height -= 3) {
        b.style.height = `${height}px`;
        await frame(); await frame();
        const s = status.getBoundingClientRect();
        const next = [...b.querySelectorAll('.date, .wx')].map((e) => e.getBoundingClientRect().top);
        out.push({ height, wrapped: /-wrap/.test(b.className), cut: status.scrollHeight > status.clientHeight + 1, over: next.some((top) => top < s.bottom - 1) });
      }
      return out;
    });
    expect(seen.some((x) => x.wrapped)).toBe(true);
    expect(seen.filter((x) => x.wrapped && (x.cut || x.over))).toEqual([]);
  });
}

test('a tick that changes no text does not measure', async ({ page }) => {
  await clock(page, { width: 150, height: 260 });
  const changes = await page.evaluate(async () => {
    let n = 0;
    const seen = new MutationObserver((l) => { n += l.length; });
    seen.observe(document.getElementById('fixture'), { attributes: true, attributeFilter: ['class'] });
    for (let i = 0; i < 5; i++) window.clockUpdate('tick');
    await Promise.resolve();
    seen.disconnect();
    return n;
  });
  expect(changes).toBe(0);
});

for (const [name, attrs, options] of [['by default', {}, {}], ['centered', {}, { align: 'center' }], ['right to left', { dir: 'rtl' }, {}],
  ['in the Terminal theme', { 'data-theme': 'terminal' }, {}], ['in the Depth theme', { 'data-theme': 'depth' }, {}], ['with a mono font', { 'data-font-style': 'mono' }, {}]]) {
  test(`side by side ${name}: the time beside the date and weather, all inside the card`, async ({ page }) => {
    const box = await clock(page, { width: 330, height: 120, options: { layout: 'side', ...options }, attrs });
    const [time, info] = [await box.locator('.clock').boundingBox(), await box.locator('.clock-info').boundingBox()];
    if (attrs.dir === 'rtl') expect(info.x + info.width).toBeLessThanOrEqual(time.x + 1);
    else expect(time.x + time.width).toBeLessThanOrEqual(info.x + 1);
    expect(time.y).toBeLessThan(info.y + info.height);
    expect(info.y).toBeLessThan(time.y + time.height);
    expect(await cut(box.locator('.date'))).toBe(false);
    await insideTheCard(box);
  });
}

test('side by side without a date and weather is the plain clock', async ({ page }) => {
  const box = await clock(page, { width: 330, height: 120, options: { layout: 'side', date: false, weather: false } });
  await expect(box).not.toHaveClass(/clock-side/);
  await expect(box.locator(':scope > .clock')).toHaveCount(1);
});
