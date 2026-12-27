// Settings › AI agents › DeepSeek Harness: its own setting card holding the approval switches, plus the one-click
// install/remove of the DSH phone-bridge bundle into a chosen DSH profile.
const { test, expect } = require('@playwright/test');

async function openDsh(page) {
  await page.goto('/settings/#s/ai/deepseek-harness');
  await expect(page.locator('#general .card[data-slug="deepseek-harness"]')).toBeVisible();
  await expect(page.locator('#dshPluginTarget option')).toHaveCount(2);
}

test('DeepSeek Harness has its own AI agents setting with the plugin install button and its switches', async ({ page }) => {
  await openDsh(page);
  const indexRow = page.locator('#nav .idx-group[data-area="ai"] a[data-slug="deepseek-harness"]');
  await expect(indexRow).toBeVisible();
  await expect(indexRow).toHaveText(/DeepSeek Harness/);

  const card = page.locator('#general .card[data-slug="deepseek-harness"]');
  await expect(card.locator('#dshPluginBtn')).toBeVisible();
  await expect(card.locator('#dshPluginBtn')).toHaveText('Install plugin');
  await expect(card.locator('#dshPluginTarget option')).toHaveText(['desktop', 'web']);
  await expect(card.locator('#dshPluginState')).toHaveText('Not installed in this profile');
  for (const bind of ['dsh.phoneApprovals', 'dsh.onlyWhenAway', 'dsh.timeoutSec', 'dsh.home'])
    await expect(card.locator(`[data-bind="${bind}"]`)).toHaveCount(1);

  // The DSH settings are no longer mixed into the AI coding agent approval prompt card.
  const approvals = page.locator('#general .card', { has: page.locator('h3', { hasText: 'AI coding agent permission prompts' }) });
  await expect(approvals.locator('[data-bind^="dsh."]')).toHaveCount(0);
  await expect(approvals.locator('h3')).not.toContainText('DeepSeek Harness');
});

test('the settings card installs and removes the plugin in the selected profile only', async ({ page }) => {
  await openDsh(page);
  const card = page.locator('#general .card[data-slug="deepseek-harness"]');

  await card.locator('#dshPluginTarget').selectOption('web');
  await expect(card.locator('#dshPluginState')).toHaveText('Not installed in this profile');
  await card.locator('#dshPluginBtn').click();
  await expect(card.locator('#dshPluginState')).toHaveText('Installed in this profile');
  await expect(card.locator('#dshPluginBtn')).toHaveText('Remove plugin');

  // The desktop profile was not touched.
  await card.locator('#dshPluginTarget').selectOption('desktop');
  await expect(card.locator('#dshPluginState')).toHaveText('Not installed in this profile');
  await expect(card.locator('#dshPluginBtn')).toHaveText('Install plugin');
  await card.locator('#dshPluginTarget').selectOption('web');
  await expect(card.locator('#dshPluginState')).toHaveText('Installed in this profile');

  await card.locator('#dshPluginBtn').click();
  await expect(card.locator('#dshPluginState')).toHaveText('Not installed in this profile');
  await expect(card.locator('#dshPluginBtn')).toHaveText('Install plugin');
});

test('the card follows the interface language, showing the Chinese strings in Chinese', async ({ page }) => {
  await openDsh(page);
  await page.evaluate(async () => {
    const r = await fetch('/api/settings');
    const cfg = await r.json();
    cfg.display = { ...(cfg.display || {}), language: 'zh' };
    await fetch('/api/settings', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(cfg) });
  });
  await page.reload();
  await expect(page.locator('#general .card[data-slug="deepseek-harness"]')).toBeVisible();
  const card = page.locator('#general .card[data-slug="deepseek-harness"]');
  await expect(card.locator('#dshPluginState')).toHaveText('未安装在此配置中');
  await expect(card.locator('#dshPluginBtn')).toHaveText('安装插件');
});

