// StepFun quotas are off by default: the shared list leaves StepFun out until it is ticked, and a widget shows
// its card only when StepFun is among its providers.
const { test, expect } = require('@playwright/test');

const NOW = Date.now();
const QUOTAS = {
  providers: [
    { id: 'claude', name: 'Claude', plan: 'Max', updatedAt: NOW, limits: [{ label: '5 hour', percent: 40, resetsAt: NOW + 3600_000 }] },
    { id: 'stepfun', name: 'StepFun', plan: 'Token-Plus-月付-官方原价', updatedAt: NOW, extra: '983M credits left · until 31 Jan',
      limits: [{ label: 'Subscription', percent: 38.5625, resetsAt: null }] },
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

test('with the default shared list the StepFun card stays hidden', async ({ page }) => {
  await panel(page, {}, undefined);
  await expect(cards(page)).toHaveText(['Claude']);
});

test('a widget that picks StepFun shows its card', async ({ page }) => {
  await panel(page, { providers: ['stepfun'] }, ['claude']);
  await expect(cards(page)).toHaveText(['StepFun']);
});

test('the shared list can pick StepFun too', async ({ page }) => {
  await panel(page, {}, ['claude', 'stepfun']);
  await expect(cards(page)).toHaveText(['Claude', 'StepFun']);
});

test('a long plan name is ellipsized on a narrow card', async ({ page }) => {
  await panel(page, { providers: ['stepfun'] }, ['claude'], 4);
  const card = page.locator('.w-quotas .q-card').filter({ hasText: 'StepFun' });
  await expect(card).toHaveCount(1);
  const layout = await card.evaluate((el) => {
    const plan = el.querySelector('.q-plan');
    const name = el.querySelector('.q-name');
    const style = getComputedStyle(plan);
    return {
      planClient: plan.clientWidth,
      planScroll: plan.scrollWidth,
      planOverflow: style.overflow,
      planEllipsis: style.textOverflow,
      nameClient: name.clientWidth,
    };
  });
  expect(layout.planClient).toBeGreaterThan(0);
  expect(layout.planScroll).toBeGreaterThan(layout.planClient);
  expect(layout.planOverflow).toBe('hidden');
  expect(layout.planEllipsis).toBe('ellipsis');
  expect(layout.nameClient).toBeGreaterThan(0);
});

test('a short plan name stays whole on a narrow card', async ({ page }) => {
  const shortQuotas = {
    providers: [{ id: 'stepfun', name: 'StepFun', plan: 'Max', updatedAt: NOW,
      limits: [{ label: 'Subscription', percent: 38.5625, resetsAt: null }] }],
  };
  await panel(page, { providers: ['stepfun'] }, ['claude'], 4, shortQuotas);
  const plan = page.locator('.w-quotas .q-card .q-plan');
  const layout = await plan.evaluate((el) => ({ client: el.clientWidth, scroll: el.scrollWidth }));
  expect(layout.client).toBeGreaterThan(0);
  expect(layout.scroll).toBeLessThanOrEqual(layout.client);
});
