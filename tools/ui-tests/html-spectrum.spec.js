// A Custom HTML widget receives 48 audio spectrum band levels (0–100) at ~15 fps through window.phonebox only when
// its "Receive the audio spectrum" option is on, on an enabled page and visible on screen (#917).
const { test, expect } = require('@playwright/test');

const HTML = `<script>
  window.__frames = [];
  phonebox.on('spectrum', (bands) => { window.__frames.push(bands); });
</script>`;

async function open(page, pages, { spySpectrum = true, stubEmptySpectrum = false } = {}) {
  await page.addInitScript(({ config, spySpectrum, stubEmptySpectrum }) => {
    localStorage.setItem('pb-demo-config', config);
    if (!spySpectrum && !stubEmptySpectrum) return;
    window.__specAsks = 0;
    let inner = window.fetch;
    Object.defineProperty(window, 'fetch', {
      configurable: true,
      get: () => {
        const fallback = inner;
        return (input, init) => {
          const url = typeof input === 'string' ? input : input.url;
          if (url.includes('/api/spectrum')) {
            window.__specAsks++;
            if (stubEmptySpectrum) {
              return Promise.resolve(new Response(JSON.stringify({ shown: true, active: true, fps: 30, b: null }),
                { status: 200, headers: { 'Content-Type': 'application/json' } }));
            }
          }
          return fallback(input, init);
        };
      },
      set: (v) => { inner = v; },
    });
  }, {
    config: JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { idleReturnSec: 0 }, pages }),
    spySpectrum,
    stubEmptySpectrum,
  });
  await page.goto('/panel/');
}

async function frameOf(page, selector = 'iframe.html-frame') {
  const handle = await page.locator(selector).elementHandle();
  const frame = await handle.contentFrame();
  await expect.poll(() => frame.evaluate(() => typeof window.phonebox?.on)).toBe('function');
  return frame;
}

test('without the option a Custom HTML widget gets nothing and does not count toward capture', async ({ page }) => {
  await open(page, [{
    id: 'p1', title: 'One', enabled: true,
    widgets: [{ id: 'h0', type: 'html', x: 0, y: 0, w: 6, h: 4, options: { html: HTML } }],
  }]);
  const frame = await frameOf(page);
  await page.waitForTimeout(800);
  expect(await page.evaluate(() => window.__specAsks)).toBe(0);
  expect(await frame.evaluate(() => ({ frames: window.__frames.length, data: window.phonebox.data.spectrum }))).toEqual({
    frames: 0,
    data: undefined,
  });
});

test('even alongside an active Spectrum bars widget, Custom HTML without the option gets nothing', async ({ page }) => {
  await open(page, [{
    id: 'p1', title: 'One', enabled: true,
    widgets: [
      { id: 'sp', type: 'spectrum', x: 0, y: 0, w: 6, h: 3, options: {} },
      { id: 'h0', type: 'html', x: 6, y: 0, w: 6, h: 3, options: { html: HTML, spectrum: false } },
    ],
  }]);
  const frame = await frameOf(page);
  await expect.poll(() => page.evaluate(() => window.__specAsks)).toBeGreaterThan(2);
  await page.waitForTimeout(400);
  expect(await frame.evaluate(() => ({ frames: window.__frames.length, data: window.phonebox.data.spectrum }))).toEqual({
    frames: 0,
    data: undefined,
  });
});

test('with the option on, Custom HTML receives 48 band levels (0–100) from the demo agent', async ({ page }) => {
  await open(page, [{
    id: 'p1', title: 'One', enabled: true,
    widgets: [{ id: 'h1', type: 'html', x: 0, y: 0, w: 6, h: 4, options: { html: HTML, spectrum: true } }],
  }]);
  const frame = await frameOf(page);
  await expect.poll(() => frame.evaluate(() => window.__frames.length)).toBeGreaterThan(0);
  const sample = await frame.evaluate(() => ({
    frame: window.__frames[0],
    latest: window.phonebox.data.spectrum,
  }));
  expect(sample.frame).toHaveLength(48);
  expect(sample.frame.every((v) => typeof v === 'number' && v >= 0 && v <= 100)).toBe(true);
  expect(Array.isArray(sample.latest)).toBe(true);
  expect(sample.latest).toHaveLength(48);
});

test('frames arrive at about 15 a second even when the stream sends at 30 fps', async ({ page }) => {
  await page.clock.install();
  await open(page, [{
    id: 'p1', title: 'One', enabled: true,
    widgets: [{ id: 'h1', type: 'html', x: 0, y: 0, w: 6, h: 4, options: { html: HTML, spectrum: true } }],
  }], { stubEmptySpectrum: true });
  const frame = await frameOf(page);
  await page.clock.runFor(100);
  await frame.evaluate(() => { window.__frames = []; });

  const bands = Array.from({ length: 48 }, (_, i) => i * 2);
  for (let i = 0; i < 30; i++) {
    await page.evaluate((b) => window.dispatchEvent(new CustomEvent('phonebox-spectrum', { detail: { b } })), bands);
    await page.clock.runFor(33);
  }
  const received = await frame.evaluate(() => window.__frames.length);
  expect(received).toBeGreaterThanOrEqual(12);
  expect(received).toBeLessThanOrEqual(17);
});

