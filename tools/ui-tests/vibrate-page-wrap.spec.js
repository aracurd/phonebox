// Vibrate on page wrap (#2246): display.vibratePageWrap (on by default) decides whether the jump from the last page to
// the first, and back, vibrates. Off, only that vibration goes: the Tap sound, the buttons' haptics and the page
// transition stay as they are, with Pages in a ring on or off.
const { test, expect } = require('@playwright/test');

test.use({ hasTouch: true });

const IDS = ['one', 'two', 'three', 'four'];
const PAGES = IDS.map((id) => ({ id, title: id, widgets: [{ id: 'n-' + id, type: 'note', x: 0, y: 0, w: 12, h: 6, options: { text: id } }] }));

async function open(page, display = {}) {
  await page.addInitScript(() => {
    // the phone's vibration (bridge.haptic), the Tap sound's click (one oscillator each) and the wrap slide
    window.__haptics = 0; window.__clicks = 0; window.__slides = 0;
    window.Android = { haptic() { window.__haptics++; }, version: () => '0.0.0', transport: () => 'usb' };
    const osc = AudioContext.prototype.createOscillator;
    AudioContext.prototype.createOscillator = function (...a) { window.__clicks++; return osc.apply(this, a); };
    const animate = Element.prototype.animate;
    Element.prototype.animate = function (...a) { if (this.id === 'pager') window.__slides++; return animate.apply(this, a); };
  });
  await page.goto('/panel/style.css');
  await page.evaluate(({ pages, display }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], pages,
      display: { idleReturnSec: 0, ...display },
    }));
  }, { pages: PAGES, display });
  await page.goto('/panel/');
  // a loaded machine boots the panel slowly: wait longer than the default 5 s
  await expect(page.locator('#dots i')).toHaveCount(IDS.length, { timeout: 20_000 });
  await expect(page.locator('body')).not.toHaveClass(/night/);
}

const activeDot = (page) => page.locator('#dots i').evaluateAll((d) => d.findIndex((x) => x.classList.contains('on')));
const counts = (page) => page.evaluate(() => ({ haptics: window.__haptics, clicks: window.__clicks, slides: window.__slides }));

// a real touch swipe, as ring-pages.spec.js does: dir -1 turns to the next page, 1 to the previous one
async function swipe(page, dir) {
  const cdp = await page.context().newCDPSession(page);
  const vp = page.viewportSize();
  const y = Math.round(vp.height / 2), from = vp.width * (dir < 0 ? 0.8 : 0.2), to = from + dir * vp.width * 0.6;
  const at = (x) => [{ x: Math.round(x), y, id: 1 }];
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: at(from) });
  for (let i = 1; i <= 8; i++) {
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: at(from + (to - from) * i / 8) });
    await page.waitForTimeout(16);
  }
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
  await cdp.detach();
}

// first page -> last page by a swipe to the right, and the last -> first by a swipe to the left
async function wrapBothWays(page) {
  await expect.poll(() => activeDot(page)).toBe(0);
  await swipe(page, 1);
  await expect.poll(() => activeDot(page)).toBe(3);
  await swipe(page, -1);
  await expect.poll(() => activeDot(page)).toBe(0);
}

test('on by default: each wrap vibrates, as today', async ({ page }) => {
  await open(page);
  await wrapBothWays(page);
  expect((await counts(page)).haptics).toBe(2);
});

test('off: the wrap is silent both ways, the slide still plays', async ({ page }) => {
  await open(page, { vibratePageWrap: false });
  await wrapBothWays(page);
  const c = await counts(page);
  expect(c.haptics).toBe(0);
  expect(c.slides).toBe(4); // the fade-and-slide wrap (#956), out and in, twice
});

test('off with Pages in a ring: still silent', async ({ page }) => {
  await open(page, { vibratePageWrap: false, ringPages: true });
  await wrapBothWays(page);
  expect((await counts(page)).haptics).toBe(0);
});

test('on with Pages in a ring: nothing wraps, so nothing vibrates', async ({ page }) => {
  await open(page, { ringPages: true });
  // by the panel's own page turn, which puts the ring in place first: a finger that is faster than the ring (a slow
  // machine) still wraps. ring-pages.spec.js covers real swipes.
  const turn = (dir) => page.evaluate(async (d) => (await import('/panel/main.js')).frameSwipe(d), dir);
  await expect.poll(() => activeDot(page)).toBe(0);
  await turn(-1);
  await expect.poll(() => activeDot(page)).toBe(3);
  await turn(1);
  await expect.poll(() => activeDot(page)).toBe(0);
  const c = await counts(page);
  expect(c.haptics).toBe(0);
  expect(c.slides).toBe(0);
});

test('off: the Tap sound still plays on the wrap', async ({ page }) => {
  await open(page, { vibratePageWrap: false, tapSound: true });
  await expect.poll(() => activeDot(page)).toBe(0);
  await swipe(page, 1);
  await expect.poll(() => activeDot(page)).toBe(3);
  await expect.poll(async () => (await counts(page)).clicks).toBeGreaterThan(0);
  expect((await counts(page)).haptics).toBe(0);
});

test('off: a button tap still vibrates', async ({ page }) => {
  await open(page, { vibratePageWrap: false });
  await page.locator('#dots .dot').nth(2).click();
  await expect.poll(() => activeDot(page)).toBe(2);
  expect((await counts(page)).haptics).toBeGreaterThan(0);
});
