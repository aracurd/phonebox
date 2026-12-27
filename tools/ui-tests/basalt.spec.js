// The Basalt widget over what the agent's poll delivers: the demo page does not serve /api/basalt, so the
// fixture below is the exact shape of the agent's /api/basalt answer (health + models + the /metrics parts).
const { test, expect } = require('@playwright/test');

const config = () => ({
  night: { enabled: false }, rules: [], shortcuts: [],
  display: { language: 'en' },
  pages: [{ id: 'one', title: 'One', widgets: [{ id: 'basalt', type: 'basalt', x: 0, y: 0, w: 4, h: 7, options: {} }] }],
});

async function open(page) {
  await page.goto('/panel/');
  await page.evaluate((c) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify(c));
  }, config());
  await page.reload();
  // The startup loader asks /api/basalt, which the demo does not serve: wait for its offline answer before a
  // fixture is injected, or that late answer could overwrite the fixture (same race llama-swap.spec.js guards).
  await expect(page.locator('.bs-list .empty')).toHaveText('Basalt is offline.');
}

async function basalt(page, d) {
  await page.evaluate(async (d) => {
    const { D, emit } = await import('/panel/main.js');
    D.basalt = d;
    emit('basalt');
  }, d);
}

// the shape the agent's monitor sends: /health + /v1/models + the parts of /metrics the card shows
const connected = {
  connected: true, error: null, status: 'ok',
  model: 'qwen4-35b-a3b', loaded: true, loading: false,
  maxContext: 262144, images: true,
  version: '0.10.0',
  state: 'decoding',
  tokS: 195.3,
  slots: { total: 5, active: 1, queueDepth: 0 },
  kv: { used: 91204, capacity: 756984 },
  totals: { requests: 7626, prompt: 648157577, reused: 602819499 },
  // the engine's recent decode-speed window: quiet, then the bursts of the last few requests
  history: [...Array(48).fill(0), 204, 222.3, 194.8, 177.7, 200.3, 206.2, 196.9, 0, 122.3, 201.3],
  // the expert map: 576 (layer, expert) slices, mostly VRAM with a few CPU ones; the last request's
  // lookups heat a handful of slices, the rest quiet (deterministic pseudo-random, like the real shape)
  experts: {
    total: 10240, slots: 5353,
    tier: Array.from({ length: 576 }, (_, i) => (i % 97 === 23 ? 2 : 0)),
    routed: Array.from({ length: 576 }, (_, i) => {
      const x = Math.sin(i * 12.9898) * 43758.5453;
      return (x - Math.floor(x)) * 40 + (i % 53 === 7 ? 160 : 0);
    }),
  },
  models: [
    { id: 'qwen4-35b-a3b', loaded: true, asleep: false, context: 262144, image: true },
    { id: 'Qwen3.5-27B-GGUF', loaded: false, asleep: true, context: 16384, image: false },
    { id: 'whisper-large-v3', loaded: false, asleep: false, context: 4096, image: false },
  ],
};

test('basalt shows the live speed, the engine state and its version', async ({ page }) => {
  await open(page);
  await basalt(page, connected);
  await expect(page.locator('.bs-hero-v')).toHaveText('195');
  // the state line carries the engine's version beside it, the way llama-swap shows its own
  await expect(page.locator('.w-sum')).toHaveText('Active · 0.10.0');
  // a decoding engine lights the dot
  await expect(page.locator('.bs-dot')).toHaveClass('bs-dot on');
  // the recent window is drawn as a sparkline, one point per sample
  await expect(page.locator('.bs-spark polyline')).toHaveCount(1);
});

test('basalt stretches the sparkline across the card however few samples the window holds', async ({ page }) => {
  await open(page);
  // a short window fills the whole viewBox instead of hugging its left edge
  await basalt(page, { ...connected, history: [10, 20, 15] });
  const xs = (await page.locator('.bs-spark polyline').getAttribute('points')).split(' ').map(p => Number(p.split(',')[0]));
  expect(xs[0]).toBe(0);
  expect(xs.at(-1)).toBe(59);
  // an empty window reads as one zero sample and draws as a flat line, which a lone point cannot
  await basalt(page, { ...connected, history: [] });
  expect(await page.locator('.bs-spark polyline').getAttribute('points')).toBe('0,19.0 59,19.0');
});

