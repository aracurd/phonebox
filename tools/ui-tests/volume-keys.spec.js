const { test, expect } = require('@playwright/test');

// #2521: a screen that never turns and has its volume keys on the other side can swap them. The app says "next" or
// "prev" for the key, already following the screen's rotation; the panel turns that round. Arrow keys stay as they are.
const PAGES = ['one', 'two', 'three'].map((id) => ({ id, title: id, widgets: [{ id: 'n-' + id, type: 'note', x: 0, y: 0, w: 12, h: 6, options: { text: id } }] }));

async function open(page, display) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ pages, display }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], pages, display: { idleReturnSec: 0, pageAnimation: 'none', ...display } }));
  }, { pages: PAGES, display });
  await page.goto('/panel/');
  await expect(page.locator('#dots i')).toHaveCount(3);
}
const shown = (page) => page.locator('#dots i').evaluateAll((d) => d.findIndex((x) => x.classList.contains('on')));

for (const [name, display, plus, minus] of [
  ['as the app says by default', {}, 2, 0],
  ['swapped when asked', { volumeKeysSwap: true }, 1, 0],
  ['not swapped by a value that is no true', { volumeKeysSwap: 'yes' }, 2, 0],
]) {
  test('the volume keys turn the pages ' + name, async ({ page }) => {
    await open(page, display);
    await page.evaluate(() => window.onAndroidKey('prev')); // "+" on the usual phone; from the first page back is the last one
    await expect.poll(() => shown(page)).toBe(plus);
    await page.evaluate(() => window.onAndroidKey('next'));
    await expect.poll(() => shown(page)).toBe(minus);
    await page.keyboard.press('ArrowRight');
    await expect.poll(() => shown(page)).toBe(1);
  });
}

test('Settings has the switch, and it is off', async ({ page }) => {
  await page.goto('/settings/');
  const box = page.locator('[data-bind="display.volumeKeysSwap"]');
  await expect(box).toHaveCount(1);
  await expect(box).not.toBeChecked();
});
