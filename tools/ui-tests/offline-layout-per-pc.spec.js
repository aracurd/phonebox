// A phone paired with several computers keeps the offline copy of the layout per computer (main.js storeKey): after a
// switch to a computer that does not answer, the panel shows that computer's own last layout, or the first-start one,
// never the previous computer's pages (whose web widgets and shortcuts lead to that other computer).
const { test, expect } = require('@playwright/test');

const config = (text) => ({
  night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' },
  pages: [{ id: 'one', title: 'One', enabled: true, widgets: [
    { id: 'n1', type: 'note', x: 0, y: 0, w: 6, h: 3, options: { text, color: '#fbbf24' } },
  ] }],
});

/** A stand-in app paired with Ubuntu and Windows. The test sets, in this origin's storage, which one is active
 * (test-active), which are still paired (test-paired) and whether the active one's agent answers (test-offline). */
function stubApp(page) {
  return page.addInitScript(() => {
    window.__phoneboxKey = 'k';
    const pcs = () => {
      const paired = (localStorage.getItem('test-paired') || 'ubuntu,windows').split(',');
      return [{ id: 'ubuntu', name: 'Ubuntu' }, { id: 'windows', name: 'Windows' }]
        .filter((p) => paired.includes(p.id))
        .map((p) => ({ ...p, active: p.id === localStorage.getItem('test-active') }));
    };
    window.Android = {
      pcs: (key) => (key === 'k' ? JSON.stringify(pcs()) : '[]'),
      battery: () => '{}', version: () => 'test', haptic() {}, buzz() {}, is24Hour: () => true,
      transport: () => (localStorage.getItem('test-offline') === '1' ? 'none' : 'wifi'),
    };
    // the active computer's agent does not answer: every call to it fails, as through the app's bridge then. The demo
    // puts its own fetch in place later, so this one wraps whatever is assigned.
    // The fetch underneath is the one in place when the page reads window.fetch: the demo keeps the first one it reads
    // for the requests it does not answer, and must not get its own handler back from it.
    let inner = window.fetch;
    Object.defineProperty(window, 'fetch', {
      configurable: true,
      get: () => {
        const under = inner;
        return (input, init) => (localStorage.getItem('test-offline') === '1' && String(typeof input === 'string' ? input : input.url).includes('/api/')
          ? Promise.reject(new TypeError('the computer does not answer'))
          : under(input, init));
      },
      set: (f) => { inner = f; },
    });
    // a full storage (test-full): a computer's copy can't be written
    const setItem = Storage.prototype.setItem;
    Storage.prototype.setItem = function (k, v) {
      if (this.getItem('test-full') === '1' && String(k).startsWith('cfg:')) throw new DOMException('full', 'QuotaExceededError');
      return setItem.call(this, k, v);
    };
  });
}

/** Sets storage keys (null removes one), then loads the panel, as the app does after selectPc. */
async function open(page, state, { clear = false } = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ state, clear }) => {
    if (clear) localStorage.clear();
    for (const [k, v] of Object.entries(state)) {
      if (v === null) localStorage.removeItem(k);
      else localStorage.setItem(k, typeof v === 'string' ? v : JSON.stringify(v));
    }
  }, { state, clear });
  await page.goto('/panel/');
  await expect(page.locator('#pager section.page')).not.toHaveCount(0); // one page: no dots to wait for
}

const copies = (page) => page.evaluate(() => Object.keys(localStorage).filter((k) => k === 'cfg' || k.startsWith('cfg:')).sort());
const note = (page) => page.locator('.note-t');
const offline = (page) => expect(page.locator('body')).toHaveClass(/\boffline\b/);

