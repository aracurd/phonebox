const { test, expect } = require('@playwright/test');

const mouse = { name: 'Corsair Darkstar Wireless', level: 29, kind: 'mouse' };
const phone = { name: 'This phone', level: 100, kind: 'phone', charging: true };

async function showBatteries(page, devices, w, h) {
  await page.setViewportSize({ width: 800, height: 360 });
  await page.goto('/panel/style.css');
  await page.evaluate(() => localStorage.clear());
  await page.goto('/panel/');
  await page.evaluate(async ({ devices, w, h }) => {
    const demoFetch = window.fetch;
    window.fetch = (url, options) => new URL(url, location.href).pathname.endsWith('/api/batteries')
      ? Promise.resolve(Response.json({ devices })) : demoFetch(url, options);
    localStorage.setItem('pb-demo-config', JSON.stringify({
      display: { language: 'en' }, night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'battery-layout', title: 'Batteries', widgets: [
        { id: 'batteries', type: 'batteries', x: 0, y: 0, w, h, options: { phone: false } },
      ] }],
    }));
    await (await import('/panel/main.js')).loadConfig();
  }, { devices, w, h });
  const widget = page.locator('.w-batteries');
  await expect(widget.locator('.bt-row')).toHaveCount(devices.length);
  return widget;
}

test('an empty first battery response replaces the loading message when the phone is hidden', async ({ page }) => {
  const widget = await showBatteries(page, [], 4, 2);
  await expect(widget.locator('.bt-list')).toHaveText('No wireless devices report a battery level');
});

test('battery bars share their width and leave a small gap before the charging reading', async ({ page }) => {
  const widget = await showBatteries(page, [mouse, phone], 4, 2);
  const rows = widget.locator('.bt-row');
  const bars = widget.locator('.bt-bar');
  const bounds = await bars.evaluateAll(elements => elements.map(bar => {
    const rect = bar.getBoundingClientRect();
    return { left: rect.left, right: rect.right, width: rect.width };
  }));
  expect(bounds[0]).toEqual(bounds[1]);
  expect(bounds[1].width).toBeGreaterThan((await widget.locator('.bt-list').boundingBox()).width * 0.3);
  const charging = rows.nth(1).locator('.bt-pct');
  await expect(charging).toHaveText('100%');
  const bolt = charging.locator('svg');
  await expect(bolt).toBeInViewport({ ratio: 1 });
  const gap = (await bolt.boundingBox()).x - bounds[1].right;
  expect(gap).toBeGreaterThan(0);
  expect(gap).toBeLessThanOrEqual(12);

  await page.evaluate(() => { document.documentElement.dir = 'rtl'; });
  const rtlBolt = await bolt.boundingBox();
  const rtlGap = (await bars.nth(1).boundingBox()).x - (rtlBolt.x + rtlBolt.width);
  expect(rtlGap).toBeGreaterThan(0);
  expect(rtlGap).toBeLessThanOrEqual(12);

  const unplugged = await showBatteries(page, [mouse], 4, 2);
  await expect(unplugged.locator('.bt-pct svg')).toHaveCount(0);
  expect((await unplugged.locator('.bt-bar').boundingBox()).width).toBeGreaterThan(bounds[0].width);
});

test('a one-row battery tile shows a complete reading and scrolls to other devices', async ({ page }) => {
  const widget = await showBatteries(page, [phone, mouse, { name: 'Keyboard', level: 81, kind: 'keyboard' }], 3, 1);
  const rows = widget.locator('.bt-row');
  await expect(widget.locator('.w-title')).toBeInViewport({ ratio: 1 });
  await expect(rows.first()).toBeInViewport({ ratio: 1 });
  await expect(rows.first().locator('.bt-pct')).toHaveText('100%');
  await expect(rows.last()).not.toBeInViewport();
  const list = widget.locator('.bt-list');
  await expect(list).toHaveCSS('touch-action', 'pan-x pan-y');
  await list.hover();
  await page.mouse.wheel(0, 120);
  // The browser can round the maximum scroll offset to a whole CSS pixel.
  await expect.poll(() => rows.last().evaluate(row => {
    const { top, bottom } = row.getBoundingClientRect();
    const scrollport = row.parentElement.getBoundingClientRect();
    return Math.max(scrollport.top - top, bottom - scrollport.bottom);
  })).toBeLessThanOrEqual(1);
  await expect(rows.last().locator('.bt-pct')).toHaveText('81%');
});
