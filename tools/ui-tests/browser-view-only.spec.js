// Settings › Wi-Fi & Tailscale › Browser panel: choosing view only before pairing a browser, the badge in the list of
// paired browsers, and switching one without pairing it again. The agent's answers are stood in for here; what the agent
// does with the choice is tested on its side (BrowserPanelTests).
const { test, expect } = require('@playwright/test');

async function open(page, language = 'en') {
  await page.goto('/settings/');
  await page.evaluate(async (language) => {
    const cfg = await (await fetch('/api/settings')).json();
    cfg.display = { ...cfg.display, language };
    await fetch('/api/settings', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(cfg) });
  }, language);
  await page.goto('/settings/#general');
  await page.reload();
  await expect(page.locator('html')).toHaveAttribute('lang', language);
  await expect(page.locator('#browserAdd')).toBeVisible();
  // the agent's browser list and pairing, answered by the page itself, with every request recorded
  await page.evaluate(() => {
    window.__asked = [];
    window.__browsers = [
      { id: 'a1', name: 'Kitchen tablet', created: Date.now() - 86400000, lastSeen: Date.now() - 120000, viewOnly: true },
      { id: 'b2', name: 'Desk laptop', created: Date.now() - 86400000, lastSeen: Date.now() - 60000, viewOnly: false },
    ];
    const real = window.fetch.bind(window);
    window.fetch = (url, init) => {
      const u = String(url);
      if (!u.startsWith('/api/browsers')) return real(url, init);
      const method = (init && init.method) || 'GET';
      window.__asked.push(method + ' ' + u);
      const json = (o) => Promise.resolve(new Response(JSON.stringify(o), { headers: { 'Content-Type': 'application/json' } }));
      // like the agent: the list is read, everything else here is a POST
      if (method !== (u === '/api/browsers' ? 'GET' : 'POST')) return Promise.resolve(new Response('', { status: 405 }));
      const m = u.match(/^\/api\/browsers\/(\w+)\/access\?viewOnly=(true|false)$/);
      if (m) {
        const saved = window.__saved !== false;
        Object.assign(window.__browsers.find((b) => b.id === m[1]), { viewOnly: m[2] === 'true', accessUnsaved: !saved });
        return json({ saved });
      }
      if (u.startsWith('/api/browsers/start')) return json({ enabled: true, code: 'ABCD-1234', expiresAt: Date.now() + 300000, attempt: 1, claims: 0, urls: ['https://192.0.2.1:8767/panel/'], qr: null, check: '00' });
      return json({ claims: 0, browsers: window.__browsers });
    };
  });
  await page.evaluate(() => loadBrowsers());
}

test('the list says which browsers are view only and offers the other choice', async ({ page }) => {
  await open(page);
  const list = page.locator('#browserList');
  const rows = list.locator('.row');
  await expect(rows).toHaveCount(2);
  await expect(rows.nth(0)).toContainText('Kitchen tablet');
  await expect(rows.nth(0)).toContainText('View only');
  await expect(rows.nth(0).locator('button').first()).toHaveText('Allow control');
  await expect(rows.nth(1)).not.toContainText('View only');
  await expect(rows.nth(1).locator('button').first()).toHaveText('Make view only');
});

test('a paired browser changes access without pairing again', async ({ page }) => {
  await open(page);
  const desk = page.locator('#browserList .row', { hasText: 'Desk laptop' });
  await desk.getByRole('button', { name: 'Make view only' }).click();
  await expect(page.locator('#browserList .row', { hasText: 'Desk laptop' })).toContainText('View only');
  expect(await page.evaluate(() => window.__asked)).toContain('POST /api/browsers/b2/access?viewOnly=true');
  await page.locator('#browserList .row', { hasText: 'Desk laptop' }).getByRole('button', { name: 'Allow control' }).click();
  await expect(page.locator('#browserList .row', { hasText: 'Desk laptop' })).not.toContainText('View only');
  expect(await page.evaluate(() => window.__asked)).toContain('POST /api/browsers/b2/access?viewOnly=false');
});

test('the new browser is started as view only or as full control by the choice beside the button', async ({ page }) => {
  await open(page);
  const starts = () => page.evaluate(() => window.__asked.filter((u) => u.includes('/api/browsers/start')));
  await expect(page.locator('#browserAccess')).toHaveValue('full');
  await page.locator('#browserAccess').selectOption('view');
  await page.locator('#browserAdd').click();
  await expect(page.locator('#browserCode')).toBeVisible();
  expect(await starts()).toEqual(['POST /api/browsers/start?viewOnly=true']);
  // the choice was for that one browser: the next one starts as full control again
  await expect(page.locator('#browserAccess')).toHaveValue('full');
  await page.evaluate(() => closeModal());
  await page.locator('#browserAdd').click();
  await expect.poll(starts).toEqual(['POST /api/browsers/start?viewOnly=true', 'POST /api/browsers/start?viewOnly=false']);
});

test('a change the agent could not save says so and can be saved again as it is', async ({ page }) => {
  await open(page);
  await page.evaluate(() => { window.__saved = false; });
  await page.locator('#browserList .row', { hasText: 'Desk laptop' }).getByRole('button', { name: 'Make view only' }).click();
  await expect(page.getByText('it could not be saved')).toBeVisible();
  await expect(page.locator('#browserList .row', { hasText: 'Desk laptop' })).toContainText('View only'); // it does hold now
  // the same change is one tap away, without giving full control first
  await page.evaluate(() => { window.__saved = true; window.__asked = []; });
  await page.locator('#browserList .row', { hasText: 'Desk laptop' }).getByRole('button', { name: 'Save again' }).click();
  await expect(page.getByRole('button', { name: 'Save again' })).toHaveCount(0);
  await expect(page.locator('#browserList .row', { hasText: 'Desk laptop' })).toContainText('View only');
  expect(await page.evaluate(() => window.__asked)).toEqual(['POST /api/browsers/b2/access?viewOnly=true', 'GET /api/browsers']);
});

test('the choice is translated', async ({ page }) => {
  await open(page, 'de');
  await expect(page.locator('#browserAccess option').nth(1)).toHaveText('Nur ansehen');
  await expect(page.locator('#browserList .row').first()).toContainText('Nur ansehen');
});
