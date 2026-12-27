const { test, expect } = require('@playwright/test');

const names = ['Gemini A', 'Gemini B', 'Claude A', 'Claude B', 'Other A', 'Other B'];
const provider = (labels, id = 'antigravity') => ({
  id, name: id, limits: labels.map((label, i) => ({ label, percent: 10 + i })),
});
const update = (page, providers) => page.evaluate(async (providers) => {
  const { D, emit } = await import('/panel/main.js');
  D.quotas = { providers };
  emit('quotas');
}, providers);

async function panel(page, widgets) {
  await page.goto('/panel/style.css');
  await page.evaluate((widgets) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [],
      pages: [{ id: 'p', title: 'P', widgets: widgets.map(({ type, ...options }, i) => ({
        id: 'w' + i, type, x: i * 6, y: 0, w: 6, h: 6,
        options: { providers: ['antigravity'], rotate: false, pageSize: 0, ...options },
      })) }],
    }));
  }, widgets);
  await page.goto('/panel/');
  await expect(page.locator('.w')).toHaveCount(widgets.length);
  await update(page, [provider(names)]);
}

test('all limits appear by default and a malformed list hides nothing', async ({ page }) => {
  await panel(page, [{ type: 'quotas' }, { type: 'codexbar', hiddenLimits: { antigravity: names[0] } }]);
  await expect(page.locator('.q-label')).toHaveText([...names, ...names]);
});

test('Cards and List independently hide by label across reorder and additions', async ({ page }) => {
  await panel(page, [
    { type: 'quotas', hiddenLimits: { antigravity: names.slice(2) } },
    { type: 'codexbar', layout: 'list', hiddenLimits: { antigravity: names.slice(0, 2) } },
  ]);
  const labels = (i) => page.locator('.q-card').nth(i).locator('.q-label');
  await expect(labels(0)).toHaveText(names.slice(0, 2));
  await expect(labels(1)).toHaveText(names.slice(2));
  await update(page, [provider(['New', ...names.slice().reverse()])]);
  await expect(labels(0)).toHaveText(['New', names[1], names[0]]);
  await expect(labels(1)).toHaveText(['New', ...names.slice(2).reverse()]);
  expect(await page.evaluate(async () => (await import('/panel/main.js')).D.quotas.providers[0].limits.length)).toBe(7);
});

test('hiding every limit keeps the card and differs from missing data', async ({ page }) => {
  await panel(page, [{ type: 'quotas', hiddenLimits: { antigravity: names } }]);
  const card = page.locator('.q-card');
  await expect(card.locator('.q-name')).toHaveText('antigravity');
  await page.setViewportSize({ width: 600, height: 160 });
  await expect(card.getByText('All limits are hidden.')).toBeVisible();
  await update(page, [provider([])]);
  await expect(card).toContainText('No data');
  await update(page, [provider(['New'])]);
  await expect(card.locator('.q-label')).toHaveText(['New']);
});

test('hiding one account’s limits leaves other accounts and hiddenAccounts alone', async ({ page }) => {
  await panel(page, [{ type: 'quotas', providers: ['claude'], hiddenAccounts: ['claude@home'],
    hiddenLimits: { 'claude@work': ['A'] } }]);
  await update(page, ['claude', 'claude@work', 'claude@home'].map(id => provider(['A', 'B'], id)));
  await expect(page.locator('.q-label')).toHaveText(['A', 'B', 'B']);
});

test('a hidden limit still reaches Quota ring and the overview stays intact', async ({ page }) => {
  await panel(page, [
    { type: 'codexbar', showOverview: true, hiddenLimits: { antigravity: [names[0]] } },
    { type: 'quotaring', provider: 'antigravity', limit: '0' },
  ]);
  await page.evaluate(async () => {
    const { D, emit } = await import('/panel/main.js');
    D.quotas.overview = { totalCost: 12.34, currencyCode: 'USD', totalTokens: 42 };
    emit('quotas');
  });
  await expect(page.locator('.q-overview-card')).toContainText('12.34');
  await expect(page.locator('.q-label')).toHaveText(names.slice(1));
  await expect(page.locator('.w-quotaring .g-label')).toContainText(names[0]);
});

