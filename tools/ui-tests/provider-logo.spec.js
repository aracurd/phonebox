const { test, expect } = require('@playwright/test');

test('Codex has a separate copy of its mark in sessions, details, quota cards and each ring layout', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    const ring = (layout, x, w) => ({
      id: layout, type: 'quotaring', x, y: 3, w, h: 3,
      options: { provider: 'codex', layout, limit: '0', limit2: '1' },
    });
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' },
      pages: [{ id: 'one', title: 'One', widgets: [
        { id: 'sessions', type: 'sessions', x: 0, y: 0, w: 6, h: 3, options: {} },
        { id: 'quotas', type: 'quotas', x: 6, y: 0, w: 6, h: 3, options: { providers: ['codex'] } },
        ring('single', 0, 3), ring('dual', 3, 3), ring('bars', 6, 6),
      ] }],
    }));
  });
  await page.goto('/panel/');
  const session = page.locator('.sess .tl.codex').first();
  await expect(session.locator('svg')).toHaveCSS('width', '14px');
  await expect(page.locator('.sess .tl.claude').first()).toHaveText('✳\uFE0E');
  await expect(page.locator('.q-logo svg')).toBeVisible();
  await expect(page.locator('.w-quotaring .g-label svg')).toHaveCount(2);
  await expect(page.locator('.qr-logo svg')).toBeVisible();
  await session.click();
  const heading = page.locator('.session-panel-head');
  await expect(heading).toContainText('Codex');
  await expect(heading.locator('svg.codex-logo')).toBeVisible();
  await expect(session.locator('svg')).toBeVisible();
});

test('the approval mark stays dark on e-ink and clears when a text provider takes over', async ({ page }) => {
  // Exercise the panel's replaceChildren fallback for Chromium 80.
  await page.addInitScript(() => { delete Element.prototype.replaceChildren; });
  await page.goto('/panel/style.css');
  await page.evaluate(() => localStorage.setItem('pb-demo-config', JSON.stringify({
    display: { language: 'en', theme: 'white', eInk: true, eInkContrast: true }, night: { enabled: false },
  })));
  await page.goto('/panel/');
  await expect(page.locator('body')).toHaveClass(/e-ink-contrast/);
  const ask = source => page.evaluate(source => window.PhoneBoxDemo.ask({ source, tool: 'Run a command', detail: 'npm test' }), source);
  await ask('Codex');
  const logo = page.locator('#apLogo');
  await expect(logo.locator('svg')).toHaveCSS('fill', 'rgb(0, 0, 0)');
  await page.locator('#apDeny').click();
  await expect(page.locator('#approval')).toBeHidden();
  await ask('Claude Code');
  await expect(logo).toHaveText('✳\uFE0E');
  await expect(logo.locator('svg')).toHaveCount(0);
});
