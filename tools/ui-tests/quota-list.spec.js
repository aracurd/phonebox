// The List layout of AI quotas and CodexBar: every card in one list that scrolls, instead of the grid of rotating
// cards. A card keeps its own height, so its footer (errors, balances, reset times) stays visible.
const { test, expect } = require('@playwright/test');

const NOW = Date.now();
const limit = (percent) => [{ label: '5-hour', percent, resetsAt: NOW + 3600_000, windowSec: 18000 }];
const QUOTAS = {
  providers: [
    { id: 'zai', name: 'Z.ai', plan: 'pro', updatedAt: NOW, limits: [{ label: '5-hour', percent: 42.5, resetsAt: NOW + 3600_000 }] },
    { id: 'zai@work', name: 'Z.ai · work', plan: 'pro', updatedAt: NOW, limits: [{ label: '5-hour', percent: 12, resetsAt: NOW + 3600_000 }] },
    { id: 'zai@home', name: 'Z.ai · home', plan: 'pro', updatedAt: NOW, limits: [{ label: '5-hour', percent: 77, resetsAt: NOW + 3600_000 }] },
    { id: 'codex', name: 'Codex', plan: 'Pro', updatedAt: NOW, limits: [{ label: 'Weekly', percent: 27, resetsAt: NOW + 3600_000 }] },
  ],
};

/** Keeps the panel from receiving quota data on its own: the demo answers the API in the browser, so its fetch is wrapped. */
async function blockQuotas(page) {
  await page.addInitScript(() => {
    const orig = window.fetch.bind(window);
    const isQuotas = (u) => String(u && u.url ? u.url : u).includes('/quotas');
    let wrapped = (u, o) => (isQuotas(u) ? Promise.reject(new Error('offline')) : orig(u, o));
    Object.defineProperty(window, 'fetch', {
      configurable: true,
      get: () => wrapped,
      set: (fn) => { wrapped = (u, o) => (isQuotas(u) ? Promise.reject(new Error('offline')) : fn(u, o)); },
    });
  });
}

/** A panel with one quotas or codexbar widget, the given options and quota data. */
async function panel(page, type, options, quotas = QUOTAS) {
  await blockQuotas(page);
  await page.goto('/panel/style.css');
  await page.evaluate(({ type, options }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { idleReturnSec: 0 },
      pages: [{ id: 'p', title: 'P', widgets: [{ id: 'w', x: 0, y: 0, w: 12, h: 6, type, options }] }] }));
  }, { type, options });
  await page.goto('/panel/');
  await expect(page.locator(`.w-${type}`)).toHaveCount(1);
  await page.evaluate(async (q) => {
    const { D, emit } = await import('/panel/main.js');
    D.quotas = q;
    emit('quotas');
  }, quotas === null ? undefined : quotas);
}

const cards = (page) => page.locator('.q-list .q-card:not(.q-overview-card)');

test('the list layout shows every card without rotating or paging', async ({ page }) => {
  await page.setViewportSize({ width: 780, height: 360 });
  await panel(page, 'quotas', { layout: 'list', providers: ['zai'], rotate: true, pageSize: 1 });
  await expect(page.locator('.w-quotas .q-list')).toHaveCount(1);
  await expect(cards(page)).toHaveCount(3);
  await expect(cards(page).locator('.q-name')).toHaveText(['Z.ai', 'Z.ai · work', 'Z.ai · home']);
  await expect(page.locator('.w-quotas .q-dots')).toHaveCount(0);
});

test('a list card is tall enough for its footer and an error stays visible', async ({ page }) => {
  await page.setViewportSize({ width: 780, height: 360 });
  const quotas = { providers: [
    { id: 'zai', name: 'Z.ai', plan: 'pro', updatedAt: NOW, error: 'Could not fetch quota (HTTP 500)', limits: limit(42) },
    { id: 'zai@four', name: 'Z.ai · four', plan: 'pro', updatedAt: NOW, limits: [1, 2, 3, 4].map((n) => ({ label: 'W' + n, percent: 20 * n, resetsAt: NOW + 3600_000 })) },
  ] };
  await panel(page, 'quotas', { layout: 'list', providers: ['zai'] }, quotas);
  await expect(cards(page)).toHaveCount(2);
  const heights = await cards(page).evaluateAll((els) => els.map((e) => e.getBoundingClientRect().height));
  expect(heights[0]).toBeGreaterThanOrEqual(200);
  expect(heights[1]).toBeGreaterThanOrEqual(262);
  await expect(cards(page).first().locator('.q-err')).toBeVisible();
  await expect(cards(page).first().locator('.q-err')).toHaveText('Could not fetch quota (HTTP 500)');
});

