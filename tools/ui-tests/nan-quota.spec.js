// NaN Builders quotas are off by default: the shared list leaves NaN Builders out until it is ticked, and a widget
// shows its card only when NaN Builders is among its providers.
const { test, expect } = require('@playwright/test');

const NOW = Date.now();
const QUOTAS = {
  providers: [
    { id: 'claude', name: 'Claude', plan: 'Max', updatedAt: NOW, limits: [{ label: '5 hour', percent: 40, resetsAt: NOW + 3600_000 }] },
    { id: 'nan', name: 'NaN Builders', plan: 'NaN Builders', updatedAt: NOW, extra: '13975.7 credits left · until 16 Dec',
      limits: [{ label: 'Plan credits', percent: 0.1736, resetsAt: null }] },
  ],
};

/** A panel with one AI quotas widget and the given shared list (`undefined` = no codexBar key at all). */
async function panel(page, options, shared, width = 12, quotas = QUOTAS) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ options, shared, width }) => {
    localStorage.clear();
    const cfg = { night: { enabled: false }, rules: [], shortcuts: [], display: { idleReturnSec: 0 },
      pages: [{ id: 'p', title: 'P', widgets: [{ id: 'w', x: 0, y: 0, w: width, h: 6, type: 'quotas', options: { rotate: false, pageSize: 0, ...options } }] }] };
    if (shared !== undefined) cfg.codexBar = { providers: shared, rotate: false, pageSize: 0, rotateInterval: 8 };
    localStorage.setItem('pb-demo-config', JSON.stringify(cfg));
  }, { options, shared, width });
  await page.goto('/panel/');
  await expect(page.locator('.w-quotas')).toHaveCount(1);
  await page.evaluate(async (q) => {
    const { D, emit } = await import('/panel/main.js');
    D.quotas = q;
    emit('quotas');
  }, quotas);
}

const cards = (page) => page.locator('.w-quotas .q-card:not(.q-overview-card) .q-name');

test('with the default shared list the NaN Builders card stays hidden', async ({ page }) => {
  await panel(page, {}, undefined);
  await expect(cards(page)).toHaveText(['Claude']);
});

test('a widget that picks NaN Builders shows its card with the remaining credits line', async ({ page }) => {
  await panel(page, { providers: ['nan'] }, ['claude']);
  await expect(cards(page)).toHaveText(['NaN Builders']);
  const card = page.locator('.w-quotas .q-card').filter({ hasText: 'NaN Builders' });
  await expect(card.locator('.q-foot')).toContainText('13975.7 credits left');
});

test('the shared list can pick NaN Builders too', async ({ page }) => {
  await panel(page, {}, ['claude', 'nan']);
  await expect(cards(page)).toHaveText(['Claude', 'NaN Builders']);
});

test('the used share of the plan credits is shown as a percentage', async ({ page }) => {
  await panel(page, { providers: ['nan'] }, ['claude']);
  const card = page.locator('.w-quotas .q-card').filter({ hasText: 'NaN Builders' });
  await expect(card).toContainText('0%');
  await expect(card).toContainText('Plan credits');
});
