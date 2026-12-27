const { test, expect } = require('@playwright/test');

// Custom HTML with a web page address: the page opens in a sandboxed frame of its own origin, and not at all on
// Android 5 and 6, where nothing keeps a redirect from bringing another page to the panel's http address.
const pageConfig = (options) => ({ night: { enabled: false }, shortcuts: [],
  pages: [{ id: 'test', title: 'Test', enabled: true, widgets: [{ id: 'web', type: 'html', x: 0, y: 0, w: 12, h: 6, options }] }] });

async function open(page, options) {
  await page.goto('/panel/');
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, pageConfig(options));
  await page.reload();
}

test('a web page address opens in a sandboxed frame instead of the HTML', async ({ page, baseURL }) => {
  const errors = []; page.on('pageerror', (e) => errors.push(String(e)));
  const address = new URL(baseURL).origin + '/somewhere';
  await open(page, { html: '<b>own</b>', url: ' ' + address + ' ' });
  const frame = page.locator('.w-html iframe');
  await expect(frame).toHaveAttribute('src', address);
  await expect(frame).toHaveAttribute('sandbox', 'allow-scripts allow-same-origin allow-forms allow-modals allow-downloads');
  await expect(frame).not.toHaveAttribute('srcdoc', /.*/);
  expect(errors).toEqual([]);
});

test('an address that is not http or https keeps the own HTML', async ({ page }) => {
  await open(page, { html: '<b>own</b>', url: 'javascript:alert(1)' });
  await expect(page.locator('.w-html iframe')).toHaveAttribute('sandbox', 'allow-scripts');
  await expect(page.locator('.w-html iframe')).toHaveAttribute('srcdoc', /<b>own<\/b>/);
});

test('on Android 6 the widget says a web page needs Android 7 instead of loading it', async ({ browser, baseURL }) => {
  const context = await browser.newContext({ baseURL,
    userAgent: 'Mozilla/5.0 (Linux; Android 6.0.1; Nexus 5 Build/M4B30Z; wv) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/95.0.4638.74 Mobile Safari/537.36' });
  const page = await context.newPage();
  await open(page, { html: '<b>own</b>', url: 'http://192.168.1.10:8123/' });
  await expect(page.locator('.w-html .empty')).toHaveText('A web page needs Android 7 or later');
  await expect(page.locator('.w-html iframe')).toHaveCount(0);
  await context.close();
});

for (const exitFirst of [false, true]) {
  test(`leaving the page unloads only the fullscreen player ${exitFirst ? 'after closing fullscreen' : 'while still fullscreen'}`, async ({ page }) => {
    // Local fixtures served by Playwright, with different origins like a video player and an ordinary dashboard.
    const address = 'https://video.example.test/player';
    const dashboardAddress = 'https://dashboard.example.test/';
    let playerLoads = 0, dashboardLoads = 0;
    await page.route(address, (route) => {
      playerLoads++;
      return route.fulfill({ contentType: 'text/html', body:
        '<button onclick="document.documentElement.requestFullscreen()">Full screen</button>' });
    });
    await page.route(dashboardAddress, (route) => {
      dashboardLoads++;
      return route.fulfill({ contentType: 'text/html', body: '<p>Dashboard</p>' });
    });
    const config = pageConfig({ url: address });
    config.pages[0].widgets[0].w = 6;
    config.pages[0].widgets.push({ id: 'dashboard', type: 'html', x: 6, y: 0, w: 6, h: 6, options: { url: dashboardAddress } });
    config.pages.push({ id: 'other', title: 'Other', enabled: true,
      widgets: [{ id: 'note', type: 'note', x: 0, y: 0, w: 12, h: 6, options: { text: 'Other page' } }] });
    await page.goto('/panel/');
    await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, config);
    await page.reload();
    await expect(page.locator('#dots i')).toHaveCount(2);
    const playerSelector = `iframe[src="${address}"]`;
    const dashboardSelector = `iframe[src="${dashboardAddress}"]`;
    const button = page.frameLocator(playerSelector).getByRole('button', { name: 'Full screen' });
    await expect(page.frameLocator(dashboardSelector).getByText('Dashboard')).toBeVisible();
    await button.click();
    const fullscreen = () => page.evaluate((selector) => !!document.fullscreenElement && document.fullscreenElement.matches(selector), playerSelector);
    await expect.poll(fullscreen).toBe(true);
    const go = (i) => page.evaluate(async (i) => (await import('/panel/main.js')).goPage(i, true), i);
    await go(0);
    expect(await fullscreen()).toBe(true);
    if (exitFirst) {
      await page.evaluate(() => document.exitFullscreen());
      await expect(page.locator(playerSelector)).toHaveCount(1); // Back/player exit alone does not reload it
    }
    await go(1);
    await expect.poll(() => page.evaluate(() => document.fullscreenElement === null)).toBe(true);
    await expect(page.locator('#dots i').nth(1)).toHaveClass(/\bon\b/);
    await expect(page.locator(playerSelector)).toHaveCount(0); // its browsing context cannot keep playing audio
    await expect(page.locator(dashboardSelector)).toHaveCount(1);
    await go(0);
    await expect(button).toBeVisible();
    await expect.poll(() => playerLoads).toBe(2);
    expect(dashboardLoads).toBe(1); // unrelated web content has not reloaded
  });
}

test('a panel resize does not destroy an active fullscreen web player', async ({ page }) => {
  const address = 'https://video.example.test/resize';
  let loads = 0;
  await page.route(address, (route) => {
    loads++;
    return route.fulfill({
      contentType: 'text/html',
      body: '<button onclick="document.documentElement.requestFullscreen()">Full screen</button>',
    });
  });
  await page.goto('/panel/');
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, pageConfig({ url: address }));
  await page.reload();
  const frame = page.frameLocator(`iframe[src="${address}"]`);
  await frame.getByRole('button', { name: 'Full screen' }).click();
  const fullscreen = () => page.evaluate(() => !!document.fullscreenElement);
  await expect.poll(fullscreen).toBe(true);
  await page.evaluate(() => {
    // Give the panel a portrait size without depending on OS fullscreen window behaviour.
    Object.defineProperties(window, {
      innerWidth: { configurable: true, value: 360 },
      innerHeight: { configurable: true, value: 780 },
    });
    window.dispatchEvent(new Event('resize'));
  });
  expect(await fullscreen()).toBe(true);
  expect(loads).toBe(1);
  await page.evaluate(() => document.exitFullscreen());
  await expect.poll(fullscreen).toBe(false);
  await expect.poll(() => loads).toBe(2); // apply the deferred layout only after leaving fullscreen
});
