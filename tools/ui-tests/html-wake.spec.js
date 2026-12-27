// A Custom HTML widget knows whether the computer answers, and may wake it when its option is on (#1511): only while the
// computer is away, with a real tap, and with the Wake button's own 10 seconds between two tries.
const { test, expect } = require('@playwright/test');

test.use({ hasTouch: true });

// like the other data, a value can arrive twice while the frame loads
const HTML = '<button id="b" style="width:100%;height:100%" onclick="phonebox.wake()">wake</button><script>window.seen=[];phonebox.on("online",function(v){if(seen[seen.length-1]!==v)seen.push(v)})</script>';

async function open(page, options) {
  await page.addInitScript(([html, options]) => {
    window.__phoneboxKey = 'k';
    window.__wakes = [];
    window.Android = { pcs: () => JSON.stringify([{ id: 'pc1', name: 'Desk', active: true }]), canWake: () => true, wakePc: (key, id) => { window.__wakes.push(id); console.log('woken'); return true; } };
    if (window.top === window) localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' },
      pages: [{ id: 'p', title: 'P', widgets: [{ id: 'h', type: 'html', x: 0, y: 1, w: 6, h: 5, options: { html, ...options } }] }] }));
  }, [HTML, options]);
  await page.goto('/panel/');
  const frame = await (await page.locator('iframe.html-frame').first().elementHandle()).contentFrame();
  await expect.poll(() => frame.evaluate(() => window.seen)).toEqual([true]);
  return frame;
}
const offline = (page) => page.evaluate(async () => {
  window.onAppPause(true);
  window.fetch = () => Promise.reject(new TypeError('the agent is not running'));
  (await import('/panel/main.js')).setOnline(false);
});
const wakes = (page) => page.evaluate(() => window.__wakes);

test('the page hears when the computer goes away, and a tap in it wakes it once', async ({ page }) => {
  const frame = await open(page, { wake: true });
  await frame.locator('#b').click();
  expect(await wakes(page)).toEqual([]); // the computer answers: nothing to wake
  await offline(page);
  await expect.poll(() => frame.evaluate(() => window.seen)).toEqual([true, false]);
  await frame.locator('#b').click();
  await expect.poll(() => wakes(page)).toEqual(['pc1']);
  await frame.locator('#b').click();
  await page.waitForTimeout(300);
  expect(await wakes(page)).toEqual(['pc1']); // the 10 seconds between two tries
  await expect(page.locator('#wake button')).toHaveText('Waking…'); // the panel's own button shows it too
});

// Playwright's evaluate() counts as a tap, for 5 seconds. So these two let the page call by itself after that time has
// passed, and hear of a wake through the console.
const heard = (page) => { const all = []; page.on('console', (m) => { if (m.text() === 'woken') all.push(1); }); return all; };
const callsLater = (frame) => frame.evaluate(() => { setTimeout(() => { parent.postMessage({ phonebox: 'touch' }, '*'); window.phonebox.wake(); }, 6000); });

test('a page that calls wake() by itself, and even claims a touch, wakes nothing', async ({ page }) => {
  const woken = heard(page);
  const frame = await open(page, { wake: true });
  await offline(page);
  await callsLater(frame);
  await page.waitForTimeout(12_500); // the call and the 6 seconds it waits
  expect(woken).toEqual([]);
});

test('a hold that asks before the finger lifts wakes the computer when it does', async ({ page }) => {
  const woken = heard(page);
  const frame = await open(page, { wake: true });
  const b = await page.locator('iframe.html-frame').boundingBox();
  const cdp = await page.context().newCDPSession(page);
  await frame.evaluate(() => { document.getElementById('b').onclick = null; });
  await offline(page);
  await callsLater(frame);
  await page.waitForTimeout(5500);
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x: Math.round(b.x + 60), y: Math.round(b.y + 60), id: 1 }] });
  await page.waitForTimeout(1500);
  expect(woken).toEqual([]);
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
  await expect.poll(() => woken.length).toBe(1);
});

test('a tap elsewhere on the panel does not let the page wake the computer, whatever the page claims', async ({ page }) => {
  const woken = heard(page);
  const frame = await open(page, { wake: true });
  await offline(page);
  await callsLater(frame); // it posts a touch of its own making first
  await page.waitForTimeout(5500);
  await page.touchscreen.tap(600, 200); // on the panel, beside the widget
  await page.waitForTimeout(7500);
  expect(woken).toEqual([]);
});

test('a tap in another widget does not answer this page\'s own call', async ({ page }) => {
  const woken = heard(page);
  await page.addInitScript(() => {
    if (window.top !== window) return;
    const set = Storage.prototype.setItem;
    Storage.prototype.setItem = function (k, v) {
      if (k === 'pb-demo-config' && !v.includes('"other"')) {
        const c = JSON.parse(v);
        c.pages[0].widgets.push({ id: 'other', type: 'html', x: 6, y: 1, w: 6, h: 5, options: { html: '<p>another page</p>' } });
        v = JSON.stringify(c);
      }
      return set.call(this, k, v);
    };
  });
  const frame = await open(page, { wake: true });
  await offline(page);
  await frame.evaluate(() => { setTimeout(() => window.phonebox.wake(), 6000); });
  await page.waitForTimeout(5500);
  const b = await page.locator('iframe.html-frame').nth(1).boundingBox();
  await page.touchscreen.tap(b.x + 60, b.y + 60);
  await page.waitForTimeout(7500);
  expect(woken).toEqual([]);
});

test('without the option a tap sends nothing', async ({ page }) => {
  const frame = await open(page, {});
  await offline(page);
  await frame.locator('#b').click();
  await page.waitForTimeout(300);
  expect(await wakes(page)).toEqual([]);
});