test('the Overview card in the list keeps its details and footer, and none of it is cut off (#1716)', async ({ page }) => {
  await page.setViewportSize({ width: 780, height: 360 });
  // the most the card shows: three subscriptions and two models
  const overview = { windowDays: 30, totalCost: 1234.56, currencyCode: 'USD', totalTokens: 987654321, updatedAt: NOW, providerCount: 3,
    subscriptions: [{ name: 'Claude Max', tokens: 543210000, cost: 812.3 }, { name: 'Codex Pro', tokens: 222000000, cost: 301.1 },
      { name: 'Z.ai Coding Plan', tokens: 99000000, cost: 121.16 }],
    topModels: [{ modelName: 'claude-opus-5-5', cost: 700.12 }, { modelName: 'gpt-5.5-codex', cost: 250.4 }] };
  await panel(page, 'quotas', { layout: 'list', showOverview: true, providers: ['zai'] }, { ...QUOTAS, overview });
  const card = page.locator('.w-quotas .q-list .q-overview-card');
  await expect(card).toHaveCount(1);
  // a 200px card has a content box of exactly 178px, which the query that drops them for a shorter card matched too
  await expect(card.locator('.q-details')).toBeVisible();
  await expect(card.locator('.q-detail')).toHaveCount(5);
  await expect(card.locator('.q-foot')).toBeVisible();
  const fit = await card.evaluate((el) => {
    const box = el.getBoundingClientRect(), cs = getComputedStyle(el);
    const inner = box.bottom - parseFloat(cs.paddingBottom) - parseFloat(cs.borderBottomWidth);
    const parts = [...el.children].map((k) => k.getBoundingClientRect());
    const hero = el.querySelector('.q-ov-hero').getBoundingClientRect();
    return {
      height: box.height,
      // the parts follow one another without overlapping, the last ends inside the card, the totals stay in their row
      inOrder: parts.every((r, i) => i === 0 || r.top >= parts[i - 1].bottom - 0.5),
      inside: parts[parts.length - 1].bottom <= inner + 0.5,
      totals: [...el.querySelectorAll('.q-ov-stat')].every((s) => s.getBoundingClientRect().bottom <= hero.bottom + 0.5),
    };
  });
  expect(fit).toEqual({ height: 200, inOrder: true, inside: true, totals: true });
});

test('the scroll position survives a redraw of the list', async ({ page }) => {
  await page.setViewportSize({ width: 780, height: 360 });
  const quotas = { providers: Array.from({ length: 6 }, (_, i) => ({
    id: i === 0 ? 'zai' : `zai@a${i}`, name: i === 0 ? 'Z.ai' : `Z.ai · a${i}`, plan: 'pro', updatedAt: NOW, limits: limit(10 + i),
  })) };
  await panel(page, 'quotas', { layout: 'list', providers: ['zai'] }, quotas);
  await expect(cards(page)).toHaveCount(6);
  const list = page.locator('.w-quotas .q-list');
  await cards(page).first().evaluate((el) => { window.__oldCard = el; });
  await list.evaluate((el) => { el.scrollTop = 60; });
  expect(await list.evaluate((el) => el.scrollTop)).toBeGreaterThan(0);
  // Change one figure so the list really redraws instead of short-circuiting on the same HTML.
  const next = JSON.parse(JSON.stringify(quotas));
  next.providers[0].limits[0].percent = 55;
  await page.evaluate(async (q) => {
    const { D, emit } = await import('/panel/main.js');
    D.quotas = q;
    emit('quotas');
  }, next);
  await expect(cards(page)).toHaveCount(6);
  await expect(cards(page).first().locator('.q-pct')).toContainText('55');
  expect(await page.evaluate(() => !!window.__oldCard && !window.__oldCard.isConnected)).toBe(true);
  expect(await list.evaluate((el) => el.scrollTop)).toBeGreaterThan(0);
});

test('the cards layout stays the default', async ({ page }) => {
  await page.setViewportSize({ width: 780, height: 360 });
  await panel(page, 'quotas', { providers: ['zai'] });
  await expect(page.locator('.w-quotas .q-grid')).toHaveCount(1);
  await expect(page.locator('.w-quotas .q-list')).toHaveCount(0);
});

test('CodexBar has the same list layout', async ({ page }) => {
  await page.setViewportSize({ width: 780, height: 360 });
  await panel(page, 'codexbar', { layout: 'list', providers: ['zai'] });
  await expect(page.locator('.w-codexbar .q-list')).toHaveCount(1);
  await expect(cards(page)).toHaveCount(3);
});

test('a quota update with the same figures keeps the cards on screen instead of drawing them again (#1976)', async ({ page }) => {
  await page.setViewportSize({ width: 780, height: 360 });
  await panel(page, 'codexbar', { providers: ['zai'], rotate: false });
  const card = page.locator('.w-codexbar .q-card:not(.q-overview-card)').first();
  await expect(card).toBeVisible();
  // a mark on the element itself, not an attribute (an attribute would change the HTML that is compared)
  await card.evaluate((el) => { window.__kept = el; });
  const kept = () => page.evaluate(() => !!window.__kept && window.__kept.isConnected);
  // the same data again, as the 30 s poll brings it: the card stays the same element
  await page.evaluate(async (q) => {
    const { D, emit } = await import('/panel/main.js');
    D.quotas = JSON.parse(JSON.stringify(q));
    emit('quotas');
  }, QUOTAS);
  expect(await kept()).toBe(true);
  // a changed figure draws the card again
  await page.evaluate(async (q) => {
    const { D, emit } = await import('/panel/main.js');
    const next = JSON.parse(JSON.stringify(q));
    next.providers[0].limits[0].percent = 90;
    D.quotas = next;
    emit('quotas');
  }, QUOTAS);
  await expect.poll(kept).toBe(false);
});

test('a 30-second tick with unchanged figures keeps the card element (#1976)', async ({ page }) => {
  await page.setViewportSize({ width: 780, height: 360 });
  // No updatedAt/resetsAt: the card's HTML does not depend on the clock, so the tick builds the same cards again.
  const quotas = { providers: [
    { id: 'zai', name: 'Z.ai', plan: 'pro', limits: [{ label: '5-hour', percent: 42.5 }] },
  ] };
  await panel(page, 'codexbar', { providers: ['zai'], rotate: false }, quotas);
  const card = page.locator('.w-codexbar .q-card:not(.q-overview-card)').first();
  await expect(card).toBeVisible();
  await card.evaluate((el) => { window.__kept = el; });
  const kept = () => page.evaluate(() => !!window.__kept && window.__kept.isConnected);
  await page.evaluate(async () => {
    const { emit } = await import('/panel/main.js');
    const realNow = Date.now;
    Date.now = () => realNow() + 31_000;
    try { emit('tick'); } finally { Date.now = realNow; }
  });
  expect(await kept()).toBe(true);
});
