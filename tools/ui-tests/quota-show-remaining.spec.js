const { test, expect } = require('@playwright/test');

// AI quotas, CodexBar and Quota ring show used % by default. Setting showRemaining: true flips the displayed value,
// ring/bar fill and pace marker to remaining % while keeping warning/critical colours driven by true usage.
const NOW = Date.now();
const quotas = {
  providers: [{
    id: 'antigravity', name: 'Antigravity', plan: 'Pro', updatedAt: NOW, extra: '', error: null, source: 'local',
    limits: [
      { label: '5-hour (Gemini)', percent: 25.6, resetsAt: NOW + 2 * 3600_000, windowSec: 18000, severity: 'normal' },
      { label: 'Weekly (Claude/GPT)', percent: 96, resetsAt: NOW + 3 * 86400_000, windowSec: 604800, severity: 'critical' },
    ],
  }],
};

async function load(page, widget) {
  await page.setViewportSize({ width: 780, height: 360 });
  await page.goto('/panel/style.css');
  await page.evaluate((w) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display: { idleReturnSec: 0 },
      pages: [{ id: 'q', title: 'Quotas', widgets: [w] }] }));
  }, widget);
  await page.goto('/panel/');
  await page.evaluate(async (q) => {
    const { D, emit } = await import('/panel/main.js');
    D.quotas = q;
    emit('quotas');
  }, quotas);
}

test('quotas shows used percentage by default', async ({ page }) => {
  await load(page, { id: 'q1', type: 'quotas', x: 0, y: 0, w: 12, h: 6, options: { providers: ['antigravity'] } });
  await expect(page.locator('.q-pct')).toHaveText(['26%', '96%']);
  await expect(page.locator('.q-left')).toHaveCount(0);
});

test('quotas showRemaining: true displays remaining percentage and keeps critical severity', async ({ page }) => {
  await load(page, { id: 'q1', type: 'quotas', x: 0, y: 0, w: 12, h: 6, options: { providers: ['antigravity'], showRemaining: true } });
  await expect(page.locator('.q-pct')).toHaveText(['74%', '4%']);
  await expect(page.locator('.q-left')).toHaveText(['74% left', '4% left']);
  const criticalColor = await page.locator('.q-dial').nth(1).evaluate((el) => el.style.getPropertyValue('--qc'));
  expect(criticalColor).toBe('var(--err)');
});

test('quotaring showRemaining: true displays remaining percentage in single and bars layouts', async ({ page }) => {
  await load(page, { id: 'r1', type: 'quotaring', x: 0, y: 0, w: 4, h: 4, options: { provider: 'antigravity', layout: 'single', limit: '0', showRemaining: true } });
  await expect(page.locator('.w-quotaring .g-val')).toContainText('74');

  await load(page, { id: 'r2', type: 'quotaring', x: 0, y: 0, w: 6, h: 4, options: { provider: 'antigravity', layout: 'bars', limit: '0', limit2: '1', showRemaining: true } });
  await expect(page.locator('.qr-bar-pct')).toHaveText(['74%', '4%']);
  const barWidth = await page.locator('.qr-bar-fill').nth(1).evaluate((el) => el.style.width);
  expect(barWidth).toBe('4%');
});
