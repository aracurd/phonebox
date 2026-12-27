const { test, expect } = require('@playwright/test');

// #2520: Listen to PC audio goes on after an interruption (widget option autoResume, off by default), and packets the
// network held back and sent all at once are not played on top of each other.
async function open(page, options, { second = false } = {}) {
  const deck = (id, o) => ({ id, title: id, widgets: [{ id: 'ears', type: 'pc-listen', x: 0, y: 0, w: 6, h: 4, options: o }] });
  await page.goto('/panel/style.css');
  await page.evaluate((pages) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [],
      display: { idleReturnSec: 0, minDwellSec: 0, switchCountdownSec: 0 }, pages }));
  }, second ? [deck('deck', options), deck('music', {})] : [deck('deck', options)]);
  await page.goto('/panel/');
  await page.evaluate(() => {
    // the clock of this output stands still, so what is scheduled can be compared exactly
    window.__starts = [];
    window.AudioContext = class {
      constructor() { this.currentTime = 10; this.destination = {}; }
      async resume() {}
      close() {}
      createBuffer(channels, frames, rate) { return { duration: frames / rate, getChannelData: () => new Float32Array(frames) }; }
      createBufferSource() { const s = { connect() {}, start: (at) => window.__starts.push([at, at + s.buffer.duration]) }; return s; }
    };
    window.__asked = 0; window.__answer = 200; window.__streams = [];
    const inner = window.fetch;
    window.fetch = (input, init) => {
      const url = new URL(typeof input === 'string' ? input : input.url, location.href);
      // a state answer would bring the panel back online at once
      if (window.__away && url.pathname.endsWith('/api/state')) return Promise.reject(new TypeError('network'));
      if (url.pathname.endsWith('/api/controls/listen')) {
        window.__asked++;
        if (window.__answer !== 200) return Promise.resolve(new Response('', { status: window.__answer }));
        const body = new ReadableStream({ start(c) { window.__streams.push(c); } });
        return Promise.resolve(new Response(body, { headers: { 'Content-Type': 'application/x-ndjson' } }));
      }
      if (url.pathname.endsWith('/api/controls/state')) return inner(input, init).then((r) => r.json()).then((d) =>
        new Response(JSON.stringify({ ...d, allowListening: true }), { headers: { 'Content-Type': 'application/json' } }));
      return inner(input, init);
    };
  });
}
const asked = (page) => page.evaluate(() => window.__asked);
const drop = (page) => page.evaluate(() => window.__streams.at(-1).error(new Error('network')));
const button = (page) => page.locator('section[data-id="deck"] .listen-body button').first();
const caption = (page) => page.locator('section[data-id="deck"] .deck-caption');
async function play(page) {
  await page.getByRole('button', { name: 'Listen', exact: true }).first().click();
  await expect.poll(() => page.evaluate(() => window.__streams.length)).toBe(1);
}

test('sound that arrives all at once is never played on top of itself', async ({ page }) => {
  await open(page, {});
  await play(page);
  const starts = await page.evaluate(async () => {
    const data = btoa(String.fromCharCode(...new Uint8Array(480 * 4).fill(1)));
    const packet = JSON.stringify({ rate: 48000, channels: 2, bits: 16, encoding: 'Pcm', data }) + '\n';
    window.__streams[0].enqueue(new TextEncoder().encode(packet.repeat(150))); // 1.5 s in 10 ms packets
    for (let i = 0; i < 50 && window.__starts.length < 45; i++) await new Promise((r) => setTimeout(r, 20));
    await new Promise((r) => setTimeout(r, 200));
    return window.__starts;
  });
  expect(starts.length).toBeGreaterThan(40);
  for (let i = 1; i < starts.length; i++) expect(starts[i][0]).toBeGreaterThanOrEqual(starts[i - 1][1] - 1e-9);
  expect(starts.at(-1)[1]).toBeLessThan(10.53); // and no more than about half a second waits
});

test('by default a stream that breaks off stays off', async ({ page }) => {
  await open(page, {});
  await play(page);
  await drop(page);
  await expect(button(page)).toHaveText('Listen');
  await page.waitForTimeout(2000);
  expect(await asked(page)).toBe(1);
});

