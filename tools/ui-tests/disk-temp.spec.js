const { test, expect } = require('@playwright/test');

// The disk temperature (#1630) on the Metric tile, Gauge and Chart, for the drive the Drive option picks (empty = the
// system drive), from pc.disks[].tempC in °C. The agent sends it only while a panel shows it, and only where it can
// tell the drive's own sensor: a drive without it says so.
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

const disks = [{ name: 'C:', usedGb: 612, totalGb: 1000, isSystem: true, tempC: 41.6 }, { name: 'D:', usedGb: 1450, totalGb: 2000, tempC: 74 },
  { name: 'E:', usedGb: 310, totalGb: 4000 }];

test('a tile shows the system drive\'s temperature, a gauge the picked drive\'s, hot in its colours', async ({ page }) => {
  await show(page, [
    { id: 't', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disktemp' } },
    { id: 'g', type: 'gauge', x: 3, y: 0, w: 2, h: 3, options: { metric: 'disktemp', drive: 'D:' } },
  ]);
  await report(page, disks);
  const tile = page.locator('.w-stat');
  await expect(tile.locator('.t-label')).toHaveText('DISK TEMP · C:');
  await expect(tile.locator('.t-val')).toContainText('42');
  await expect(tile.locator('.t-val')).toContainText('°C');
  const gauge = page.locator('.w-gauge');
  await expect(gauge.locator('.g-label')).toHaveText('DISK TEMP · D:');
  await expect(gauge.locator('.g-val')).toContainText('74');
  await expect.poll(() => gauge.locator('.g-dial').evaluate((e) => e.style.getPropertyValue('--qc'))).toBe('var(--err)'); // past 70 °C
});

test('a drive without a temperature says so, in °F where the panel shows °F', async ({ page }) => {
  await show(page, [
    { id: 'e', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disktemp', drive: 'E:' } },
    { id: 'c', type: 'stat', x: 3, y: 0, w: 3, h: 2, options: { metric: 'disktemp' } },
  ], { sensorTemperatureUnit: 'fahrenheit' });
  await report(page, disks);
  await expect(page.locator('.w-stat').nth(0).locator('.t-sub')).toHaveText('No temperature data');
  await expect(page.locator('.w-stat').nth(1).locator('.t-val')).toContainText('°F');
  await expect(page.locator('.w-stat').nth(1).locator('.t-val')).toContainText('107'); // 41.6 °C
});

test('a chart keeps a temperature history per drive, through a reading without one; it goes with the drive', async ({ page }) => {
  await show(page, [{ id: 'c', type: 'chart', x: 0, y: 0, w: 8, h: 3, options: { metrics: ['disktemp'] } }]);
  await expect(page.locator('.w-chart .s-label')).toHaveText('Disk temperature');
  const last = () => page.evaluate(async () => (await import('/panel/main.js')).hist['disktemp:C:']);
  await report(page, disks);
  expect((await last()).at(-1)).toBe(41.6);
  const before = (await last()).length;
  await report(page, [{ name: 'C:', usedGb: 612, totalGb: 1000, isSystem: true }]); // no temperature this time
  expect((await last()).length).toBe(before);
  await report(page, [{ name: 'D:', usedGb: 1450, totalGb: 2000, isSystem: true }]); // C: left the list
  expect(await last()).toBeUndefined();
});

test('the disk temperature is translated', async ({ page }) => {
  await show(page, [{ id: 'e', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disktemp', drive: 'E:' } }], { language: 'tr' });
  await expect(page.locator('.w-stat .t-sub')).toHaveText('Sıcaklık verisi yok'); // the demo's E: has none
});

test('the widget editor offers the disk temperature with the Drive picker, on the gauge too', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg && cfg.pages);
  await page.evaluate(() => {
    const p = curPage();
    p.widgets.push({ id: 'temp-test', type: 'gauge', x: 0, y: 0, w: 2, h: 3, options: { metric: 'ram' } });
    selWidget = p.widgets.length - 1;
    renderInspector();
  });
  const inspector = page.locator('#inspector');
  const field = (label) => inspector.locator('.field', { has: page.getByText(label, { exact: true }) }).locator('select');
  await expect(field('Drive')).toHaveCount(0);
  await field('Metric').selectOption('disktemp');
  await field('Drive').selectOption('D:');
  await expect.poll(() => page.evaluate(() => curPage().widgets[selWidget].options)).toMatchObject({ metric: 'disktemp', drive: 'D:' });
});