test('pauses on another page and resumes when shown', async ({ page }) => {
  await open(page, [
    { id: 'one', title: 'One', enabled: true, widgets: [{ id: 'c', type: 'clock', x: 0, y: 0, w: 6, h: 4 }] },
    { id: 'two', title: 'Two', enabled: true, widgets: [{ id: 'h1', type: 'html', x: 0, y: 0, w: 6, h: 4, options: { html: HTML, spectrum: true } }] },
  ]);
  const frame = await frameOf(page, '[data-id="two"] iframe.html-frame');
  await page.waitForTimeout(700);
  expect(await page.evaluate(() => window.__specAsks)).toBe(0);
  expect(await frame.evaluate(() => window.__frames.length)).toBe(0);

  await page.evaluate(async () => (await import('/panel/main.js')).goPage(1, true));
  await expect.poll(() => frame.evaluate(() => window.__frames.length)).toBeGreaterThan(0);

  await page.evaluate(async () => (await import('/panel/main.js')).goPage(0, true));
  await page.waitForTimeout(300);
  const before = await page.evaluate(() => window.__specAsks);
  const framesBefore = await frame.evaluate(() => window.__frames.length);
  await page.waitForTimeout(800);
  expect(await page.evaluate(() => window.__specAsks)).toBe(before);
  expect(await frame.evaluate(() => window.__frames.length)).toBe(framesBefore);
});

test('pauses in a hidden Smart Stack card and resumes when that card is shown', async ({ page }) => {
  const stack = {
    id: 'st', type: 'stack', x: 0, y: 0, w: 12, h: 6,
    options: { interval: 0, widgets: [{ type: 'clock' }, { type: 'html', options: { html: HTML, spectrum: true } }] },
  };
  await open(page, [{ id: 'one', title: 'One', enabled: true, widgets: [stack] }]);
  const frame = await frameOf(page);
  await page.waitForTimeout(700);
  expect(await page.evaluate(() => window.__specAsks)).toBe(0);
  expect(await frame.evaluate(() => window.__frames.length)).toBe(0);

  await page.locator('.stack-dot').nth(1).click();
  await expect.poll(() => frame.evaluate(() => window.__frames.length)).toBeGreaterThan(0);

  await page.locator('.stack-dot').nth(0).click();
  await page.waitForTimeout(300);
  const before = await page.evaluate(() => window.__specAsks);
  const framesBefore = await frame.evaluate(() => window.__frames.length);
  await page.waitForTimeout(800);
  expect(await page.evaluate(() => window.__specAsks)).toBe(before);
  expect(await frame.evaluate(() => window.__frames.length)).toBe(framesBefore);
});

test('pauses under the night screen and resumes when it clears', async ({ page }) => {
  await open(page, [{
    id: 'one', title: 'One', enabled: true,
    widgets: [{ id: 'h1', type: 'html', x: 0, y: 0, w: 6, h: 4, options: { html: HTML, spectrum: true } }],
  }]);
  const frame = await frameOf(page);
  await expect.poll(() => frame.evaluate(() => window.__frames.length)).toBeGreaterThan(0);

  await page.evaluate(() => document.body.classList.add('night'));
  await page.waitForTimeout(300);
  const before = await page.evaluate(() => window.__specAsks);
  const framesBefore = await frame.evaluate(() => window.__frames.length);
  await page.evaluate(() => window.dispatchEvent(new CustomEvent('phonebox-spectrum', { detail: { b: Array(48).fill(80) } })));
  await page.waitForTimeout(800);
  expect(await page.evaluate(() => window.__specAsks)).toBe(before);
  expect(await frame.evaluate(() => window.__frames.length)).toBe(framesBefore);

  await page.evaluate(() => document.body.classList.remove('night'));
  await expect.poll(() => frame.evaluate(() => window.__frames.length)).toBeGreaterThan(framesBefore);
});

test('the Receive the audio spectrum option label is translated in all 24 languages', async ({ page }) => {
  await page.goto('/panel/');
  const gaps = await page.evaluate(() => {
    const { LANGUAGES, CATALOG } = window.PhoneBoxI18n;
    const key = 'Receive the audio spectrum';
    return LANGUAGES.filter(({ code }) => !CATALOG[code]?.[key]?.trim()
      || (code !== 'en' && CATALOG[code][key] === key)).map(({ code }) => code);
  });
  expect(gaps).toEqual([]);
});
