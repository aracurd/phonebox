const { test, expect } = require('@playwright/test');

// Any LibreHardwareMonitor sensor (#1345) on the Metric tile, Gauge and Chart, from pc.sensors; the picker in Settings.
const FAN = '/lpc/nct6798d/0/fan/1', TEMP = '/lpc/nct6798d/0/temperature/2';

async function show(page, widgets, display = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ widgets, display }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display: { language: 'en', ...display },
      pages: [{ id: 's', title: 'Sensors', widgets }] }));
  }, { widgets, display });
  await page.goto('/panel/');
}
/** Shows these sensors and returns the text of a selector, in one step: the demo sends a new state every second. */
const report = (page, sensors, selector) => page.evaluate(async ({ sensors, selector }) => {
  const m = await import('/panel/main.js');
  m.applyState({ ...m.D.state, ts: Date.now() + 8000, pc: { ...m.D.state.pc, sensors, seq: (m.D.state.pc.seq || 0) + 1000 } });
  return [...document.querySelectorAll(selector)].map((e) => e.textContent.trim());
}, { sensors, selector });

const fan = { id: FAN, name: 'CPU Fan', hardware: 'Nuvoton NCT6798D', value: 1450, unit: 'RPM' };
const temp = { id: TEMP, name: 'Water', hardware: 'Loop', value: 50, unit: '°C' };

test('a tile shows the picked sensor under its own name, with its unit', async ({ page }) => {
  await show(page, [
    { id: 'a', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'sensor', sensor: FAN } },
    { id: 'b', type: 'stat', x: 3, y: 0, w: 3, h: 2, options: { metric: 'sensor', sensor: TEMP } },
    { id: 'c', type: 'stat', x: 6, y: 0, w: 3, h: 2, options: { metric: 'sensor' } },
  ], { sensorTemperatureUnit: 'fahrenheit', networkSpeedUnit: 'bits' });
  await expect(page.locator('.w-stat .t-label').first()).toHaveText('CPU Fan');
  expect(await report(page, [temp, fan], '.w-stat .t-label')).toEqual(['CPU Fan', 'Water', 'SENSOR']);
  expect(await report(page, [temp, fan], '.w-stat .t-val')).toEqual(['1450RPM', '122°F', '—']);
  expect(await report(page, [temp, fan], '.w-stat .t-sub')).toEqual(['Nuvoton NCT6798D', 'Loop', 'Choose a sensor in Settings']);
  // small numbers keep two decimals, a transfer rate stays in bytes, whatever unit the network is shown in
  expect(await report(page, [{ ...fan, value: 1.248, unit: 'V' }, { ...temp, value: 2.5e6, unit: 'B/s' }], '.w-stat .t-val')).toEqual(['1.25V', '2.5MB/s', '—']);
  // gone: a dash, and its old values are not drawn when it comes back
  expect(await report(page, undefined, '.w-stat .t-val')).toEqual(['—', '—', '—']);
  const kept = await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    m.applyState({ ...m.D.state, ts: Date.now() + 9000, pc: { ...m.D.state.pc, sensors: [], seq: (m.D.state.pc.seq || 0) + 5000 } });
    return m.hist['sensor:/lpc/nct6798d/0/fan/1']?.length || 0;
  });
  expect(kept).toBe(0);
});

test('a gauge turns red on a hot sensor, never on a fast fan', async ({ page }) => {
  await show(page, [
    { id: 'a', type: 'gauge', x: 0, y: 0, w: 2, h: 3, options: { metric: 'sensor', sensor: FAN } },
    { id: 'b', type: 'gauge', x: 2, y: 0, w: 2, h: 3, options: { metric: 'sensor', sensor: TEMP } },
  ]);
  await expect(page.locator('.w-gauge .g-label').first()).toHaveText('CPU Fan');
  const colours = await page.evaluate(async (sensors) => {
    const m = await import('/panel/main.js');
    m.applyState({ ...m.D.state, ts: Date.now() + 9000, pc: { ...m.D.state.pc, sensors, seq: (m.D.state.pc.seq || 0) + 2000 } });
    return [...document.querySelectorAll('.w-gauge .g-dial')].map((e) => e.style.getPropertyValue('--qc'));
  }, [{ ...fan, value: 9000 }, { ...temp, value: 90 }]);
  expect(colours).toEqual(['var(--q)', 'var(--err)']);
});

test('a chart draws a sensor beside another series', async ({ page }) => {
  await show(page, [{ id: 'c', type: 'chart', x: 0, y: 0, w: 8, h: 3, options: { metrics: ['cpu', 'sensor'], sensor: FAN } }]);
  await expect(page.locator('.w-chart .multi').nth(1)).toContainText('CPU Fan');
  await expect(page.locator('.w-chart .multi').nth(1)).toContainText('RPM');
  await expect(page.locator('.w-chart .chart-missing')).toHaveCount(0);
});

const settings = async (page, sensor) => {
  await page.goto('/panel/style.css');
  await page.evaluate((sensor) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display: { language: 'en' },
      pages: [{ id: 's', title: 'Sensors', widgets: [{ id: 'a', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'sensor', sensor } }] }] }));
  }, sensor);
  await page.goto('/settings/');
};

test('the picker lists the sensors by hardware, searches them and saves the id', async ({ page }) => {
  await settings(page, '');
  await page.locator('#canvas .wb').first().click();
  const pick = page.locator('select', { has: page.locator('optgroup[label="Nuvoton NCT6798D"]') });
  await expect(pick.locator('option')).toHaveCount(5); // none, and the demo's four
  await page.getByRole('searchbox', { name: 'Search sensors' }).fill('nuvoton rpm');
  await expect(pick.locator('option')).toHaveCount(2);
  await pick.selectOption(FAN);
  await expect.poll(() => page.evaluate(() => cfg.pages[0].widgets[0].options.sensor)).toBe(FAN);
});

test('without LibreHardwareMonitor the picker says what to do and keeps the saved sensor', async ({ page }) => {
  await settings(page, FAN);
  await expect(page.locator('#canvas .wb').first()).toBeVisible();
  await page.evaluate(() => {
    const demo = window.fetch;
    window.fetch = (url, o) => (String(url).endsWith('/api/sensors') ? Promise.resolve(new Response('{"sensors":null}')) : demo(url, o));
  });
  await page.locator('#canvas .wb').first().click();
  await expect(page.getByText("LibreHardwareMonitor doesn't answer.")).toBeVisible();
  await expect(page.locator('select', { has: page.locator(`option[value="${FAN}"]`) })).toHaveValue(FAN);
});