test('with the option on, it starts again, shows that it waits, and the button ends the waiting', async ({ page }) => {
  await open(page, { autoResume: true });
  await play(page);
  await expect(caption(page)).toHaveText('Listening to computer audio');
  await page.evaluate(() => { window.__answer = 503; });
  await drop(page);
  await expect(caption(page)).toHaveText("Waiting for the computer's sound…");
  await expect(button(page)).toHaveText('Stop listening');
  await expect.poll(() => asked(page), { timeout: 8000 }).toBeGreaterThanOrEqual(2); // refused once: goes on waiting
  await page.evaluate(() => { window.__answer = 200; });
  await expect.poll(() => page.evaluate(() => window.__streams.length), { timeout: 8000 }).toBe(2);
  await expect(caption(page)).toHaveText('Listening to computer audio');
  await expect(page.locator('#toast')).not.toContainText('unavailable'); // no message for each try

  await page.evaluate(() => { window.__answer = 503; });
  await drop(page);
  await expect(caption(page)).toHaveText("Waiting for the computer's sound…");
  await button(page).click();
  await expect(button(page)).toHaveText('Listen');
  const before = await asked(page);
  await page.waitForTimeout(2500);
  expect(await asked(page)).toBe(before);
});

test('a refusal by the computer ends it', async ({ page }) => {
  await open(page, { autoResume: true });
  await play(page);
  await page.evaluate(() => { window.__answer = 403; });
  await drop(page);
  await expect.poll(() => asked(page), { timeout: 5000 }).toBe(2);
  await expect(button(page)).toHaveText('Listen');
  await page.waitForTimeout(2500);
  expect(await asked(page)).toBe(2);
});

test('a start that never played is no interruption', async ({ page }) => {
  await open(page, { autoResume: true });
  await page.evaluate(() => { window.__answer = 503; });
  await page.getByRole('button', { name: 'Listen', exact: true }).first().click();
  await expect.poll(() => asked(page)).toBe(1);
  await expect(button(page)).toHaveText('Listen');
  await page.waitForTimeout(1800);
  expect(await asked(page)).toBe(1);
});

test('without Keep playing, leaving the page ends the waiting too', async ({ page }) => {
  await open(page, { autoResume: true }, { second: true });
  await play(page);
  await page.evaluate(() => { window.__answer = 503; });
  await drop(page);
  await page.locator('#dots .dot').nth(1).click();
  await expect(button(page)).toHaveText('Listen');
  const before = await asked(page);
  await page.waitForTimeout(2000);
  expect(await asked(page)).toBe(before);
});

test('while the computer is away it waits, and asks as soon as it is back', async ({ page }) => {
  await open(page, { autoResume: true, keepPlaying: true });
  await play(page);
  await page.evaluate(async () => { window.__main = await import('/panel/main.js'); window.__away = true; window.__main.setOnline(false); });
  await drop(page);
  await page.waitForTimeout(2500);
  expect(await asked(page)).toBe(1);
  await expect(page.locator('.pb-listen-sign')).toContainText('Waiting');
  await page.evaluate(() => { window.__away = false; window.__main.setOnline(true); });
  await expect.poll(() => asked(page), { timeout: 2000 }).toBe(2);
});

// the options changed while it waits (Settings saved, the page rebuilt): the new ones count
async function change(page, options) {
  await page.evaluate(async (o) => {
    const c = JSON.parse(localStorage.getItem('pb-demo-config'));
    c.pages[0].widgets[0].options = o;
    localStorage.setItem('pb-demo-config', JSON.stringify(c));
    const main = await import('/panel/main.js');
    await main.loadConfig(true);
  }, options);
}

test('turning the option off while a try is on its way ends it', async ({ page }) => {
  await open(page, { autoResume: true });
  await play(page);
  await page.evaluate(() => {
    const now = window.fetch;
    window.fetch = (input, init) => {
      const url = new URL(typeof input === 'string' ? input : input.url, location.href);
      return url.pathname.endsWith('/api/controls/listen') ? new Promise((done) => { window.__let = () => done(now(input, init)); }) : now(input, init);
    };
  });
  await drop(page);
  await expect.poll(() => page.evaluate(() => typeof window.__let), { timeout: 5000 }).toBe('function');
  await change(page, {});
  await page.evaluate(() => window.__let());
  await expect(button(page)).toHaveText('Listen');
  await page.waitForTimeout(1500);
  expect(await page.evaluate(() => document.body.classList.contains('pb-listening'))).toBe(false);
});

test('turning Keep playing off while it waits counts for the page it is left on', async ({ page }) => {
  await open(page, { autoResume: true, keepPlaying: true }, { second: true });
  await play(page);
  await page.evaluate(() => { window.__answer = 503; });
  await drop(page);
  await expect(page.locator('.pb-listen-sign')).toBeVisible();
  await change(page, { autoResume: true });
  await expect(page.locator('.pb-listen-sign')).toBeHidden({ timeout: 3000 });
  await page.locator('#dots .dot').nth(1).click();
  await expect(button(page)).toHaveText('Listen');
});
