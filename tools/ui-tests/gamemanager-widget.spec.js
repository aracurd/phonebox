// The GameManager widget: both rows from /api/gamemanager (stubbed here), tabs, a tap that asks the agent to start or open
// a game for this widget, a refused tap, covers that fail, and what it says before it is set up.
const { test, expect } = require('@playwright/test');

const id = (n) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;
const game = (n, name, extra = {}) => ({ id: id(n), name, cover: null, focus: null, addedAt: '2024-03-05T10:00:00Z', developer: 'Fold Studio', ...extra });
const ok = {
  state: 'ok', errorKind: null,
  continue: [game(1, 'Lantern Keep', { cover: id(1) }), game(2, 'Orbit Garden')],
  latest: [game(3, 'Copper Trails', { addedAt: new Date().toISOString() }), game(4, 'Paper Kingdoms'), game(5, 'Night Signal')],
};
const widget = (options = {}) => [{ id: 'gm', type: 'gamemanager', x: 0, y: 0, w: 12, h: 6, options }];
const config = (widgets) => ({ night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' }, pages: [{ id: 'one', title: 'One', widgets }] });

/** Replaces the agent's GameManager answers; the rest of the demo stays. `window.__play` is the answer to a tap. */
async function stub(page, value, play = { status: 200, body: { ok: true } }) {
  await page.addInitScript(([v, p]) => {
    window.__gm = v; window.__play = p; window.__posts = [];
    let real;
    Object.defineProperty(window, 'fetch', { configurable: true, get: () => async (url, init) => {
      const path = String(url?.url || url);
      const json = (body, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
      if (/\/api\/gamemanager\/cover/.test(path)) return new Response('', { status: 404 });
      if (/\/api\/gamemanager\/(play|open)/.test(path)) { window.__posts.push(path.replace(/^.*\/api/, '/api')); return json(window.__play.body, window.__play.status); }
      if (/\/api\/gamemanager(\?|$)/.test(path)) return json(window.__gm);
      return real(url, init);
    }, set: (f) => { real = f; } });
  }, [value, play]);
}

async function open(page, cfg) {
  await page.goto('/panel/');
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, cfg);
  await page.reload();
}
const row = (page, caption) => page.locator('.w-gamemanager .gml-row:visible').filter({ has: page.locator('.gml-cap', { hasText: caption }) });
const posts = (page) => page.evaluate(() => window.__posts);

test('both rows show the games with their names, the play icon and NEW', async ({ page }) => {
  await stub(page, ok);
  await open(page, config(widget()));
  await expect(row(page, 'Continue playing').locator('.gml-meta b')).toHaveText(['Lantern Keep', 'Orbit Garden']);
  await expect(row(page, 'Latest added').locator('.gml-meta b')).toHaveText(['Copper Trails', 'Paper Kingdoms', 'Night Signal']);
  await expect(row(page, 'Continue playing').locator('.gml-play')).toHaveCount(2);
  await expect(row(page, 'Latest added').locator('.gml-new')).toHaveCount(1);
  await expect(row(page, 'Latest added').locator('.gml-meta i').first()).toHaveText('Today');
  await expect(page.locator('.w-gamemanager .w-title')).toContainText('Games');
  // the cover could not be fetched: the initials stay
  await expect(row(page, 'Continue playing').locator('.gml-tile').first().locator('.gml-initials')).toHaveText('LK');
  // the art is really painted: another widget's class of the same name once made it transparent
  await expect(page.locator('.gml-art').first()).toHaveCSS('opacity', '1');
  await expect(row(page, 'Continue playing').locator('.gml-tile img')).toHaveCount(0);
  await expect(page.locator('.gml-tile').first()).toHaveAttribute('aria-label', 'Lantern Keep, start the game');
});

test('as tabs one row shows at a time, and a tab switches it', async ({ page }) => {
  await stub(page, ok);
  await open(page, config(widget({ rows: 'tabs' })));
  const names = page.locator('.w-gamemanager .gml-row:visible .gml-meta b');
  await expect(names).toHaveText(['Lantern Keep', 'Orbit Garden']);
  await page.locator('.gml-tab', { hasText: 'Latest added' }).click();
  await expect(names).toHaveText(['Copper Trails', 'Paper Kingdoms', 'Night Signal']);
  await expect(page.locator('.gml-tab.on')).toHaveText('Latest added');
});

test('a Continue tap asks the agent to start the game for this widget', async ({ page }) => {
  await stub(page, ok);
  await open(page, config(widget()));
  await page.locator('.gml-tile', { hasText: 'Orbit Garden' }).click();
  await expect.poll(() => posts(page)).toEqual([`/api/gamemanager/play?id=${id(2)}&widget=one%2Fgm`]);
  await expect(page.locator('#toast')).toContainText('Starting Orbit Garden');
});

test('with Latest taps set to nothing, a tap sends nothing', async ({ page }) => {
  await stub(page, ok);
  await open(page, config(widget({ tapLatest: 'none' })));
  await page.locator('.gml-tile', { hasText: 'Paper Kingdoms' }).click();
  await page.waitForTimeout(300);
  expect(await posts(page)).toEqual([]);
});

test('a refused tap says why', async ({ page }) => {
  await stub(page, ok, { status: 400, body: { error: 'no', code: 'notAllowed' } });
  await open(page, config(widget()));
  await page.locator('.gml-tile', { hasText: 'Copper Trails' }).click();
  await expect(page.locator('#toast')).toContainText("This widget's settings don't allow that");
});

test('ask first: the first tap arms the tile, the second starts the game', async ({ page }) => {
  await stub(page, ok);
  await open(page, config(widget({ confirm: true })));
  const tile = page.locator('.gml-tile', { hasText: 'Lantern Keep' });
  await tile.click();
  await expect(tile.locator('.gml-arm')).toBeVisible();
  expect(await posts(page)).toEqual([]);
  await tile.click();
  await expect.poll(() => posts(page)).toHaveLength(1);
});

test('before it is set up it says what is missing', async ({ page }) => {
  await stub(page, { state: 'setup', errorKind: null, continue: [], latest: [] });
  await open(page, config(widget()));
  await expect(page.locator('.w-gamemanager .gml-note')).toHaveText('Enter the API address and the API key in Settings › General › GameManager');
  await expect(page.locator('.gml-tile')).toHaveCount(0);
});

test('the demo shows the widget with its made-up games', async ({ page }) => {
  await open(page, { ...config(widget()), gameManager: { enabled: true, url: 'https://api.example', apiKey: 'demo' } });
  await expect(row(page, 'Continue playing').locator('.gml-tile')).toHaveCount(3);
  await expect(row(page, 'Latest added').locator('.gml-tile')).toHaveCount(4);
  if (process.env.GM_SHOT) await page.screenshot({ path: process.env.GM_SHOT });
});
