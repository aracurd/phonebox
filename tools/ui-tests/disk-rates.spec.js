const { test, expect } = require('@playwright/test');

// Disk read and write speed (#1630) on the Metric tile and the Chart, for the drive the Drive option picks (empty = the
// system drive), from pc.disks[].readBps / writeBps. The agent sends them only while a panel shows them, and not on
// macOS: a drive without them says so.
async function show(page, widgets, display) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ widgets, display }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], ...(display ? { display } : {}),
      pages: [{ id: 'disks', title: 'Disks', widgets }] }));
  }, { widgets, display });
  await page.goto('/panel/');
  // the first state frame, which report() builds on
  await page.waitForFunction(async () => (await import('/panel/main.js')).D.state !== null);
}

const report = (page, disks) => page.evaluate(async (disks) => {
  const m = await import('/panel/main.js');
  m.applyState({ ...m.D.state, ts: Date.now() + 8000, pc: { ...m.D.state.pc, disks, seq: (m.D.state.pc.seq || 0) + 1000 } });
}, disks);

test('a tile shows the system drive\'s read speed like the network\'s, and the Drive option picks another', async ({ page }) => {
  await show(page, [
    { id: 'r', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'diskread' } },
    { id: 'w', type: 'stat', x: 3, y: 0, w: 3, h: 2, options: { metric: 'diskwrite', drive: 'D:' } },
  ]);
  await report(page, [{ name: 'C:', usedGb: 612, totalGb: 1000, isSystem: true, readBps: 12.5e6, writeBps: 1e6 },
    { name: 'D:', usedGb: 1450, totalGb: 2000, readBps: 0, writeBps: 3.2e6 }]);
  const [read, write] = [page.locator('.w-stat').nth(0), page.locator('.w-stat').nth(1)];
  await expect(read.locator('.t-label')).toHaveText('DISK READ · C:');
  await expect(read.locator('.t-val')).toContainText('12.5');
  await expect(read.locator('.t-val')).toContainText('MB/s');
  await expect(write.locator('.t-label')).toHaveText('DISK WRITE · D:');
  await expect(write.locator('.t-val')).toContainText('3.2');
});

test('a disk speed stays in bytes a second when the network speed is shown in bits', async ({ page }) => {
  await show(page, [
    { id: 'r', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'diskread' } },
    { id: 'n', type: 'stat', x: 3, y: 0, w: 3, h: 2, options: { metric: 'down' } },
  ], { networkSpeedUnit: 'bits' });
  await report(page, [{ name: 'C:', usedGb: 612, totalGb: 1000, isSystem: true, readBps: 12.5e6, writeBps: 1e6 }]);
  await expect(page.locator('.w-stat').nth(0).locator('.t-val')).toContainText('12.5');
  await expect(page.locator('.w-stat').nth(0).locator('.t-val')).toContainText('MB/s');
  await expect(page.locator('.w-stat').nth(1).locator('.t-val')).toContainText('bps'); // the network keeps its own unit
});

test('a drive the agent sends no speed for says so', async ({ page }) => {
  await show(page, [{ id: 'r', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'diskread' } }]);
  await report(page, [{ name: '/', usedGb: 10, totalGb: 100, isSystem: true }]);
  const tile = page.locator('.w-stat');
  await expect(tile.locator('.t-val b')).toHaveText('—');
  await expect(tile.locator('.t-sub')).toHaveText('No speed data');
});

test('a chart draws a drive\'s read and write speed', async ({ page }) => {
  await show(page, [{ id: 'c', type: 'chart', x: 0, y: 0, w: 8, h: 3, options: { metrics: ['diskread', 'diskwrite'] } }]);
  const chart = page.locator('.w-chart');
  await expect(chart.locator('.s-label')).toHaveText('Disk read · Disk write');
  // a history per drive and direction, as for used space: each holds its own direction's value
  await report(page, [{ name: 'C:', usedGb: 612, totalGb: 1000, isSystem: true, readBps: 7e6, writeBps: 3e6 }]);
  const last = (k) => page.evaluate(async (k) => (await import('/panel/main.js')).hist[k]?.at(-1), k);
  expect(await last('diskread:C:')).toBe(7e6);
  expect(await last('diskwrite:C:')).toBe(3e6);
  await expect(chart.locator('canvas')).toHaveCount(1);
});

test('a reading without a speed keeps the drive\'s speed history; it goes with the drive', async ({ page }) => {
  await show(page, [{ id: 'c', type: 'chart', x: 0, y: 0, w: 8, h: 3, options: { metrics: ['diskread'] } }]);
  const len = () => page.evaluate(async () => (await import('/panel/main.js')).hist['diskread:C:']?.length ?? -1);
  await report(page, [{ name: 'C:', usedGb: 612, totalGb: 1000, isSystem: true, readBps: 5e6, writeBps: 1e6 }]);
  const before = await len();
  expect(before).toBeGreaterThan(0);
  await report(page, [{ name: 'C:', usedGb: 612, totalGb: 1000, isSystem: true }]); // primed again: no speed this time
  expect(await len()).toBe(before);
  await report(page, [{ name: 'D:', usedGb: 1450, totalGb: 2000, isSystem: true }]); // C: left the list
  expect(await len()).toBe(-1);
});

test('the speed metrics are translated', async ({ page }) => {
  await show(page, [{ id: 'r', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'diskread', drive: 'E:' } }], { language: 'de' });
  await expect(page.locator('.w-stat .t-sub')).toHaveText('Keine Geschwindigkeitsdaten'); // the demo's E: has no speed
});

test('the widget editor offers the speeds, with the Drive picker', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg && cfg.pages);
  await page.evaluate(() => {
    const p = curPage();
    p.widgets.push({ id: 'rate-test', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'ram' } });
    selWidget = p.widgets.length - 1;
    renderInspector();
  });
  const inspector = page.locator('#inspector');
  const field = (label) => inspector.locator('.field', { has: page.getByText(label, { exact: true }) }).locator('select');
  await expect(field('Drive')).toHaveCount(0);
  await field('Metric').selectOption('diskwrite');
  await expect(field('Drive')).toHaveCount(1);
  await field('Drive').selectOption('D:');
  await expect.poll(() => page.evaluate(() => curPage().widgets[selWidget].options)).toMatchObject({ metric: 'diskwrite', drive: 'D:' });
});
