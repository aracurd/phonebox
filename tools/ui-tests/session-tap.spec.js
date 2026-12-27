// Settings › Display: a tap on a session's message brings its window to the front on the computer (#1164), off by default.
const { test, expect } = require('@playwright/test');

async function finish(page, display, session = {}) {
  await page.addInitScript((d) => {
    const config = JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en', finishToastSec: 0, ...d }, pages: [{ id: 'p', title: 'P', widgets: [] }] });
    localStorage.setItem('cfg', config);
    localStorage.setItem('pb-demo-config', config);
  }, display);
  await page.goto('/panel/');
  await page.evaluate(async (session) => {
    const { notifyTransitions } = await import('/panel/main.js');
    const demo = window.fetch;
    window.__asked = [];
    window.fetch = (url, o) => {
      if (!String(url).includes('/work/show')) return demo(url, o);
      window.__asked.push(String(url).split('?')[1]);
      return Promise.resolve(new Response(window.__gone ? '{"error":"x"}' : '{"ok":true}', { status: window.__gone ? 400 : 200, headers: { 'Content-Type': 'application/json' } }));
    };
    for (const status of ['busy', 'idle']) notifyTransitions([{ id: 'claude:t 1', name: 'Build', tool: 'claude', pid: 42, ...session, status }]);
  }, session);
}
const asked = (page) => page.evaluate(() => window.__asked);

test('a tap on the banner asks the computer for the session\'s window', async ({ page }) => {
  await finish(page, { sessionTap: true });
  await page.locator('#toast').click();
  await expect(page.locator('#toast')).toContainText('The window is in front on the computer');
  expect(await asked(page)).toEqual(['id=claude%3At%201']);
});

test('a window that is not found is said', async ({ page }) => {
  await finish(page, { sessionTap: true });
  await page.evaluate(() => { window.__gone = true; });
  await page.locator('#toast').click();
  await expect(page.locator('#toast')).toContainText('was not found');
});

test('the full-screen card does the same and closes; Escape only closes it', async ({ page }) => {
  await finish(page, { sessionTap: true, finishStyle: 'card' });
  await page.locator('#finishCard').click();
  await expect.poll(() => asked(page)).toHaveLength(1);
  await expect(page.locator('#finishCard')).toBeHidden();
  await page.evaluate(async () => {
    const { notifyTransitions } = await import('/panel/main.js');
    for (const status of ['busy', 'idle']) notifyTransitions([{ id: 'claude:t 1', name: 'Build', tool: 'claude', pid: 42, status }]);
  });
  await page.locator('#finishCard').press('Escape');
  await expect(page.locator('#finishCard')).toBeHidden();
  expect(await asked(page)).toHaveLength(1);
});

for (const [name, display, session] of [['off, as it comes', {}, {}], ['a session without a process', { sessionTap: true }, { pid: null }]]) {
  test(`a tap only closes the message: ${name}`, async ({ page }) => {
    await finish(page, display, session);
    await page.locator('#toast').click();
    await expect(page.locator('#toast')).not.toHaveClass(/ on/);
    expect(await asked(page)).toEqual([]);
  });
}