test('a page without the widget never asks the agent for basalt data', async ({ page }) => {
  // the demo simulates the agent inside fetch (demo.js patches window.fetch), so there is no network request
  // to count: D.basalt is set by loadBasalt alone, whether it holds anything is whether the engine was asked
  const asked = () => page.evaluate(async () => !!(await import('/panel/main.js')).D.basalt);
  const withWidgets = (widgets) => ({ night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' }, pages: [{ id: 'one', title: 'One', widgets }] });
  // the positive control: with the widget on the page the boot ask arrives (the demo does not serve it: offline)
  await page.goto('/panel/');
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, withWidgets(config().pages[0].widgets));
  await page.reload();
  await expect(page.locator('.bs-list .empty')).toHaveText('Basalt is offline.');
  expect(await asked()).toBe(true);
  // without it neither the boot nor a bridge refresh asks: every ask keeps the agent polling the engine
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, withWidgets([{ id: 'clock', type: 'clock', x: 0, y: 0, w: 4, h: 4, options: {} }]));
  await page.reload();
  await page.waitForTimeout(1200); // the boot asks (setOnline, then the config's first load) have their moment
  await page.evaluate(async () => { const { handleEvent } = await import('/panel/main.js'); handleEvent({ kind: 'refresh' }); });
  await page.waitForTimeout(300);
  expect(await asked()).toBe(false);
});

test('basalt goes offline and drops the connected display', async ({ page }) => {
  await open(page);
  await basalt(page, connected);
  await expect(page.locator('.bs-hero-v')).toHaveText('195');
  await basalt(page, { connected: false, error: 'offline' });
  await expect(page.locator('.bs-list .empty')).toHaveText('Basalt is offline.');
  // nothing of the connected state is left: no hero, no lit dot
  await expect(page.locator('.bs-hero')).toHaveCount(0);
  await expect(page.locator('.bs-dot')).toHaveClass('bs-dot off');
});

test('basalt with no address says to set the address, not offline', async ({ page }) => {
  await open(page);
  await basalt(page, { connected: false, configured: false });
  await expect(page.locator('.bs-list .empty')).toHaveText('Set the server address in Settings › General › Basalt.');
});

test('basalt says loading while the agent\'s first refresh has not finished', async ({ page }) => {
  await open(page);
  // an address whose first refresh has not finished yet (connected is false, no error) says loading
  await basalt(page, { connected: false, configured: true });
  await expect(page.locator('.bs-list .empty')).toHaveText('Loading…');
  // a failure says offline instead
  await basalt(page, { connected: false, error: 'timeout' });
  await expect(page.locator('.bs-list .empty')).toHaveText('Basalt is offline.');
});

test('basalt shows the slot, cache and request numbers with the compact formatting', async ({ page }) => {
  await open(page);
  await basalt(page, connected);
  await expect(page.locator('.bs-stat .bs-k')).toHaveText(['In flight', 'KV cache', 'Cache hit', 'Requests', 'Prompt tokens']);
  // 1 of 5 slots, no queue; the cache and the totals compact the way the card formats them
  await expect(page.locator('.bs-stat .bs-v')).toHaveText(['1 / 5', '91.2k / 757k', '93%', '7.6k', '648M']);
});

test('basalt draws the expert map, its held line and the legend', async ({ page }) => {
  await open(page);
  await basalt(page, connected);
  // one hex cell per (layer, expert) slice
  await expect(page.locator('.bs-exp-map polygon')).toHaveCount(576);
  await expect(page.locator('.bs-exp-held')).toHaveText('5.4k / 10.2k in VRAM');
  // the legend lists where the last request's lookups were served; the fixture's CPU share stays under 1%
  await expect(page.locator('.bs-leg-item')).toHaveText(['VRAM 99%']);
  // an engine that reports no expert map hides the block entirely
  await basalt(page, { ...connected, experts: null });
  await expect(page.locator('.bs-exp')).toBeHidden();
});

test('basalt lists every model with its state', async ({ page }) => {
  await open(page);
  await basalt(page, connected);
  await expect(page.locator('.bs-model-row')).toHaveCount(3);
  await expect(page.locator('.bs-mid')).toHaveText(['qwen4-35b-a3b', 'Qwen3.5-27B-GGUF', 'whisper-large-v3']);
  await expect(page.locator('.bs-mstate')).toHaveText(['loaded', 'asleep', 'unloaded']);
  await expect(page.locator('.bs-mdot').nth(0)).toHaveClass('bs-mdot loaded');
  await expect(page.locator('.bs-mdot').nth(1)).toHaveClass('bs-mdot asleep');
  // a poll without a model list hides the block
  await basalt(page, { ...connected, models: [] });
  await expect(page.locator('.bs-models')).toBeHidden();
});