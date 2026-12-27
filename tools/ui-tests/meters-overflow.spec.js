const { test, expect } = require('@playwright/test');

// Memory & Disks with more rows than its card has height for (#2227): the RAM row used to be pushed up over the header.
async function meters(page, { width, height, disks }) {
  await page.goto('/panel/');
  await page.evaluate(async ({ width, height, disks }) => {
    const { D } = await import('/panel/main.js');
    const { W } = await import('/panel/registry.js');
    const box = document.createElement('section');
    box.id = 'fixture';
    box.className = 'w w-meters card';
    box.style.cssText = `position: fixed; z-index: 99; left: 0; top: 0; width: ${width}px; height: ${height}px`;
    document.body.append(box);
    const widget = W.meters.create(box, { o: {}, page: { id: 'f' }, w: { id: 'm' }, at: {} });
    const kept = D.state;
    D.state = { ...kept, pc: { ...(kept?.pc || {}), ramUsedGb: 20, ramTotalGb: 32, uptimeSec: 80040,
      gpus: [{ name: 'GPU', memUsedGb: 4, memTotalGb: 12 }],
      disks: disks.map((name) => ({ name, usedGb: 300, totalGb: 500 })) } };
    widget.update('state');
    D.state = kept;
  }, { width, height, disks });
  return page.locator('#fixture');
}
const edges = (box) => box.evaluate((b) => {
  const r = (e) => { const x = e.getBoundingClientRect(); return { top: x.top, bottom: x.bottom }; };
  const list = b.querySelector('.meters');
  return { head: r(b.querySelector('.s-head')), list: r(list), rows: [...list.children].map(r), scrolls: list.scrollHeight > list.clientHeight + 1 };
});

test('rows that do not fit start under the header, and the list scrolls to the last disk', async ({ page }) => {
  const box = await meters(page, { width: 150, height: 130, disks: ['C:', 'D:', 'E:', 'F:', 'G:', 'H:'] });
  const e = await edges(box);
  expect(e.scrolls).toBe(true);
  // This Chromium keeps overflowing space-evenly rows below the header by itself, an older WebView centres them over it:
  // the spread must not come from justify-content at all.
  expect(await box.locator('.meters').evaluate((l) => getComputedStyle(l).justifyContent)).toBe('normal');
  expect(e.rows[0].top).toBeGreaterThanOrEqual(e.head.bottom);
  expect(e.rows[0].top).toBeGreaterThanOrEqual(e.list.top - 0.5);
  await box.locator('.meters').hover();
  await page.mouse.wheel(0, 2000);
  await expect.poll(async () => { const now = await edges(box); return now.rows[now.rows.length - 1].bottom - now.list.bottom; }).toBeLessThanOrEqual(1);
});

test('rows that fit are spread evenly, as before', async ({ page }) => {
  const box = await meters(page, { width: 360, height: 260, disks: ['C:', 'D:'] });
  const e = await edges(box);
  expect(e.scrolls).toBe(false);
  const gaps = [e.rows[0].top - e.list.top, ...e.rows.slice(1).map((r, i) => r.top - e.rows[i].bottom - 6), e.list.bottom - e.rows[e.rows.length - 1].bottom];
  expect(gaps[0]).toBeGreaterThan(5);
  for (const g of gaps) expect(Math.abs(g - gaps[0])).toBeLessThanOrEqual(1);
});