test.describe('in the app', () => {
  test.beforeEach(({ page }) => stubApp(page));

  test('switching to a computer that does not answer shows the first-start layout, not the previous computer\'s pages', async ({ page }) => {
    await open(page, { 'test-active': 'ubuntu', 'pb-demo-config': config('Ubuntu desktop') }, { clear: true });
    await expect(note(page)).toHaveText('Ubuntu desktop');
    await expect.poll(() => copies(page)).toEqual(['cfg:ubuntu']);

    await open(page, { 'test-active': 'windows', 'test-offline': '1' });
    await offline(page);
    await expect(page.locator('[data-wid="clock"]')).toHaveCount(1); // FALLBACK_PAGES
    await expect(note(page)).toHaveCount(0);
    expect(await copies(page)).toEqual(['cfg:ubuntu']);
  });

  test('each computer that does not answer shows its own last layout', async ({ page }) => {
    await open(page, { 'test-active': 'ubuntu', 'pb-demo-config': config('Ubuntu desktop') }, { clear: true });
    await expect(note(page)).toHaveText('Ubuntu desktop');
    await open(page, { 'test-active': 'windows', 'pb-demo-config': config('Windows desktop') });
    await expect(note(page)).toHaveText('Windows desktop');
    await expect.poll(() => copies(page)).toEqual(['cfg:ubuntu', 'cfg:windows']);

    await open(page, { 'test-active': 'ubuntu', 'test-offline': '1' });
    await offline(page);
    await expect(note(page)).toHaveText('Ubuntu desktop');
    await open(page, { 'test-active': 'windows' });
    await offline(page);
    await expect(note(page)).toHaveText('Windows desktop');
  });

  test('the single copy kept before goes to the computer active after the update, once', async ({ page }) => {
    await open(page, { 'test-active': 'windows', 'test-offline': '1', cfg: config('Before the update') }, { clear: true });
    await offline(page);
    await expect(note(page)).toHaveText('Before the update');
    expect(await copies(page)).toEqual(['cfg:windows']);

    await open(page, { 'test-active': 'ubuntu' }); // not copied to the other computer as well
    await offline(page);
    await expect(note(page)).toHaveCount(0);
    expect(await copies(page)).toEqual(['cfg:windows']);
  });

  test('the old copy stays when it can\'t be moved, and moves at the next start', async ({ page }) => {
    await open(page, { 'test-active': 'windows', 'test-offline': '1', 'test-full': '1', cfg: config('Before the update') }, { clear: true });
    await offline(page);
    expect(await copies(page)).toEqual(['cfg']);

    await open(page, { 'test-full': null });
    await expect(note(page)).toHaveText('Before the update');
    expect(await copies(page)).toEqual(['cfg:windows']);
  });

  test('the copy of a computer the phone no longer has goes at the next start', async ({ page }) => {
    await open(page, { 'test-active': 'ubuntu', 'test-offline': '1',
      'cfg:ubuntu': config('Ubuntu desktop'), 'cfg:windows': config('Windows desktop') }, { clear: true });
    await expect(note(page)).toHaveText('Ubuntu desktop');
    expect(await copies(page)).toEqual(['cfg:ubuntu', 'cfg:windows']);

    await open(page, { 'test-paired': 'ubuntu' }); // Windows forgotten
    await expect(note(page)).toHaveText('Ubuntu desktop');
    expect(await copies(page)).toEqual(['cfg:ubuntu']);
  });

  test('a computer made active without a reload (a USB cable) gets the next config under its own key', async ({ page }) => {
    await open(page, { 'test-active': 'ubuntu', 'pb-demo-config': config('Ubuntu desktop') }, { clear: true });
    await expect(note(page)).toHaveText('Ubuntu desktop');
    await page.evaluate(async (windows) => {
      localStorage.setItem('test-active', 'windows');
      localStorage.setItem('pb-demo-config', JSON.stringify(windows));
      await (await import('/panel/main.js')).loadConfig();
    }, config('Windows desktop'));
    await expect(note(page)).toHaveText('Windows desktop');
    const kept = await page.evaluate(() => ['ubuntu', 'windows'].map((id) => JSON.parse(localStorage.getItem('cfg:' + id)).pages[0].widgets[0].options.text));
    expect(kept).toEqual(['Ubuntu desktop', 'Windows desktop']);
  });

  test('a computer made active without a reload gets its own copy even when its layout is the same', async ({ page }) => {
    await open(page, { 'test-active': 'ubuntu', 'pb-demo-config': config('Same pages'), 'cfg:windows': config('Old Windows pages') }, { clear: true });
    await expect(note(page)).toHaveText('Same pages');
    const windows = await page.evaluate(async () => {
      localStorage.setItem('test-active', 'windows');
      await (await import('/panel/main.js')).loadConfig();
      return JSON.parse(localStorage.getItem('cfg:windows')).pages[0].widgets[0].options.text;
    });
    expect(windows).toBe('Same pages');
  });

  test('an answer that arrives after another computer became active is not kept under that computer', async ({ page }) => {
    await open(page, { 'test-active': 'ubuntu', 'pb-demo-config': config('Ubuntu desktop') }, { clear: true });
    await expect(note(page)).toHaveText('Ubuntu desktop');
    const kept = await page.evaluate(async (late) => {
      const panel = await import('/panel/main.js');
      const original = window.fetch;
      let answer;
      window.fetch = (url, ...rest) => (String(url).endsWith('/config') ? new Promise((resolve) => { answer = resolve; }) : original(url, ...rest));
      try {
        const pending = panel.loadConfig(); // asks Ubuntu
        localStorage.setItem('test-active', 'windows'); // a USB cable makes Windows active meanwhile
        answer(Response.json({ version: 99, config: late }));
        await pending;
      } finally {
        window.fetch = original;
      }
      return { windows: localStorage.getItem('cfg:windows'), ubuntu: JSON.parse(localStorage.getItem('cfg:ubuntu')).pages[0].widgets[0].options.text };
    }, config('The late answer'));
    expect(kept).toEqual({ windows: null, ubuntu: 'Ubuntu desktop' });
  });
});

test('outside the app the panel keeps one copy under cfg, as before', async ({ page }) => {
  await open(page, { 'pb-demo-config': config('Browser panel') }, { clear: true });
  await expect(note(page)).toHaveText('Browser panel');
  await expect.poll(() => copies(page)).toEqual(['cfg']);
});
