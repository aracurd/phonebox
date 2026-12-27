const { test, expect } = require('@playwright/test');
const fs = require('fs');
const path = require('path');

// The browser panel (#41): the panel in a plain browser, served by the agent on its Wi-Fi port. The demo site loads
// demo.js first, which this panel mode leaves alone, so these tests serve the panel's own index.html (no demo) and
// answer its API calls here, the way the agent would.
const WWW = path.resolve(__dirname, '..', '..', 'android', 'app', 'src', 'main', 'assets', 'www');
const rawIndex = fs.readFileSync(path.join(WWW, 'index.html'), 'utf-8');

const config = (widgets) => ({ night: { enabled: false }, shortcuts: [{ id: 'calc', label: 'Calculator', cmd: 'calc.exe', icon: '🧮' }],
  pages: [{ id: 'test', title: 'Test', enabled: true, widgets }] });

/** Opens /panel/ as a browser on another device would: the panel's own page, the agent's answers from `api`. */
async function open(page, { session = 200, widgets = [], wakeLock = true, viewOnly = false } = {}) {
  const calls = { wake: 0, claims: [], runs: 0, viewOnly };
  await page.exposeFunction('__pbWakeRequested', () => { calls.wake++; });
  await page.addInitScript((stub) => {
    if (!stub) return;
    Object.defineProperty(navigator, 'wakeLock', { configurable: true, value: {
      request: async (type) => { window.__pbWakeRequested(type); return { released: false, addEventListener() {}, release: async () => {} }; },
    } });
  }, wakeLock);
  await page.route(/\/panel\/(\?.*)?$/, (route) => route.fulfill({ status: 200, contentType: 'text/html; charset=utf-8', body: rawIndex }));
  await page.route('**/agent/api/**', async (route) => {
    const url = new URL(route.request().url());
    const p = url.pathname.replace(/^\/agent\/api/, '');
    if (p === '/browser/session') return route.fulfill({ status: session, contentType: 'application/json', body: session === 200 ? JSON.stringify({ ok: true, viewOnly: calls.viewOnly }) : '' });
    // a view-only browser is refused every write, the way the agent's gate does it
    if (p.startsWith('/run/')) { calls.runs++; return route.fulfill({ status: calls.viewOnly ? 403 : 200, contentType: 'application/json', body: calls.viewOnly ? '' : '{"ok":true}' }); }
    if (p === '/pair/browser') {
      calls.claims.push(route.request().postDataJSON());
      session = 200;
      return route.fulfill({ status: 200, contentType: 'application/json', body: '{"ok":true}' });
    }
    // a state that answers puts the panel online, and online it reads the settings
    if (p === '/state') return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ ts: Date.now() }) });
    if (p === '/config') return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ version: '1', config: config(widgets) }) });
    return route.fulfill({ status: 404, body: '' });
  });
  await page.goto('/panel/');
  return calls;
}

test('the page can be added to the home screen: manifest, icons and Apple tags', async ({ page, baseURL }) => {
  await open(page);
  await expect(page.locator('link[rel="manifest"]')).toHaveAttribute('href', 'manifest.webmanifest');
  await expect(page.locator('meta[name="apple-mobile-web-app-capable"]')).toHaveAttribute('content', 'yes');
  await expect(page.locator('meta[name="apple-mobile-web-app-status-bar-style"]')).toHaveAttribute('content', 'black-translucent');
  await expect(page.locator('link[rel="apple-touch-icon"]')).toHaveAttribute('href', 'icon-180.png');
  const manifest = JSON.parse(fs.readFileSync(path.join(WWW, 'manifest.webmanifest'), 'utf-8'));
  expect(manifest.name).toBe('PhoneBox');
  expect(['fullscreen', 'standalone']).toContain(manifest.display);
  for (const icon of manifest.icons) expect(fs.existsSync(path.join(WWW, icon.src))).toBe(true);
  const touch = await page.request.get(new URL('/panel/icon-180.png', baseURL).href);
  expect(touch.ok()).toBe(true);
});

