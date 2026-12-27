const { test, expect } = require('@playwright/test');

// A tap can click (Settings › Display › Tap sound): every tap that gives haptic feedback plays one short tone, at a
// third of the chimes' level. A sleeping audio output only wakes on the first tap, so no click plays late.
async function stubAudio(page, state = 'running') {
  await page.addInitScript((startState) => {
    window.__tones = [];
    const param = (set) => ({ setValueAtTime: set, linearRampToValueAtTime: set, exponentialRampToValueAtTime() {} });
    window.AudioContext = class {
      constructor() { this.currentTime = 0; this.state = startState; this.destination = {}; window.__audio = this; }
      resume() { this.state = 'running'; return Promise.resolve(); }
      suspend() { this.state = 'suspended'; return Promise.resolve(); }
      createGain() { const g = { peak: 0, connect() {} }; g.gain = param((v) => { g.peak = Math.max(g.peak, v); }); return g; }
      createOscillator() {
        const o = { freq: 0, gain: null, stop() {} };
        o.frequency = param((v) => { o.freq = v; });
        o.connect = (g) => { o.gain = g; };
        o.start = () => window.__tones.push({ freq: o.freq, peak: o.gain ? o.gain.peak : 0 });
        return o;
      }
    };
  }, state);
}

async function load(page, display, { night = { enabled: false }, state } = {}) {
  await stubAudio(page, state);
  await page.addInitScript(({ d, n }) => {
    const config = JSON.stringify({ night: n, rules: [], shortcuts: [], display: d, pages: [{ id: 'p', title: 'P', widgets: [] }] });
    localStorage.setItem('cfg', config);
    localStorage.setItem('pb-demo-config', config);
  }, { d: display, n: night });
  await page.goto('/panel/');
  await page.evaluate(() => import('/panel/main.js'));
}

const tap = (page) => page.evaluate(async () => { (await import('/panel/main.js')).haptic(); });
const tones = (page) => page.evaluate(() => window.__tones);

test('a tap stays silent by default', async ({ page }) => {
  await load(page, {});
  await tap(page);
  expect(await tones(page)).toEqual([]);
});

test('with tapSound on, a tap plays one short click at a third of the chimes\' level', async ({ page }) => {
  await load(page, { tapSound: true, finishSoundVolume: 75 });
  await tap(page);
  const t = await tones(page);
  expect(t).toHaveLength(1);
  expect(t[0].freq).toBe(1800);
  expect(t[0].peak).toBeCloseTo(0.1); // 75 % of the chimes' 0.4, divided by three
});

for (const value of ['true', 1, null]) test(`tapSound set to ${JSON.stringify(value)} stays silent`, async ({ page }) => {
  await load(page, { tapSound: value });
  await tap(page);
  expect(await tones(page)).toEqual([]);
});

test('a tap on a sleeping output only wakes it, and the next tap clicks', async ({ page }) => {
  await load(page, { tapSound: true }, { state: 'suspended' });
  await tap(page);
  expect(await tones(page)).toEqual([]);
  await expect.poll(() => page.evaluate(() => window.__audio && window.__audio.state)).toBe('running');
  await tap(page);
  expect(await tones(page)).toHaveLength(1);
});

test('a short sound right after a tap keeps the output awake for the tap\'s 20 s', async ({ page }) => {
  await page.clock.install();
  await load(page, { tapSound: true });
  await tap(page);
  expect(await tones(page)).toHaveLength(1);
  // a 0.1 s sound asks for the output for about a second more, far less than the tap's window
  await page.evaluate(async () => { (await import('/panel/main.js')).playSound(() => 0.1); });
  await page.clock.runFor(5000);
  expect(await page.evaluate(() => window.__audio.state), 'EXPECTED: still awake for the next tap').toBe('running');
  await page.clock.runFor(14000);
  expect(await page.evaluate(() => window.__audio.state), 'EXPECTED: still awake at 19 s').toBe('running');
  await page.clock.runFor(2000);
  expect(await page.evaluate(() => window.__audio.state), 'EXPECTED: asleep after the tap\'s window').toBe('suspended');
});

test('the night screen keeps taps silent', async ({ page }) => {
  const NOON = new Date(2026, 0, 1, 12, 0, 0).getTime();
  await page.clock.install({ time: NOON });
  await load(page, { tapSound: true }, { night: { enabled: true, start: '11:00', end: '13:00' } });
  await expect(page.locator('body')).toHaveClass(/night/);
  await tap(page);
  expect(await tones(page)).toEqual([]);
});
