const { test, expect } = require('@playwright/test');

// The Pet's "Fill the screen" under a real finger (touch events through CDP): a swipe that starts on the pet turns the
// page instead of filling the screen, and the tap that shrinks it back does not land on the widget underneath.
test.use({ hasTouch: true });
const QUIET = { reactAi: false, reactPc: false, reactCi: false, reactMusic: false, reactQuota: false };
const FULL = { ...QUIET, look: 'screen', tap: 'fullscreen' };

async function layout(page, pages) {
  await page.goto('/panel/');
  await page.evaluate((pages) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], pages }));
  }, pages);
  await page.reload();
}

async function finger(page, from, to = from, steps = 10) {
  const cdp = await page.context().newCDPSession(page);
  const pt = (p) => [{ x: Math.round(p.x), y: Math.round(p.y), id: 1 }];
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: pt(from) });
  if (to !== from) {
    for (let i = 1; i <= steps; i++) {
      await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: pt({ x: from.x + (to.x - from.x) * i / steps, y: from.y + (to.y - from.y) * i / steps }) });
      await page.waitForTimeout(16);
    }
  }
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
  await cdp.detach();
}
const curPage = (page) => page.evaluate(async () => (await import('/panel/main.js')).curPage);

test('a swipe that starts on the pet turns the page and does not fill the screen', async ({ page }) => {
  await layout(page, [
    { id: 'one', title: 'One', enabled: true, widgets: [{ id: 'a', type: 'pet', x: 0, y: 0, w: 12, h: 6, options: FULL }] },
    { id: 'two', title: 'Two', enabled: true, widgets: [{ id: 'c', type: 'clock', x: 0, y: 0, w: 4, h: 2, options: {} }] },
  ]);
  const b = await page.locator('.w-pet .pet-screen').boundingBox();
  const y = b.y + b.height / 2;
  await finger(page, { x: b.x + b.width * 0.8, y }, { x: b.x + b.width * 0.15, y });
  await expect.poll(() => curPage(page)).toBe(1);
  await expect(page.locator('#petFull')).toBeHidden();
  await expect(page.locator('#petFull .pet-screen')).toHaveCount(0);
});

test('a tap fills the screen, and the tap that shrinks it back does not land on the widget underneath', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [
    { id: 'a', type: 'pet', x: 0, y: 0, w: 3, h: 3, options: FULL },
    { id: 'n', type: 'counter', x: 6, y: 0, w: 3, h: 4, options: {} },
  ] }]);
  const num = page.locator('.ct-n');
  await expect(num).toHaveText('0');
  const pb = await page.locator('.w-pet .pet-screen').boundingBox();
  await finger(page, { x: pb.x + pb.width / 2, y: pb.y + pb.height / 2 });
  await expect(page.locator('#petFull .pet-screen')).toHaveCount(1);
  // the counter's + is under the finger now, beneath the full screen pet
  const plus = await page.locator('.pomo-btns .pb.main').boundingBox();
  await finger(page, { x: plus.x + plus.width / 2, y: plus.y + plus.height / 2 });
  await expect(page.locator('#petFull')).toBeHidden();
  await expect(page.locator('.w-pet .pet-screen')).toHaveCount(1);
  await page.waitForTimeout(400);
  await expect(num).toHaveText('0');
});

test('a stack whose pet fills the screen reads nothing for its hidden cards on another page', async ({ page }) => {
  await layout(page, [
    { id: 'one', title: 'One', enabled: true, widgets: [{ id: 's', type: 'stack', x: 0, y: 0, w: 6, h: 4,
      options: { interval: 0, widgets: [{ id: 'pet', type: 'pet', options: FULL }, { id: 'pr', type: 'processes', options: {} }] } }] },
    { id: 'two', title: 'Two', enabled: true, widgets: [{ id: 'c', type: 'clock', x: 0, y: 0, w: 4, h: 2, options: {} }] },
  ]);
  const asks = await page.evaluate(() => {
    window.__procs = 0;
    const real = window.fetch;
    window.fetch = (...a) => { if (String(a[0]).includes('/api/procs')) window.__procs++; return real(...a); };
  }).then(() => () => page.evaluate(() => window.__procs));
  const needs = () => page.evaluate(async () => { const m = await import('/panel/main.js'); return ['state', 'procs'].map(m.pageOf); });
  await expect.poll(asks).toBeGreaterThan(0); // on its own page the stack's cards are kept up to date
  const b = await page.locator('.w-pet .pet-screen').boundingBox();
  await finger(page, { x: b.x + b.width / 2, y: b.y + b.height / 2 });
  await expect(page.locator('#petFull .pet-screen')).toHaveCount(1);
  await page.evaluate(async () => (await import('/panel/main.js')).goPage(1, true));
  await expect.poll(() => curPage(page)).toBe(1);
  expect(await needs()).toEqual([true, false]); // the pet still follows the computer
  const before = await asks();
  await page.waitForTimeout(5000); // more than two rounds of the process list
  expect(await asks()).toBe(before);
});
