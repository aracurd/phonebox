const { test, expect } = require('@playwright/test');

// The edition filter and the Global row badge (Step 3, #1979): both exist only
// where the agent reports BOTH editions installed — a single-edition machine's
// frame (or an older agent's, without the editions field) draws no edition
// anything. The bar sits between the headline and the list; the badge rides at
// the row's end, where the stale badge is. The labels follow the official
// product names: China Edition / Global Edition (中国版 / 国际版).

async function load(page, language = 'en') {
  await page.goto('/panel/');
  await page.evaluate((lang) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [],
      display: { language: lang },
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 's', type: 'sessions', x: 0, y: 0, w: 7, h: 6, options: {} }] }],
    }));
  }, language);
  await page.reload();
}

// One CN chat, one Global chat and one Claude chat on the same frame,
// answered from the agent's /api/work itself. The demo replaces fetch
// with its own offline mock — a Playwright route would never see the
// call — and it polls /api/work every 3 s, so a frame written straight
// into D.work is overwritten before an assertion can read it. We answer
// every poll with our frame instead; `editions` mirrors
// D.work.workbuddy.editions (undefined = an older agent's frame without it).
async function setWork(page, editions) {
  await page.evaluate((editions) => {
    const real = window.fetch;
    window.fetch = async (...args) => {
      const path = new URL(String(args[0]), location.href).pathname;
      if (path !== '/agent/api/work') return real(...args); // history / usage / conversation pass through
      const body = {
        sessions: [
          { id: 'workbuddy:cn-task', tool: 'workbuddy', name: 'cn task', project: 'cn task', status: 'busy', waitingFor: null,
            since: Date.now() - 60_000, startedAt: Date.now() - 120_000, heartbeat: Date.now() - 5_000, recent: true, outcome: null, pid: 100 },
          { id: 'workbuddy-ai:gl-task', tool: 'workbuddy', name: 'gl task', project: 'gl task', status: 'completed', waitingFor: null,
            since: Date.now() - 60_000, startedAt: Date.now() - 120_000, heartbeat: Date.now() - 5_000, recent: true, outcome: null, pid: 101 },
          { id: 'claude:9', tool: 'claude', name: 'api-gateway', project: 'api-gateway', status: 'busy', waitingFor: null,
            since: Date.now() - 60_000, startedAt: Date.now() - 120_000, outcome: null },
        ],
        github: { user: null, notifications: 0, reviewRequests: [], myPrs: [], error: null },
        workbuddy: { installed: true, approvals: false, sessions: true, ...(editions ? { editions } : {}) },
      };
      return new Response(JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } });
    };
  }, editions);
  // two poll cycles: the panel reads /api/work every 3 s
  await page.waitForTimeout(6000);
}

test('the filter and the edition badges appear only where both editions run', async ({ page }) => {
  await load(page);
  // both editions: the bar shows with its three buttons, and each
  // WorkBuddy chat wears its edition's badge — red for CN, blue for
  // Global (the badge used to be Global-only; a CN chat read as the
  // default and stayed unbadged). Claude carries no edition at all.
  await setWork(page, ['cn', 'global']);
  await expect(page.locator('.wb-editions')).toBeVisible();
  await expect(page.locator('.wb-edition')).toHaveCount(3);
  const glRow = page.locator('button.sess', { hasText: 'gl task' });
  await expect(glRow.locator('.edition-badge')).toHaveText('Global Edition');
  const cnRow = page.locator('button.sess', { hasText: 'cn task' });
  await expect(cnRow.locator('.edition-badge')).toHaveText('China Edition');
  await expect(cnRow.locator('.edition-badge.edition-cn')).toHaveCount(1);
  await expect(page.locator('button.sess', { hasText: 'api-gateway' }).locator('.edition-badge')).toHaveCount(0);

  // a single edition (the machine that started this all): no bar, no badge
  await setWork(page, ['cn']);
  await expect(page.locator('.wb-editions')).toBeHidden();
  await expect(page.locator('.edition-badge')).toHaveCount(0);

  // an older agent sends no editions field at all: nothing changes here either
  await setWork(page, undefined);
  await expect(page.locator('.wb-editions')).toBeHidden();
  await expect(page.locator('.edition-badge')).toHaveCount(0);
});

test('the filter narrows the list and All brings every row back', async ({ page }) => {
  await load(page);
  await setWork(page, ['cn', 'global']);
  await expect(page.locator('.wb-editions')).toBeVisible();
  await expect(page.locator('button.sess')).toHaveCount(3);

  // China Edition: the CN chat only — the Global chat and Claude's row stand down
  await page.locator('.wb-edition[data-edition="cn"]').click();
  await expect(page.locator('button.sess')).toHaveCount(1);
  await expect(page.locator('button.sess', { hasText: 'cn task' })).toHaveCount(1);
  await expect(page.locator('.wb-edition[data-edition="cn"]')).toHaveAttribute('aria-pressed', 'true');

  // Global Edition: the badged chat only. The frame keeps flowing while the
  // user picks, so the assertion runs against a repainted list — the choice
  // survives it.
  await page.locator('.wb-edition[data-edition="global"]').click();
  await expect(page.locator('button.sess', { hasText: 'gl task' })).toHaveCount(1);
  await expect(page.locator('.wb-edition[data-edition="global"]')).toHaveAttribute('aria-pressed', 'true');

  // All: the pressed state moves and every row returns
  await page.locator('.wb-edition[data-edition="all"]').click();
  await expect(page.locator('button.sess', { hasText: 'cn task' })).toHaveCount(1);
  await expect(page.locator('button.sess', { hasText: 'gl task' })).toHaveCount(1);
  await expect(page.locator('button.sess', { hasText: 'api-gateway' })).toHaveCount(1);
});