test('a browser panel keeps the screen on and asks again when it comes back', async ({ page }) => {
  const calls = await open(page);
  await expect.poll(() => calls.wake).toBeGreaterThan(0);
  await expect(page.locator('#browserPair')).toHaveCount(0);
});

test('without a session the pairing screen asks for the code from Settings', async ({ page }) => {
  const calls = await open(page, { session: 401 });
  await expect(page.locator('#browserPair')).toBeVisible();
  await expect(page.locator('#bpTitle')).toHaveText('Pair this browser');
  await page.locator('#bpCode').fill('abcd-efgh');
  await page.locator('#bpName').fill('Kitchen iPad');
  await page.locator('#browserPair button[type="submit"]').click();
  await expect.poll(() => calls.claims.length).toBe(1);
  expect(calls.claims[0]).toEqual({ code: 'abcd-efgh', name: 'Kitchen iPad' });
  // the agent set the cookie: the page reloads into the panel
  await expect(page.locator('#browserPair')).toHaveCount(0);
});

test('a wrong code says so and keeps the screen', async ({ page }) => {
  await open(page, { session: 401 });
  // registered last, so it answers before open()'s handler: the agent refuses the code
  await page.route('**/agent/api/pair/browser', (route) => route.fulfill({ status: 403, body: '' }));
  await page.locator('#bpCode').fill('WRONG');
  await page.locator('#browserPair button[type="submit"]').click();
  await expect(page.locator('#browserPair .bp-status')).toContainText('That code did not work');
  await expect(page.locator('#browserPair')).toBeVisible();
});

test('a web page on the panel\'s own address is not framed in a browser panel', async ({ page, baseURL }) => {
  const own = new URL(baseURL).origin + '/somewhere';
  await open(page, { widgets: [
    { id: 'own', type: 'html', x: 0, y: 0, w: 6, h: 6, options: { url: own } },
    { id: 'other', type: 'html', x: 6, y: 0, w: 6, h: 6, options: { url: 'https://example.com/dashboard' } },
  ] });
  const widgets = page.locator('.w-html');
  await expect(widgets).toHaveCount(2);
  await expect(page.locator('.w-html .empty')).toHaveText('This web page is on the panel\'s own address, so the browser panel does not show it');
  await expect(page.locator(`.w-html iframe[src="${own}"]`)).toHaveCount(0);
  await expect(page.locator('.w-html iframe[src="https://example.com/dashboard"]')).toHaveCount(1);
});

const shortcutsWidget = { id: 'keys', type: 'shortcuts', x: 0, y: 0, w: 6, h: 6, options: {} };

test('a view-only browser says so when a tap is refused', async ({ page }) => {
  const calls = await open(page, { viewOnly: true, widgets: [shortcutsWidget] });
  await expect.poll(() => page.evaluate(() => window.__pbViewOnly)).toBe(true);
  await page.getByText('Calculator').first().click();
  await expect.poll(() => calls.runs).toBe(1);
  await expect(page.locator('#toast')).toContainText('This screen is view only', { timeout: 4000 });
});

test('a browser made view only in Settings says so at the next refused tap', async ({ page }) => {
  const calls = await open(page, { widgets: [shortcutsWidget] });
  await expect.poll(() => page.evaluate(() => window.__pbViewOnly)).toBe(false);
  calls.viewOnly = true; // before the panel's own check a minute later
  await page.getByText('Calculator').first().click();
  await expect(page.locator('#toast')).toContainText('This screen is view only', { timeout: 4000 });
});