test('the install button shows progress, elapsed time and a completion state while the CLI works', async ({ page }) => {
  await openDsh(page);
  const card = page.locator('#general .card[data-slug="deepseek-harness"]');
  // The demo answers fetch in the page itself; wrap it to keep the install response pending like the real CLI does.
  await page.evaluate(() => {
    const realFetch = window.fetch;
    window.fetch = async (input, init = {}) => {
      const r = await realFetch(input, init);
      if (init.method === 'POST' && String(input).includes('/api/dsh/plugin?')) await new Promise((done) => setTimeout(done, 2500));
      return r;
    };
  });
  await card.locator('#dshPluginBtn').click();
  await expect(card.locator('#dshPluginBtn')).toHaveText('Install plugin…');
  await expect(card.locator('#dshPluginBtn')).toHaveAttribute('aria-disabled', 'true');
  await expect(card.locator('#dshPluginState')).toContainText('Install plugin…');
  await expect(card.locator('#dshPluginHint')).toContainText('Keep PhoneBox and DeepSeek Harness open');
  await expect(card.locator('#dshPluginState')).toContainText(/Install plugin… · [1-9]\d*s/);
  await expect(card.locator('#dshPluginState')).toHaveText('Installed in this profile', { timeout: 5000 });
  await expect(card.locator('#dshPluginBtn')).toHaveText('Remove plugin');
  await expect(card.locator('#dshPluginBtn')).toHaveAttribute('aria-disabled', 'false');
  await expect(card.locator('#dshPluginHint')).toHaveText('Restart DeepSeek Harness after installing or removing the plugin.');
});

test('a failed install is shown in the card instead of silently returning to the old state', async ({ page }) => {
  await openDsh(page);
  const card = page.locator('#general .card[data-slug="deepseek-harness"]');
  await page.evaluate(() => {
    const realFetch = window.fetch;
    window.fetch = async (input, init = {}) => {
      if (init.method === 'POST' && String(input).includes('/api/dsh/plugin?')) {
        await new Promise((done) => setTimeout(done, 200));
        return new Response('{"error":"failed"}', { status: 500, headers: { 'Content-Type': 'application/json' } });
      }
      return realFetch(input, init);
    };
  });
  await card.locator('#dshPluginBtn').click();
  await expect(card.locator('#dshPluginState')).toHaveText('Could not install or remove the plugin. Check the PhoneBox log and try again.');
  await expect(card.locator('#dshPluginBtn')).toHaveText('Install plugin');
  await expect(card.locator('#dshPluginBtn')).toHaveAttribute('aria-disabled', 'false');
});

test('the desktop profile offers the no-restart DSH Plugins page route with a copyable folder path', async ({ page }) => {
  await page.context().grantPermissions(['clipboard-read', 'clipboard-write']);
  await openDsh(page);
  const card = page.locator('#general .card[data-slug="deepseek-harness"]');
  const manual = card.locator('#dshManualInstall');
  await expect(manual).toBeVisible();
  await card.locator('#dshManualInstall summary').click();
  await expect(manual.locator('#dshPluginPath')).toHaveText('C:/Users/me/AppData/Local/PhoneBox/dsh-plugin');
  await expect(manual).toContainText('Add plugin');
  await expect(manual).toContainText('Enable now');
  await card.locator('#dshPluginCopy').click();
  await expect(card.locator('#dshPluginCopy')).toHaveText('✓');
  expect(await page.evaluate(() => navigator.clipboard.readText())).toBe('C:/Users/me/AppData/Local/PhoneBox/dsh-plugin');
  await card.locator('#dshPluginTarget').selectOption('web');
  await expect(manual).toBeHidden();
  await card.locator('#dshPluginTarget').selectOption('desktop');
  await expect(manual).toBeVisible();
});

test('the manual bundle path stays hidden while the extracted bundle folder is missing', async ({ page }) => {
  await page.goto('/settings/');
  await expect(page.locator('#nav a[data-slug="deepseek-harness"]')).toBeVisible();
  await page.evaluate(() => {
    const realFetch = window.fetch;
    window.fetch = async (input, init = {}) => {
      const r = await realFetch(input, init);
      if (String(input).includes('/api/dsh/plugin') && String(init.method || 'GET').toUpperCase() === 'GET') {
        const data = await r.clone().json();
        data.bundleReady = false;
        return new Response(JSON.stringify(data), { status: r.status, headers: { 'Content-Type': 'application/json' } });
      }
      return r;
    };
  });
  await page.evaluate(() => { location.hash = '#s/ai/deepseek-harness'; });
  const card = page.locator('#general .card[data-slug="deepseek-harness"]');
  await expect(card.locator('#dshPluginTarget option')).toHaveCount(2);
  await expect(card.locator('#dshPluginBtn')).toBeVisible();
  await expect(card.locator('#dshManualInstall')).toBeHidden();
});

test('the plugin list is requested only when the DSH card is opened', async ({ page }) => {
  await page.goto('/settings/');
  await expect(page.locator('#nav a[data-slug="deepseek-harness"]')).toBeVisible();
  await page.waitForTimeout(300);
  await expect(page.locator('#dshPluginTarget option')).toHaveCount(0);

  await page.evaluate(() => {
    const realFetch = window.fetch;
    window.__dshRequests = 0;
    window.fetch = async (...args) => {
      if (String(args[0]?.url ?? args[0]).includes('/api/dsh/plugin')) window.__dshRequests++;
      return realFetch.apply(window, args);
    };
  });
  await page.evaluate(() => { location.hash = '#s/ai/deepseek-harness'; });
  await expect(page.locator('#dshPluginTarget option')).toHaveCount(2);
  await expect.poll(() => page.evaluate(() => window.__dshRequests)).toBeGreaterThan(0);
});

