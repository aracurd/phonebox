// Minimize the panel (#2094): the All pages overview always has a Minimize entry inside the Android app, and a small
// corner button appears only while Settings › Display › Minimize button is on (off by default). Both are absent in a
// browser (no bridge) and where moving the panel back does nothing: a pinned panel, or PhoneBox as the home app.
const { test, expect } = require('@playwright/test');

/** The panel with a one-note page. [app]: the Android bridge exists; [canMinimize]: its answer (undefined: no such method). */
async function openPanel(page, { app = true, canMinimize, display = {} } = {}) {
  if (app) {
    await page.addInitScript((can) => {
      window.__minimized = 0;
      window.Android = { minimizePanel: () => { window.__minimized++; } };
      if (can !== undefined) window.Android.canMinimize = () => can;
    }, canMinimize);
  }
  await page.goto('/panel/style.css');
  await page.evaluate((d) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en', ...d },
      pages: [{ id: 'one', title: 'One', enabled: true, widgets: [
        { id: 'n1', type: 'note', x: 0, y: 0, w: 6, h: 3, options: { text: 'loaded', color: '#fbbf24' } },
      ] }],
    }));
  }, display);
  await page.goto('/panel/');
  await expect(page.locator('.note-t')).toHaveText('loaded'); // the config has arrived
  await page.waitForFunction(() => typeof window.openOverview === 'function');
}

const openOverview = async (page) => {
  await page.evaluate(() => window.openOverview());
  await expect(page.locator('#overview')).toBeVisible();
};

test('the overview offers Minimize inside the app, and a tap sends the panel to the background', async ({ page }) => {
  await openPanel(page, { canMinimize: true });
  await openOverview(page);
  const entry = page.locator('#ovMin');
  await expect(entry).toBeVisible();
  await expect(entry).toContainText('Minimize');
  await entry.click();
  expect(await page.evaluate(() => window.__minimized)).toBe(1);
  await expect(page.locator('#overview')).toBeHidden();
});

test('in a browser, where the bridge does not exist, there is no entry and no button', async ({ page }) => {
  await openPanel(page, { app: false, display: { minimizeButton: true } });
  await openOverview(page);
  await expect(page.locator('#ovMin')).toBeHidden();
  await expect(page.locator('#minBtn')).toBeHidden();
});

test('the corner button is off by default and follows the Display switch', async ({ page }) => {
  await openPanel(page, { canMinimize: true });
  await expect(page.locator('#minBtn')).toBeHidden();
  await openPanel(page, { canMinimize: true, display: { minimizeButton: true } });
  const pill = page.locator('#minBtn');
  await expect(pill).toBeVisible();
  await pill.click();
  expect(await page.evaluate(() => window.__minimized)).toBe(1);
});

test('the switch must be a real true', async ({ page }) => {
  await openPanel(page, { canMinimize: true, display: { minimizeButton: 'true' } });
  await expect(page.locator('#minBtn')).toBeHidden();
});

test('the corner button moves to the top with the controls', async ({ page }) => {
  await openPanel(page, { canMinimize: true, display: { minimizeButton: true, controlsTop: true } });
  await expect(page.locator('#minBtn')).toBeVisible();
  await expect(page.locator('body')).toHaveClass(/controls-top/); // measured only once the class is there
  const box = await page.locator('#minBtn').boundingBox();
  const view = page.viewportSize();
  expect(box.y).toBeLessThan(view.height / 2);
  await openPanel(page, { canMinimize: true, display: { minimizeButton: true } });
  await expect(page.locator('#minBtn')).toBeVisible();
  await expect(page.locator('body')).not.toHaveClass(/controls-top/);
  expect((await page.locator('#minBtn').boundingBox()).y).toBeGreaterThan(view.height / 2);
});

test('a cached config with the controls at the top does not stop the panel from starting', async ({ page }) => {
  const errors = []; page.on('pageerror', (e) => errors.push(String(e)));
  await page.addInitScript(() => { window.Android = { minimizePanel() {}, canMinimize: () => true }; });
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    const display = { language: 'en', controlsTop: true, minimizeButton: true };
    localStorage.setItem('cfg', JSON.stringify({ display })); // what the panel kept from its last run
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display,
      pages: [{ id: 'one', title: 'One', enabled: true, widgets: [{ id: 'n1', type: 'note', x: 0, y: 0, w: 6, h: 3, options: { text: 'loaded', color: '#fbbf24' } }] }] }));
  });
  await page.goto('/panel/');
  await expect(page.locator('.note-t')).toHaveText('loaded');
  await expect(page.locator('#minBtn')).toBeVisible();
  expect(errors).toEqual([]);
});

test('a pinned panel, or one that is the phone\'s home app, shows neither the entry nor the button', async ({ page }) => {
  // the app says no (home app, or pinned when the setting has not reached the config yet)
  await openPanel(page, { canMinimize: false, display: { minimizeButton: true } });
  await openOverview(page);
  await expect(page.locator('#ovMin')).toBeHidden();
  await expect(page.locator('#minBtn')).toBeHidden();
  // the Pin option on
  await openPanel(page, { canMinimize: true, display: { minimizeButton: true, pin: true } });
  await expect(page.locator('#minBtn')).toBeHidden();
  await openOverview(page);
  await expect(page.locator('#ovMin')).toBeHidden();
});

// Settings: the box shows what the agent will read. The agent turns the corner button on only for a real true, so a
// stored "true" text must show as off, and saving must not send the text back.
test('the Settings box shows a stored "true" text as off and a real true as on', async ({ page }) => {
  const seed = (value) => page.evaluate((v) => localStorage.setItem('pb-demo-config', JSON.stringify({ display: { language: 'en', minimizeButton: v }, pages: [] })), value);
  await page.goto('/panel/style.css');
  await seed('true');
  await page.goto('/settings/#s/device/display');
  const box = page.locator('input[data-bind="display.minimizeButton"]');
  await expect(box).not.toBeChecked();
  await seed(true);
  await page.reload(); // the same address with the same #, so goto would not load the page again
  await expect(box).toBeChecked();
});
