const { test, expect } = require('@playwright/test');

test('Copilot sessions show their own glyph and details label', async ({ page }) => {
  await page.goto('/panel/');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' },
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 's', type: 'sessions', x: 0, y: 0, w: 7, h: 6, options: {} }] }],
    }));
  });
  await page.reload();
  await page.evaluate(async () => {
    const { D, emit, agentClock } = await import('/panel/main.js');
    window.onAppPause(true);
    const now = agentClock();
    D.work = { sessions: [{ id: 'copilot:s', tool: 'copilot', name: 'repo', project: 'repo', status: 'busy', since: now, startedAt: now }],
      github: { user: null, notifications: 0, reviewRequests: [], myPrs: [], error: null },
      workbuddy: { installed: false, approvals: false, sessions: false } };
    emit('work');
  });
  const row = page.locator('button.sess', { has: page.locator('.tl.copilot') });
  await expect(row.locator('.tl.copilot')).toHaveText('✦');
  await row.click();
  await expect(page.locator('.session-panel-head')).toContainText('GitHub Copilot');
});