test('a late target refresh cannot overwrite the state after an install', async ({ page }) => {
  await openDsh(page);
  const card = page.locator('#general .card[data-slug="deepseek-harness"]');
  await page.evaluate(() => {
    window.__dshGets = 0;
    window.__dshFirstGetReleased = false;
    const realFetch = window.fetch;
    window.fetch = async (input, init = {}) => {
      const url = String(input);
      if (url.includes('/api/dsh/plugin') && String(init.method || 'GET').toUpperCase() === 'GET') {
        const call = ++window.__dshGets;
        const r = await realFetch(input, init);
        if (call === 1) {
          const body = await r.clone().text();
          await new Promise((done) => { window.__dshReleaseFirstGet = done; });
          window.__dshFirstGetReleased = true;
          return new Response(body, { status: r.status, headers: { 'Content-Type': 'application/json' } });
        }
        return r;
      }
      return realFetch(input, init);
    };
  });
  await page.evaluate(() => { location.hash = '#pages'; });
  await page.evaluate(() => { location.hash = '#s/ai/deepseek-harness'; });
  await expect.poll(() => page.evaluate(() => typeof window.__dshReleaseFirstGet === 'function')).toBe(true);
  await expect(card).toBeVisible();
  await card.locator('#dshPluginBtn').click();
  await expect(card.locator('#dshPluginState')).toHaveText('Installed in this profile');
  await expect(card.locator('#dshPluginBtn')).toHaveText('Remove plugin');
  await page.evaluate(() => window.__dshReleaseFirstGet());
  await expect.poll(() => page.evaluate(() => window.__dshFirstGetReleased)).toBe(true);
  await page.waitForTimeout(100);
  await expect(card.locator('#dshPluginState')).toHaveText('Installed in this profile');
  await expect(card.locator('#dshPluginBtn')).toHaveText('Remove plugin');
});

test('the install button keeps its busy guard through a reopened card and target refresh', async ({ page }) => {
  await openDsh(page);
  const card = page.locator('#general .card[data-slug="deepseek-harness"]');
  await page.evaluate(() => {
    window.__dshPosts = 0;
    window.__dshGets = 0;
    window.__dshReleaseRefresh = null;
    const realFetch = window.fetch;
    window.fetch = async (input, init = {}) => {
      const url = String(input);
      const method = String(init.method || 'GET').toUpperCase();
      if (url.includes('/api/dsh/plugin')) {
        if (method === 'POST' || method === 'DELETE') {
          window.__dshPosts++;
          return realFetch(input, init);
        }
        if (method === 'GET') {
          const call = ++window.__dshGets;
          const r = await realFetch(input, init);
          if (call === 1 && window.__dshPosts > 0) {
            const body = await r.clone().text();
            await new Promise((done) => { window.__dshReleaseRefresh = done; });
            return new Response(body, { status: r.status, headers: { 'Content-Type': 'application/json' } });
          }
          return r;
        }
      }
      return realFetch(input, init);
    };
  });

  await card.locator('#dshPluginBtn').click();
  await expect(card.locator('#dshPluginBtn')).toHaveAttribute('aria-disabled', 'true');
  await expect.poll(() => page.evaluate(() => typeof window.__dshReleaseRefresh === 'function')).toBe(true);
  await page.evaluate(() => { location.hash = '#pages'; });
  await page.evaluate(() => { location.hash = '#s/ai/deepseek-harness'; });
  await expect(card).toBeVisible();
  await page.waitForTimeout(150);
  expect(await page.evaluate(() => window.__dshGets)).toBe(1);
  await card.locator('#dshPluginBtn').click({ force: true });
  expect(await page.evaluate(() => window.__dshPosts)).toBe(1);
  await page.evaluate(() => window.__dshReleaseRefresh());
  await expect(card.locator('#dshPluginState')).toHaveText('Installed in this profile', { timeout: 5000 });
  await expect(card.locator('#dshPluginBtn')).toHaveText('Remove plugin');
  await expect(card.locator('#dshPluginBtn')).toHaveAttribute('aria-disabled', 'false');
  expect(await page.evaluate(() => window.__dshPosts)).toBe(1);
});
