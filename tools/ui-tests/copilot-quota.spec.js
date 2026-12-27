const { test, expect } = require('@playwright/test');

test.use({ timezoneId: 'America/Los_Angeles' });

test('Copilot is off in the shared list until checked in Settings', async ({ page }) => {
  await page.goto('/settings/');
  await page.waitForFunction(() => typeof cfg === 'object' && document.querySelector('#cb_copilot')?.onchange);
  const copilot = page.locator('#cb_copilot');
  await expect(copilot).not.toBeChecked();
  await copilot.evaluate((el) => { el.checked = true; el.dispatchEvent(new Event('change')); });
  expect(await page.evaluate(() => cfg.codexBar.providers)).toContain('copilot');
  await copilot.evaluate((el) => { el.checked = false; el.dispatchEvent(new Event('change')); });
  expect(await page.evaluate(() => cfg.codexBar.providers)).not.toContain('copilot');
});

test('quota card and ring show the GitHub reset date even west of UTC, then show errors', async ({ page }) => {
  const today = Date.UTC(2026, 11, 17);
  const reset = Date.UTC(2027, 0, 1);
  await page.clock.setFixedTime(today);
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.setItem('pb-lang', 'en');
    localStorage.setItem('pb-demo-config', JSON.stringify({
      display: { language: 'en', idleReturnSec: 0 }, night: { enabled: false }, shortcuts: [], rules: [],
      codexBar: { providers: ['copilot'], rotate: false, pageSize: 0 },
      pages: [{ id: 'p', title: 'P', widgets: [
        { id: 'q', type: 'quotas', x: 0, y: 0, w: 9, h: 6, options: {} },
        { id: 'r', type: 'quotaring', x: 9, y: 0, w: 3, h: 3, options: { provider: 'copilot' } },
      ] }],
    }));
  });
  await page.goto('/panel/');
  const card = page.locator('.w-quotas');
  const ring = page.locator('.w-quotaring');
  await expect(card).toHaveCount(1);
  await expect(ring).toHaveCount(1);

  const reading = { id: 'copilot', name: 'Copilot', source: 'local', updatedAt: today,
    limits: [{ label: 'Premium requests', percent: 38, resetsAt: reset }] };
  async function show(provider) {
    await page.evaluate(async (p) => {
      const { D, emit } = await import('/panel/main.js');
      D.quotas = { providers: [p] };
      emit('quotas');
    }, provider);
  }
  await show(reading);
  await expect(card.locator('.q-label')).toHaveText('Premium requests');
  await expect(card.locator('.q-pct')).toHaveText('38%');
  await expect(card.locator('.q-reset')).toContainText('1 Jan');
  await expect(ring.locator('.g-sub')).toContainText('1 Jan');

  const error = 'GitHub refused the Copilot quota request.';
  await show({ ...reading, limits: [], error });
  await expect(card.locator('.q-err')).toHaveText(error);
  await expect(ring.locator('.g-sub')).toHaveText(error);
});

test('only the fixed Copilot errors are translated on the quota card', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.setItem('pb-lang', 'de');
    localStorage.setItem('pb-demo-config', JSON.stringify({
      display: { language: 'de', idleReturnSec: 0 }, night: { enabled: false }, shortcuts: [], rules: [],
      codexBar: { providers: ['copilot', 'claude'], rotate: false, pageSize: 0 },
      pages: [{ id: 'p', title: 'P', widgets: [{ id: 'q', type: 'quotas', x: 0, y: 0, w: 12, h: 6, options: {} }] }],
    }));
  });
  await page.goto('/panel/');
  await expect(page.locator('.w-quotas')).toHaveCount(1);
  await page.evaluate(async () => {
    const { D, emit } = await import('/panel/main.js');
    D.quotas = { providers: [
      { id: 'copilot', name: 'Copilot', source: 'local', limits: [], error: 'GitHub refused the Copilot quota request.' },
      // a panel literal with a German translation: another provider's error text must still come through as sent
      { id: 'claude', name: 'Claude', limits: [], error: 'No data' },
    ] };
    emit('quotas');
  });
  const errors = page.locator('.w-quotas .q-err');
  await expect(errors).toHaveText(['GitHub hat die Copilot-Kontingentabfrage abgelehnt.', 'No data']);
});
