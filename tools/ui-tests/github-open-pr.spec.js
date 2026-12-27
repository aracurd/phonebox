const { test, expect } = require('@playwright/test');

// A row of the GitHub widget opens its pull request on the phone through the Android app, which builds the address
// itself from the repository and number. Without the app (a panel in a browser) the rows stay plain text.
const PAGES = [{ id: 'gh', title: 'GitHub', icon: '', enabled: true, widgets: [{ id: 'g', type: 'github', x: 0, y: 0, w: 12, h: 8, options: { notifications: true } }] }];

async function open(page, withApp, withHostBridge = false, language) {
  if (withApp) {
    await page.addInitScript((withHostBridge) => {
      window.__opened = [];
      window.Android = {
        openGitHubPullRequest: (key, repo, number) => { window.__opened.push([repo, number]); return true; },
        haptic: () => {},
      };
      if (withHostBridge) window.Android.openGitHubPullRequestHost = (key, repo, number, host) => {
        window.__opened.push([key, repo, number, host]);
        return true;
      };
      window.__phoneboxKey = 'test-key';
    }, withHostBridge);
  }
  await page.goto('/panel/');
  await page.evaluate(({ pages, language }) => {
    const cfg = JSON.parse(localStorage.getItem('pb-demo-config') || 'null') || {};
    const display = { ...cfg.display, ...(language ? { language } : {}) };
    localStorage.setItem('pb-demo-config', JSON.stringify({ ...cfg, display, pages, rules: [], shortcuts: cfg.shortcuts || [] }));
  }, { pages: PAGES, language });
  await page.reload();
  await expect(page.locator('.gh-pr .rp').first()).toBeVisible();
}

test('tapping a review request opens that pull request through the app', async ({ page }) => {
  await open(page, true);
  const row = page.locator('.gh-pr', { hasText: 'api#412' });
  await expect(row).toHaveClass(/\blink\b/);
  await row.click();
  expect(await page.evaluate(() => window.__opened)).toEqual([['acme/api', 412]]);
});

test('tapping one of my pull requests opens it too', async ({ page }) => {
  await open(page, true);
  await page.locator('.gh-pr', { hasText: 'web#1281' }).click();
  expect(await page.evaluate(() => window.__opened)).toEqual([['acme/web', 1281]]);
});

test('a pull request row can be opened from the keyboard too', async ({ page }) => {
  await open(page, true);
  const row = page.locator('.gh-pr', { hasText: 'api#412' });
  await expect(row).toHaveAttribute('role', 'button');
  await row.focus();
  await page.keyboard.press('Enter');
  await page.keyboard.press(' ');
  expect(await page.evaluate(() => window.__opened)).toEqual([['acme/api', 412], ['acme/api', 412]]);
});

test('without the app the rows are not links', async ({ page }) => {
  await open(page, false);
  await expect(page.locator('.gh-pr.link')).toHaveCount(0);
  await expect(page.locator('.gh-pr[role="button"], .gh-pr[tabindex]')).toHaveCount(0);
  await page.locator('.gh-pr', { hasText: 'api#412' }).click(); // nothing to call, and nothing throws
});

const enterprisePr = { repo: 'owner/repo', title: 'Enterprise review', number: 7, host: 'example.ghe.com' };
const publicPr = { repo: 'owner/repo', title: 'Public PR', number: 7, host: 'github.com' };
const enterpriseNote = { repo: 'owner/repo', title: 'Enterprise notification', type: 'PullRequest', number: 8, host: 'example.ghe.com' };

async function showSnapshot(page, snapshot = {}) {
  await page.evaluate(async (overrides) => {
    const { API, D, applyWork } = await import('/panel/main.js');
    const work = { ...D.work, github: overrides };
    const fetch = window.fetch;
    window.fetch = (url, init) => url === API + '/work' ? Promise.resolve(Response.json(work)) : fetch(url, init);
    applyWork(work);
  }, {
    hosts: [{ host: 'github.com', user: 'public-user' }, { host: 'example.ghe.com', user: 'enterprise-user' }],
    errors: [], notifications: 1, reviewRequests: [enterprisePr], myPrs: [publicPr], notificationItems: [enterpriseNote],
    ...snapshot,
  });
}

