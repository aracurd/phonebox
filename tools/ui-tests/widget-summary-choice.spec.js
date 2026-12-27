// A select option saved as a number (a hand-written or imported config: Quota ring's `limit: 0` instead of "0") must not
// break the Pages editor. The widget list's summary used to call `.split` on the raw value and throw, which left the
// whole page list empty and Save unusable.
const { test, expect } = require('@playwright/test');

const config = (limit) => ({
  display: { language: 'en', theme: 'default' },
  pages: [{ id: 'home', title: 'Home', widgets: [
    { id: 'ring', type: 'quotaring', x: 0, y: 0, w: 2, h: 3, options: { provider: 'claude', limit } },
  ] }],
});

async function open(page, cfg) {
  const errors = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await page.goto('/panel/style.css');
  await page.evaluate((c) => localStorage.setItem('pb-demo-config', JSON.stringify(c)), cfg);
  await page.goto('/settings/#pages');
  return errors;
}

for (const [label, limit, summary] of [['a number', 0, 'Claude · First'], ['a number matching the second choice', 1, 'Claude · Second'], ['the usual text', '0', 'Claude · First']]) {
  test(`a Quota ring whose limit is ${label} still lists with its summary`, async ({ page }) => {
    const errors = await open(page, config(limit));
    await expect(page.locator('.wb-in small', { hasText: summary })).toBeVisible();
    expect(errors).toEqual([]);
  });
}
