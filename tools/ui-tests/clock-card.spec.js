// The clocks have no card of their own, so a theme's card look passed them by. Card background gives them one (#2466).
const { test, expect } = require('@playwright/test');

async function open(page, theme, widgets) {
  await page.setViewportSize({ width: 900, height: 420 });
  await page.goto('/panel/style.css');
  await page.evaluate(([theme, widgets]) => localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], display: { theme, idleReturnSec: 0 },
    pages: [{ id: 'p', title: 'P', enabled: true, widgets: widgets.map((w, i) => ({ id: 'w' + i, x: (i % 3) * 4, y: Math.floor(i / 3) * 3, w: 4, h: 3, ...w })) }] })), [theme, widgets]);
  await page.goto('/panel/');
  await expect(page.locator('[data-wid="w0"]')).toBeVisible();
}
const look = (page, id) => page.locator(`[data-wid="${id}"]`).evaluate((el) => { const s = getComputedStyle(el); return [s.backgroundColor, s.backgroundImage, s.boxShadow, s.borderTopColor, s.borderTopLeftRadius]; });

test('without the option the clocks stay as they were', async ({ page }) => {
  await open(page, 'default', [{ type: 'clock' }, { type: 'analog' }, { type: 'wordclock' }]);
  for (const id of ['w0', 'w1', 'w2']) {
    await expect(page.locator(`[data-wid="${id}"]`)).toHaveClass(/\bbare\b/);
    expect((await look(page, id))[0]).toBe('rgba(0, 0, 0, 0)');
  }
});

for (const theme of ['default', 'depth', 'neumorphism', 'white']) {
  test(`with it they look like the other cards in ${theme}`, async ({ page }) => {
    await open(page, theme, [{ type: 'weather' }, { type: 'analog', options: { card: true } }, { type: 'wordclock', options: { card: true } }]);
    const card = await look(page, 'w0');
    expect(await look(page, 'w1')).toEqual(card);
    expect(await look(page, 'w2')).toEqual(card);
    await open(page, theme, [{ type: 'media' }, { type: 'clock', options: { card: true } }]);
    expect(await look(page, 'w1')).toEqual(await look(page, 'w0'));
  });
}

test('a centred clock keeps its date in the middle, also inside a Smart Stack', async ({ page }) => {
  await open(page, 'default', [{ type: 'clock', w: 6, options: { card: true, align: 'center', weather: false } },
    { type: 'stack', x: 6, w: 6, options: { interval: 0, widgets: [{ type: 'clock', enabled: true, options: { card: true } }] } }]);
  const [card, date] = await page.locator('[data-wid="w0"]').evaluate((el) => {
    const r = document.createRange(); r.selectNodeContents(el.querySelector('.date'));
    return [el, r].map((x) => { const b = x.getBoundingClientRect(); return b.left + b.width / 2; });
  });
  expect(Math.abs(card - date)).toBeLessThan(3);
  await expect(page.locator('[data-wid="w1"] .w-clock')).toHaveClass(/\bcard bare-card\b/);
});