test('multi-host PR and notification rows show and open their own host', async ({ page }) => {
  await open(page, true, true);
  await showSnapshot(page);
  await expect(page.locator('.w-github .w-sum')).toHaveText('github.com @public-user · example.ghe.com @enterprise-user');
  const enterprise = page.locator('.gh-pr', { hasText: enterprisePr.title });
  const publicRow = page.locator('.gh-pr', { hasText: publicPr.title });
  const note = page.locator('.gh-pr', { hasText: enterpriseNote.title });
  await expect(enterprise.locator('.rp')).toHaveText('example.ghe.com · repo#7');
  await expect(publicRow.locator('.rp')).toHaveText('github.com · repo#7');
  await expect(note.locator('.rp')).toHaveText('example.ghe.com · repo#8');
  await enterprise.press('Enter');
  await publicRow.click();
  await note.click();
  expect(await page.evaluate(() => window.__opened)).toEqual([
    ['test-key', 'owner/repo', 7, 'example.ghe.com'], ['test-key', 'owner/repo', 7, 'github.com'],
    ['test-key', 'owner/repo', 8, 'example.ghe.com'],
  ]);
});

test('a bridge without host support cannot send an enterprise row to github.com', async ({ page }) => {
  await open(page, true);
  await showSnapshot(page);
  await expect(page.locator('.gh-pr', { hasText: enterprisePr.title })).not.toHaveClass(/\blink\b/);
  await expect(page.locator('.gh-pr', { hasText: enterpriseNote.title })).not.toHaveClass(/\blink\b/);
  await page.locator('.gh-pr', { hasText: publicPr.title }).click();
  expect(await page.evaluate(() => window.__opened)).toEqual([['owner/repo', 7]]);
});

for (const withHostBridge of [false, true]) {
  test(`malformed hosts stay unlinked on the ${withHostBridge ? 'host-aware' : 'legacy'} bridge`, async ({ page }) => {
    await open(page, true, withHostBridge);
    await showSnapshot(page, {
      reviewRequests: ['', null].map(host => ({ ...enterprisePr, host })),
      myPrs: [],
      notificationItems: [false, 0, 42].map(host => ({ ...enterpriseNote, host })),
    });
    const rows = page.locator('.gh-pr').filter({ has: page.locator('.rp') });
    await expect(rows).toHaveCount(5);
    for (const row of await rows.all()) await row.click();
    expect(await page.evaluate(() => window.__opened)).toEqual([]);
    await expect(page.locator('.gh-pr.link, .gh-pr[role="button"], .gh-pr[tabindex]')).toHaveCount(0);
  });
}

test('host errors have separate lines and keep the successful rows', async ({ page }) => {
  await open(page, false);
  await showSnapshot(page, {
    hosts: [{ host: 'github.com', user: 'public-user' }, { host: 'example.ghe.com' }, { host: 'github.example.com' }],
    errors: [{ host: 'example.ghe.com', error: 'Offline' }, { host: 'github.example.com', error: 'Timeout' }],
    reviewRequests: [], notificationItems: [],
  });
  await expect(page.locator('.gh-err > div')).toHaveText(['example.ghe.com: Offline', 'github.example.com: Timeout']);
  await expect(page.locator('.gh-err')).toBeInViewport({ ratio: 1 });
  await expect(page.locator('.gh-pr', { hasText: publicPr.title })).toBeVisible();
});

test('host errors replace the global fallback and use the panel language', async ({ page }) => {
  await open(page, false, false, 'fr');
  await showSnapshot(page, { error: 'GitHub request failed.', errors: [{ host: 'github.com', error: 'GitHub request failed.' }] });
  await expect(page.locator('.gh-err')).toHaveText('github.com: Échec de la requête GitHub.');
});

test('the global discovery error is translated in the panel language', async ({ page }) => {
  await open(page, false, false, 'fr');
  await showSnapshot(page, { error: 'Could not list GitHub hosts.', hosts: [], reviewRequests: [], myPrs: [], notificationItems: [] });
  await expect(page.locator('.gh-err')).toHaveText('GitHub: Impossible de détecter les hôtes GitHub.');
});

test('single-host labels stay compact and the hostless payload uses github.com on a new bridge', async ({ page }) => {
  await open(page, true, true);
  await showSnapshot(page, { user: 'enterprise-user', hosts: [{ host: 'example.ghe.com', user: 'enterprise-user' }] });
  await expect(page.locator('.w-github .w-sum')).toHaveText('@enterprise-user');
  await expect(page.locator('.gh-pr', { hasText: enterprisePr.title }).locator('.rp')).toHaveText('repo#7');
  await page.locator('.gh-pr', { hasText: enterpriseNote.title }).click();

  await showSnapshot(page, { user: 'public-user', hosts: undefined, myPrs: [{ ...publicPr, host: undefined }] });
  await expect(page.locator('.w-github .w-sum')).toHaveText('@public-user');
  await page.locator('.gh-pr', { hasText: publicPr.title }).click();
  expect(await page.evaluate(() => window.__opened)).toEqual([
    ['test-key', 'owner/repo', 8, 'example.ghe.com'], ['test-key', 'owner/repo', 7, 'github.com'],
  ]);
});