test('the view-only note does not wait for a session check that never ends, and comes once in four seconds', async ({ page }) => {
  await page.clock.install();
  const calls = await open(page, { viewOnly: true, widgets: [shortcutsWidget] });
  await page.clock.runFor(1000);
  await expect.poll(() => page.evaluate(() => window.__pbViewOnly)).toBe(true);
  await page.evaluate(() => {
    const real = window.fetch.bind(window);
    window.__notes = 0;
    new MutationObserver(() => { if (document.getElementById('toast').textContent.includes('view only')) window.__notes++; }).observe(document.getElementById('toast'), { childList: true });
    let first = true;
    window.fetch = (url, init) => {
      if (!String(url).includes('/browser/session') || !first) return real(url, init);
      first = false;
      return new Promise(() => {});
    };
  });
  const notes = () => page.evaluate(() => window.__notes);
  const tap = async (n) => { await page.getByText('Calculator').first().click(); await expect.poll(() => calls.runs).toBe(n); };
  await tap(1);
  await page.clock.runFor(1500);
  expect(await notes()).toBe(0);
  await page.clock.runFor(1500); // the check was given up
  await expect.poll(notes).toBe(1);
  await page.clock.runFor(1200); // more than four seconds after the first tap, less after its note
  await tap(2);
  await page.waitForTimeout(300);
  await page.clock.runFor(300);
  expect(await notes()).toBe(1);
});

test('the view-only note does not take the place of a session that waits', async ({ page }) => {
  const calls = await open(page, { viewOnly: true, widgets: [shortcutsWidget] });
  await expect.poll(() => page.evaluate(() => window.__pbViewOnly)).toBe(true);
  await page.evaluate(async () => (await import('/panel/main.js')).toast('Waiting for you', 'warn', 'Build the page', 8, () => { window.__opened = true; }));
  await page.getByText('Calculator').first().click();
  await expect.poll(() => calls.runs).toBe(1);
  await page.waitForTimeout(600); // the note comes 120 ms after the refusal
  await expect(page.locator('#toast')).toContainText('Build the page');
  await page.locator('#toast').click();
  expect(await page.evaluate(() => window.__opened)).toBe(true);
});

test('the view-only note waits until an alert without a title is gone', async ({ page }) => {
  const calls = await open(page, { viewOnly: true, widgets: [shortcutsWidget] });
  await expect.poll(() => page.evaluate(() => window.__pbViewOnly)).toBe(true);
  await page.evaluate(async () => (await import('/panel/main.js')).toast('The backup failed', 'err', '', 3));
  await page.getByText('Calculator').first().click();
  await expect.poll(() => calls.runs).toBe(1);
  await page.waitForTimeout(800);
  await expect(page.locator('#toast')).toContainText('The backup failed');
  await expect(page.locator('#toast')).toContainText('This screen is view only', { timeout: 6000 });
});

test('a view-only note that waits is dropped once the browser has full control', async ({ page }) => {
  const calls = await open(page, { viewOnly: true, widgets: [shortcutsWidget] });
  await expect.poll(() => page.evaluate(() => window.__pbViewOnly)).toBe(true);
  await page.evaluate(async () => {
    window.__notes = 0;
    const up = document.getElementById('toast');
    new MutationObserver(() => { if (up.textContent.includes('view only')) window.__notes++; }).observe(up, { childList: true, subtree: true, characterData: true });
    (await import('/panel/main.js')).toast('The backup failed', 'err', '', 2);
  });
  await page.getByText('Calculator').first().click();
  await expect.poll(() => calls.runs).toBe(1);
  await page.waitForTimeout(500);
  await page.evaluate(() => { window.__pbViewOnly = false; }); // as the next session check would
  await expect(page.locator('#toast')).not.toHaveClass(/\bon\b/, { timeout: 5000 });
  await page.waitForTimeout(800);
  expect(await page.evaluate(() => window.__notes)).toBe(0);
});

test('a full-control browser is not told it is view only', async ({ page }) => {
  const calls = await open(page, { viewOnly: false, widgets: [shortcutsWidget] });
  await expect.poll(() => page.evaluate(() => window.__pbViewOnly)).toBe(false);
  await page.getByText('Calculator').first().click();
  await expect.poll(() => calls.runs).toBe(1);
  await page.waitForTimeout(500);
  await expect(page.locator('#toast')).not.toContainText('view only');
});