async function editor(page, type, options, providers) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ type, options }) => localStorage.setItem('pb-demo-config', JSON.stringify({
    display: { language: 'en' }, codexBar: { providers: ['antigravity'] },
    pages: [{ id: 'p', title: 'Test', widgets: [{ id: 'w', type, options, x: 0, y: 0, w: 6, h: 4 }] }],
  })), { type, options });
  await page.setViewportSize({ width: 1280, height: 900 });
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => typeof cfg === 'object' && cfg?.pages?.[0]?.id === 'p' && widgetDef('quotas'));
  await page.evaluate(providers => {
    const original = window.fetch;
    window.fetch = (url, opts) => String(url).endsWith('/api/quotas')
      ? Promise.resolve(Response.json({ providers })) : original(url, opts);
    selWidget = 0;
    renderInspector();
  }, providers);
  return page.locator('#inspector [data-multi-option="providers"]');
}

const options = page => page.evaluate(() => cfg.pages[0].widgets[0].options);

test('a widget following shared providers saves only the raw labels and reverts changes', async ({ page }) => {
  const picker = await editor(page, 'quotas', {}, [provider(names)]);
  const tick = picker.getByRole('checkbox', { name: names[0] });
  await expect(tick).toBeChecked();
  await tick.uncheck();
  await expect(tick).toBeFocused();
  expect((await options(page)).hiddenLimits).toEqual({ antigravity: [names[0]] });
  expect((await options(page)).providers).toBeUndefined();
  await page.locator('#langSel').selectOption('ko');
  expect((await options(page)).hiddenLimits).toEqual({ antigravity: [names[0]] });
  await page.locator('#langSel').selectOption('en');
  await page.locator('#save').click();
  await expect(page.locator('#toast')).toHaveText(/^Saved/);
  await page.reload();
  await page.waitForFunction(() => typeof cfg === 'object' && cfg?.pages?.[0]?.id === 'p');
  expect((await options(page)).hiddenLimits).toEqual({ antigravity: [names[0]] });
  await page.evaluate(() => { selWidget = 0; renderInspector(); });
  const missing = picker.getByRole('checkbox', { name: /Gemini A/ });
  await expect(missing).not.toBeChecked();
  await missing.click();
  expect((await options(page)).hiddenLimits).toBeUndefined();
  await page.locator('#revert').click();
  await expect.poll(async () => (await options(page)).hiddenLimits).toEqual({ antigravity: [names[0]] });
});

test('CodexBar retains missing labels until checked and restores choices after re-enabling a provider', async ({ page }) => {
  const picker = await editor(page, 'codexbar', { providers: ['antigravity', 'claude'],
    hiddenLimits: { antigravity: ['Old', names[1]] } }, [provider(names)]);
  const old = picker.getByRole('checkbox', { name: /Old/ });
  await expect(picker.getByRole('checkbox', { name: names[1] })).not.toBeChecked();
  await old.press('Space');
  await expect(old).toHaveCount(0);
  await expect(picker.getByRole('checkbox', { name: names[5] })).toBeFocused();
  expect((await options(page)).hiddenLimits).toEqual({ antigravity: [names[1]] });
  const parent = picker.locator('input[value="antigravity"]');
  await parent.click();
  await expect(picker.getByRole('checkbox', { name: names[1] })).toHaveCount(0);
  await parent.click();
  const choice = picker.getByRole('checkbox', { name: names[1] });
  await expect(choice).not.toBeChecked();
  await choice.check();
  expect((await options(page)).hiddenLimits).toBeUndefined();
});

test('removing the only missing limit returns focus to the provider', async ({ page }) => {
  const picker = await editor(page, 'quotas', { providers: ['antigravity'], hiddenLimits: { antigravity: ['Old'] } }, []);
  await picker.getByRole('checkbox', { name: /Old/ }).press('Space');
  await expect(picker.locator('input[value="antigravity"]')).toBeFocused();
  expect((await options(page)).hiddenLimits).toBeUndefined();
});

test('before the first reading the editor explains when limits appear', async ({ page }) => {
  const picker = await editor(page, 'quotas', {}, []);
  await expect(picker).toContainText('Limits appear after the first reading.');
  expect((await options(page)).hiddenLimits).toBeUndefined();
});
