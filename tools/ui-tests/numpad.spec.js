const { test, expect } = require('@playwright/test');

// Numpad (#909): 17 keypad keys; the phone sends fixed ids and its widget, the agent (here the demo) presses the key.
async function layout(page, options, size = { w: 4, h: 5 }) {
  await page.goto('/panel/');
  await page.evaluate(({ options, size }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'test', title: 'Test', enabled: true, widgets: [{ id: 'np', type: 'numpad', x: 0, y: 0, w: size.w, h: size.h, options }] }] }));
  }, { options, size });
  await page.reload();
  await expect(page.locator('.w.np')).toBeVisible();
  // record what the widget posts, on top of the demo's own fetch (it answers in-page, so page.route doesn't see it)
  await page.evaluate(() => {
    window.__posts = [];
    const demo = window.fetch;
    window.fetch = (url, init) => {
      if (init && init.method === 'POST' && String(url).includes('/numpad/')) window.__posts.push(String(url).replace(/^.*\/numpad\//, ''));
      return demo(url, init);
    };
  });
}

test('numpad shows the 17 keys and sends their ids, in the order tapped', async ({ page }) => {
  const errors = []; page.on('pageerror', (e) => errors.push(String(e)));
  await layout(page, { control: true });
  await expect(page.locator('.np-key')).toHaveCount(17);
  await expect(page.locator('.np-note')).toHaveCount(0);
  for (const key of ['numlock', '7', 'add', '0', 'decimal', 'enter', 'divide', 'multiply', 'subtract']) await page.locator(`.np-key[data-key="${key}"]`).click();
  await expect.poll(() => page.evaluate(() => window.__posts)).toEqual(
    ['numlock', '7', 'add', '0', 'decimal', 'enter', 'divide', 'multiply', 'subtract'].map((k) => `${k}?widget=test%2Fnp`));
  expect(errors).toEqual([]);
});

test('numpad keys are laid out as on a keypad: + and Enter tall, 0 wide', async ({ page }) => {
  await layout(page, { control: true });
  const box = async (key) => page.locator(`.np-key[data-key="${key}"]`).boundingBox();
  const [seven, plus, one, enter, zero, dot] = await Promise.all(['7', 'add', '1', 'enter', '0', 'decimal'].map(box));
  expect(plus.height).toBeGreaterThan(seven.height * 1.8);
  expect(enter.height).toBeGreaterThan(one.height * 1.8);
  expect(zero.width).toBeGreaterThan(one.width * 1.8);
  expect(dot.x).toBeGreaterThan(zero.x + zero.width - 1);
  expect(enter.x).toBeGreaterThan(dot.x);
});

test('numpad sends nothing until the widget allows it', async ({ page }) => {
  await layout(page, {});
  await expect(page.locator('.np-note')).toContainText('Send keypad keys to the computer');
  await expect(page.locator('.np-key').first()).toBeDisabled();
  await page.locator('.np-key[data-key="5"]').click({ force: true });
  await page.waitForTimeout(300);
  expect(await page.evaluate(() => window.__posts)).toEqual([]);
});

test('numpad fits upright and in landscape', async ({ page }) => {
  for (const viewport of [{ width: 390, height: 844 }, { width: 844, height: 390 }]) {
    await page.setViewportSize(viewport);
    await layout(page, { control: true });
    const card = await page.locator('.w.np').boundingBox();
    for (const key of ['numlock', 'subtract', '0', 'decimal', 'enter']) {
      const b = await page.locator(`.np-key[data-key="${key}"]`).boundingBox();
      expect(b.height).toBeGreaterThan(8);
      expect(b.y + b.height).toBeLessThanOrEqual(card.y + card.height + 1);
      expect(b.x + b.width).toBeLessThanOrEqual(card.x + card.width + 1);
    }
  }
});

test('numpad stays usable at its smallest size', async ({ page }) => {
  await layout(page, { control: true }, { w: 2, h: 3 });
  for (const key of ['numlock', '0', 'enter']) await expect(page.locator(`.np-key[data-key="${key}"]`)).toBeVisible();
  const zero = await page.locator('.np-key[data-key="0"]').boundingBox();
  expect(zero.height).toBeGreaterThan(10);
  await page.locator('.np-key[data-key="0"]').click();
  await expect.poll(() => page.evaluate(() => window.__posts)).toEqual(['0?widget=test%2Fnp']);
});
