// Prompts waiting on the other paired computers (#2169): with Settings › General › Display › "Show prompts waiting on my
// other computers" on, the panel asks the app to poll the other paired computers while it is on screen, and shows what
// comes back as a banner with Switch only. Switch goes through the same selectPc path as the overview's computer list.
// Off by default: then the app is never asked to poll, and nothing is shown.
const { test, expect } = require('@playwright/test');

async function openPanel(page, { on = true } = {}) {
  await page.addInitScript(() => {
    window.__watch = [];
    window.__selected = [];
    window.Android = {
      pcs: () => JSON.stringify([
        { id: 'A', name: 'Windows PC', active: true },
        { id: 'B', name: 'Ubuntu PC', active: false },
      ]),
      selectPc: (key, id) => { window.__selected.push(id); },
      watchOtherPcs: (key, on) => { window.__watch.push(on); },
    };
  });
  await page.goto('/panel/style.css');
  await page.evaluate((on) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en', otherPcsAsking: on },
      pages: [{ id: 'one', title: 'One', enabled: true, widgets: [
        { id: 'n1', type: 'note', x: 0, y: 0, w: 6, h: 3, options: { text: 'loaded', color: '#fbbf24' } },
      ] }],
    }));
  }, on);
  await page.goto('/panel/');
  await expect(page.locator('.note-t')).toHaveText('loaded'); // the config has arrived
}

const answer = (items, pc = 'B') => JSON.stringify({ pc, name: 'Ubuntu PC', count: items.length, items });
const card = (extra = {}) => ({ id: 'a1', source: 'Claude Code', project: 'app', tool: 'Run a command', kind: 'permission', machine: '',
  expiresAt: Date.now() + 60_000, ...extra });

test('with the switch on, the app is asked to poll and a waiting card shows as a banner with Switch only', async ({ page }) => {
  await openPanel(page);
  await expect.poll(() => page.evaluate(() => window.__watch.at(-1))).toBe(true);
  const banner = page.locator('#otherPcAsk');
  await expect(banner).toBeHidden();

  await page.evaluate((a) => window.onOtherPcsWaiting(a), answer([card(), card({ id: 'a2', tool: 'Edit a file' })]));
  await expect(banner).toBeVisible();
  await expect(banner.locator('.op-text')).toHaveText('Ubuntu PC is asking: Run a command in app');
  await expect(banner.locator('.op-more')).toHaveText('+1 more');
  await expect(banner.locator('button')).toHaveCount(1); // no Allow or Deny
  await expect(banner.locator('button')).toHaveText('Switch');

  await banner.locator('button').click();
  await expect.poll(() => page.evaluate(() => window.__selected)).toEqual(['B']);
});

test('the card leaves the banner when that computer has none left, or when it runs out', async ({ page }) => {
  await openPanel(page);
  const banner = page.locator('#otherPcAsk');
  await page.evaluate((a) => window.onOtherPcsWaiting(a), answer([card()]));
  await expect(banner).toBeVisible();
  await page.evaluate((a) => window.onOtherPcsWaiting(a), answer([]));
  await expect(banner).toBeHidden();

  await page.evaluate((a) => window.onOtherPcsWaiting(a), answer([card({ expiresAt: Date.now() + 1200 })]));
  await expect(banner).toBeVisible();
  await expect(banner).toBeHidden({ timeout: 5000 });
});

test('a remote machine and a card with no project are named as such, and text from the computer is never markup', async ({ page }) => {
  await openPanel(page);
  await page.evaluate((a) => window.onOtherPcsWaiting(a), answer([card({ project: '', machine: 'nas', tool: '<img src=x onerror="window.__hit=1">' })]));
  const text = page.locator('#otherPcAsk .op-text');
  await expect(text).toHaveText('Ubuntu PC · nas is asking: <img src=x onerror="window.__hit=1">');
  await expect(page.locator('#otherPcAsk img')).toHaveCount(0);
  expect(await page.evaluate(() => window.__hit)).toBeUndefined();
});

test('"+N more" counts the cards the app did not pass on too', async ({ page }) => {
  await openPanel(page);
  await page.evaluate((a) => window.onOtherPcsWaiting(a), JSON.stringify({ pc: 'B', name: 'Ubuntu PC', count: 60,
    items: [{ id: 'a1', source: 'Claude Code', project: 'app', tool: 'Run a command', kind: 'permission', machine: '', expiresAt: Date.now() + 60_000 },
      { id: 'a2', source: 'Claude Code', project: 'app', tool: 'Edit a file', kind: 'permission', machine: '', expiresAt: Date.now() + 60_000 }] }));
  await expect(page.locator('#otherPcAsk .op-more')).toHaveText('+59 more');
});

test('a card past the fifty leaves "+N more" when it runs out', async ({ page }) => {
  await openPanel(page);
  await page.evaluate((a) => window.onOtherPcsWaiting(a), JSON.stringify({ pc: 'B', name: 'Ubuntu PC', count: 3,
    items: [{ id: 'a1', source: 'Claude Code', project: 'app', tool: 'Run a command', kind: 'permission', machine: '', expiresAt: Date.now() + 60_000 }],
    hidden: [Date.now() + 1_500, Date.now() + 60_000] }));
  await expect(page.locator('#otherPcAsk .op-more')).toHaveText('+2 more');
  await expect(page.locator('#otherPcAsk .op-more')).toHaveText('+1 more', { timeout: 5_000 });
  await expect(page.locator('#otherPcAsk .op-text')).toContainText('Run a command');
});

test('the cards of the computer on screen are not repeated in the banner', async ({ page }) => {
  await openPanel(page);
  await page.evaluate((a) => window.onOtherPcsWaiting(a), answer([card()], 'A'));
  await expect(page.locator('#otherPcAsk')).toBeHidden();
});

test('a paused panel stops the polling and a resumed one starts it again', async ({ page }) => {
  await openPanel(page);
  await expect.poll(() => page.evaluate(() => window.__watch.at(-1))).toBe(true);
  await page.evaluate(() => window.onAppPause(true));
  await expect.poll(() => page.evaluate(() => window.__watch.at(-1))).toBe(false);
  await page.evaluate(() => window.onAppPause(false));
  await expect.poll(() => page.evaluate(() => window.__watch.at(-1))).toBe(true);
});

test('off by default: the app is never asked to poll and nothing is shown', async ({ page }) => {
  await openPanel(page, { on: false });
  await page.evaluate((a) => window.onOtherPcsWaiting(a), answer([card()]));
  await expect(page.locator('#otherPcAsk')).toBeHidden();
  expect(await page.evaluate(() => window.__watch.includes(true))).toBe(false);
});
