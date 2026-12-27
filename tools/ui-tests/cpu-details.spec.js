// CPU details (#1013): load, a bar per core and what else the computer reports; what it doesn't is left out, never 0.
const { test, expect } = require('@playwright/test');

async function show(page, pc, { w = 5, h = 6 } = {}) {
  await page.setViewportSize({ width: 780, height: 360 });
  await page.goto('/panel/style.css');
  await page.evaluate(([w, h]) => localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en', idleReturnSec: 0 },
    pages: [{ id: 'one', title: 'One', enabled: true, widgets: [{ id: 'c', type: 'cpu', x: 0, y: 0, w, h, options: {} }] }] })), [w, h]);
  await page.goto('/panel/');
  await expect(page.locator('.w-cpu')).toBeVisible();
  await expect(page.locator('.w-cpu .gd-big b')).not.toHaveText('');
  await page.evaluate(async (pc) => {
    const { D, emit } = await import('/panel/main.js');
    window.onAppPause(true); // the demo's own feed stays out of it
    D.state = { ...D.state, pc: { cpu: 12.4, cpuName: 'AMD Ryzen 9 7950X 16-Core Processor', ...pc } };
    emit('state');
  }, pc);
}
const FULL = { cpuTemp: 61, cpuPower: 84.4, cpuCoreMaxLoad: 77, cpuCoreVoltage: 1.2344, cpuCoresPower: 40.25,
  cpuCores: [{ number: 1, load: 50, clockMhz: 3200 }, { number: 2, load: 0, clockMhz: 5374 }, { number: 3, load: 100, clockMhz: 4000 }] };

test('everything the computer reports is shown, the fastest core as the clock', async ({ page }) => {
  await show(page, FULL);
  const card = page.locator('.w-cpu');
  await expect(card.locator('.s-name')).toHaveText('Ryzen 9 7950X');
  await expect(card.locator('.gd-big b')).toHaveText('12');
  await expect(card.locator('.cd-facts')).toHaveText('61°C · 84 W');
  expect(await card.locator('.cd-cores b').evaluateAll((els) => els.map((e) => e.style.height))).toEqual(['50%', '3%', '100%']);
  await expect(card.locator('.gd-rows .m-row')).toHaveText([/Highest core load\s*77%/, /Temperature\s*61°C/]);
  await expect(card.locator('.gd-chips .chip')).toHaveText(['5.37 GHz', '1.234 V', 'CPU cores power 40.3 W']);
});

test('a computer that reports the load alone shows the load alone', async ({ page }) => {
  await show(page, { cpuTemp: null, cpuPower: null, cpuCoreMaxLoad: null, cpuCoreVoltage: null, cpuCoresPower: null, cpuCores: null });
  const card = page.locator('.w-cpu');
  await expect(card.locator('.gd-big b')).toHaveText('12');
  await expect(card.locator('.cd-cores')).toBeHidden();
  await expect(card.locator('.meter, .chip')).toHaveCount(0);
  await expect(card.locator('.cd-facts')).toHaveText('');
});

test('128 threads still fit a narrow card', async ({ page }) => {
  await show(page, { ...FULL, cpuCores: Array.from({ length: 128 }, (_, i) => ({ number: i + 1, load: 50 })) }, { w: 3, h: 4 });
  const row = await page.locator('.cd-cores').boundingBox(), last = await page.locator('.cd-cores > i').last().boundingBox();
  expect(last.x + last.width).toBeLessThanOrEqual(row.x + row.width + 1);
  expect(last.width).toBeGreaterThan(0.5);
});

test('a low tile keeps the load and the bars inside it, and a double tap opens the table', async ({ page }) => {
  await show(page, FULL, { w: 3, h: 2 });
  const card = page.locator('.w-cpu'), box = await card.boundingBox(), bars = await card.locator('.cd-cores').boundingBox();
  await expect(card.locator('.gd-rows')).toBeHidden();
  expect(bars.height).toBeGreaterThan(15);
  expect(bars.y + bars.height).toBeLessThanOrEqual(box.y + box.height);
  await card.dblclick();
  await expect(page.locator('.cpu-core-row')).toHaveCount(4);
});
