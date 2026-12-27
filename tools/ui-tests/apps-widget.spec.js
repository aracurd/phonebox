const { test, expect } = require('@playwright/test');

// The All apps widget against the web demo's app list (/api/apps). The demo serves no icons, so the tests answer
// /api/apps/icon with a small picture.
async function show(page, options = {}) {
  await page.route('**/api/apps/icon**', (route) => route.fulfill({
    contentType: 'image/svg+xml',
    body: '<svg xmlns="http://www.w3.org/2000/svg" width="44" height="44"><rect width="44" height="44" fill="teal"/></svg>',
  }));
  await page.goto('/panel/style.css');
  await page.evaluate((options) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [],
      pages: [{ id: 'apps-page', title: 'Apps', widgets: [{ id: 'apps', type: 'apps', x: 0, y: 0, w: 12, h: 6, options }] }],
    }));
  }, options);
  await page.goto('/panel/');
  const widget = page.locator('[data-id="apps-page"] .w-apps');
  await expect(widget.locator('.ap-tile').first()).toBeVisible();
  return widget;
}

test('tapping an app keeps the other tiles and their icons, and marks the tapped tile busy (#2052)', async ({ page }) => {
  const widget = await show(page, { confirm: false });
  await expect.poll(() => widget.locator('img.ap-ico').count()).toBeGreaterThan(3);
  // hold the open request so the busy state can be seen
  await page.evaluate(() => {
    const real = window.fetch;
    window.__release = null;
    window.fetch = (...a) => (String(a[0]).includes('/apps/open')
      ? new Promise((resolve) => { window.__release = () => resolve(real(...a)); })
      : real(...a));
    window.__icons = [...document.querySelectorAll('[data-id="apps-page"] .ap-tile')]
      .map((tile) => [tile.title, tile, tile.querySelector('img.ap-ico')]);
  });

  const tapped = widget.locator('.ap-tile[title="Mail"]');
  await tapped.click();
  await expect(tapped).toHaveClass(/\bbusy\b/);
  await expect.poll(() => page.evaluate(() => !!window.__release)).toBe(true);
  const same = () => page.evaluate(() => window.__icons.every(([title, tile, img]) => {
    const now = document.querySelector(`[data-id="apps-page"] .ap-tile[title="${title}"]`);
    return now === tile && (!img || now.querySelector('img.ap-ico') === img);
  }));
  expect(await same()).toBe(true);

  await page.evaluate(() => window.__release());
  await expect(tapped).not.toHaveClass(/\bbusy\b/);
  expect(await same()).toBe(true);
});

test('with confirm on, the first tap arms only that tile and keeps the icons', async ({ page }) => {
  const widget = await show(page);
  await expect.poll(() => widget.locator('img.ap-ico').count()).toBeGreaterThan(3);
  await page.evaluate(() => {
    window.__imgs = [...document.querySelectorAll('[data-id="apps-page"] img.ap-ico')];
  });
  const tile = widget.locator('.ap-tile[title="Notes"]');
  await tile.click();
  await expect(tile).toHaveClass(/\barmed\b/);
  await expect(tile.locator('.ap-name')).toHaveText('Tap again to open');
  await expect(widget.locator('.ap-tile.armed')).toHaveCount(1);
  expect(await page.evaluate(() => window.__imgs.every((img) => img.isConnected))).toBe(true);
});

test('a search still narrows and restores the list with the same tiles', async ({ page }) => {
  const widget = await show(page);
  const all = await widget.locator('.ap-tile').count();
  await page.evaluate(() => { window.__music = document.querySelector('[data-id="apps-page"] .ap-tile[title="Music"]'); });
  await widget.locator('.ap-search').fill('mu');
  await expect(widget.locator('.ap-tile')).toHaveCount(1);
  await widget.locator('.ap-search').fill('');
  await expect(widget.locator('.ap-tile')).toHaveCount(all);
  expect(await page.evaluate(() => window.__music === document.querySelector('[data-id="apps-page"] .ap-tile[title="Music"]'))).toBe(true);
});

const names = (widget) => widget.locator('.ap-tile').evaluateAll((tiles) => tiles.map((tile) => tile.title));
const savedPinned = (page) => page.evaluate(() => JSON.parse(localStorage.getItem('pb-demo-config')).pages[0].widgets[0].options.pinned);

test('a star puts an app first, saved on the computer, without opening it (#947)', async ({ page }) => {
  const widget = await show(page, { pinned: 'safari' });
  let opened = 0;
  await page.exposeFunction('__opened', () => { opened++; });
  await page.evaluate(() => {
    const real = window.fetch;
    window.fetch = (...a) => { if (String(a[0]).includes('/apps/open')) window.__opened(); return real(...a); };
  });
  expect((await names(widget)).slice(0, 2)).toEqual(['Safari', 'Calculator']);
  await expect(widget.locator('.ap-star:visible')).toHaveCount(0);
  const button = widget.locator('.ap-favs');
  await expect(button).toHaveAttribute('aria-label', 'Favourites');
  await button.click();
  await expect(widget.locator('.ap-star.on')).toHaveCount(1);
  const before = await names(widget);
  await widget.locator('.ap-tile[title="Music"]').click();
  await expect(widget.locator('.ap-tile[title="Music"] .ap-star')).toHaveClass(/\bon\b/);
  // written by hand in another case, Safari is still the same app
  await widget.locator('.ap-tile[title="Safari"]').click();
  await expect(widget.locator('.ap-tile[title="Safari"] .ap-star')).not.toHaveClass(/\bon\b/);
  expect(await savedPinned(page)).toBe('Music');
  expect(await names(widget)).toEqual(before); // nothing jumps under the finger while choosing
  await button.click();
  await expect(widget.locator('.ap-star:visible')).toHaveCount(0);
  expect((await names(widget)).slice(0, 2)).toEqual(['Music', 'Calculator']);
  expect(opened).toBe(0);
  // still there after a restart of the panel
  await page.reload();
  await expect.poll(async () => (await names(widget))[0]).toBe('Music');
});

test('settings changed on the computer meanwhile are not written over by a star', async ({ page }) => {
  const widget = await show(page, { pinned: 'Mail' });
  await widget.locator('.ap-favs').click();
  await page.evaluate(() => {
    localStorage.setItem('pb-demo-version', JSON.stringify(JSON.parse(localStorage.getItem('pb-demo-version') || '1') + 1));
    document.querySelector('[data-id="apps-page"] .ap-tile[title="Zoom"]').click();
  });
  await expect(page.getByText('The settings were changed on the computer, try again')).toBeVisible();
  expect(await savedPinned(page)).toBe('Mail');
  // the settings were read again: the next tap is saved
  const zoom = widget.locator('.ap-tile[title="Zoom"]');
  await expect(zoom).toBeEnabled();
  await zoom.click();
  await expect(zoom.locator('.ap-star')).toHaveClass(/\bon\b/);
  expect(await savedPinned(page)).toBe('Mail, Zoom');
});

// Holds the answer of a star back until window.__answer() is called; the save itself is done at once.
const holdAnswer = (page) => page.evaluate(() => {
  const real = window.fetch;
  window.fetch = async (...a) => {
    const r = await real(...a);
    if (String(a[0]).includes('/app-favorite')) await new Promise((done) => { window.__answer = done; });
    return r;
  };
});

test('settings read again during a save do not end the choosing', async ({ page }) => {
  const widget = await show(page, { confirm: false });
  const before = await names(widget);
  await widget.locator('.ap-favs').click();
  await holdAnswer(page);
  await widget.locator('.ap-tile[title="Music"]').click();
  await expect.poll(() => page.evaluate(() => !!window.__answer)).toBe(true);
  await page.evaluate(() => { window.__old = document.querySelector('[data-id="apps-page"] .w-apps'); });
  await page.evaluate(async () => (await import(document.querySelector('script[type=module]').src)).loadConfig());
  expect(await page.evaluate(() => window.__old.isConnected)).toBe(false); // the widget was drawn anew
  await page.evaluate(() => window.__answer());
  await expect(widget.locator('.ap-tile[title="Music"] .ap-star')).toHaveClass(/\bon\b/);
  expect(await names(widget)).toEqual(before);
  await widget.locator('.ap-favs').click();
  await expect.poll(async () => (await names(widget))[0]).toBe('Music');
});

test('Done before the answer still shows the new order', async ({ page }) => {
  const widget = await show(page);
  await widget.locator('.ap-favs').click();
  await holdAnswer(page);
  await widget.locator('.ap-tile[title="Music"]').click();
  await expect.poll(() => page.evaluate(() => !!window.__answer)).toBe(true);
  await widget.locator('.ap-favs').click();
  await page.evaluate(() => window.__answer());
  await expect.poll(async () => (await names(widget))[0]).toBe('Music');
});

test('a phone turned during a save goes on choosing, waits for the save and shows it', async ({ page }) => {
  const widget = await show(page, { confirm: false });
  await widget.locator('.ap-favs').click();
  await holdAnswer(page);
  await widget.locator('.ap-tile[title="Music"]').click();
  await expect.poll(() => page.evaluate(() => !!window.__answer)).toBe(true);
  await page.evaluate(() => { window.__old = document.querySelector('[data-id="apps-page"] .w-apps'); });
  await page.setViewportSize({ width: 400, height: 800 });
  await expect.poll(() => page.evaluate(() => window.__old.isConnected)).toBe(false); // drawn anew for the other way up
  const mail = widget.locator('.ap-tile[title="Mail"]');
  await expect(mail.locator('.ap-star')).toBeVisible();
  await expect(mail).toBeDisabled(); // the save before it is still under way
  await page.evaluate(() => window.__answer());
  await expect(widget.locator('.ap-tile[title="Music"] .ap-star')).toHaveClass(/\bon\b/);
  await page.evaluate(() => { window.__answer = null; });
  await mail.click();
  await expect.poll(() => page.evaluate(() => !!window.__answer)).toBe(true);
  await page.evaluate(() => window.__answer());
  await expect(mail.locator('.ap-star')).toHaveClass(/\bon\b/);
  expect(await savedPinned(page)).toBe('Music, Mail');
});

test('a late answer does not bring back a star taken away on another phone', async ({ page }) => {
  const widget = await show(page);
  await widget.locator('.ap-favs').click();
  await holdAnswer(page);
  await widget.locator('.ap-tile[title="Music"]').click();
  await expect.poll(() => page.evaluate(() => !!window.__answer)).toBe(true);
  await page.evaluate(async () => {
    const c = JSON.parse(localStorage.getItem('pb-demo-config')); // the other phone: Music off, Mail on
    c.pages[0].widgets[0].options.pinned = 'Mail';
    localStorage.setItem('pb-demo-config', JSON.stringify(c));
    localStorage.setItem('pb-demo-version', JSON.stringify(JSON.parse(localStorage.getItem('pb-demo-version') || '1') + 1));
    await (await import(document.querySelector('script[type=module]').src)).loadConfig();
    window.__answer();
  });
  await expect(widget.locator('.ap-tile[title="Mail"]')).toBeEnabled(); // the save is settled
  await expect(widget.locator('.ap-tile[title="Mail"] .ap-star')).toHaveClass(/\bon\b/);
  await expect(widget.locator('.ap-tile[title="Music"] .ap-star')).not.toHaveClass(/\bon\b/);
  await widget.locator('.ap-favs').click();
  expect((await names(widget))[0]).toBe('Mail');
});

test('a saved star shows also when the settings could not be read again after it', async ({ page }) => {
  const widget = await show(page);
  await widget.locator('.ap-favs').click();
  await page.evaluate(async () => {
    const main = await import(document.querySelector('script[type=module]').src);
    const real = window.fetch;
    let away = false;
    window.fetch = async (...a) => {
      const url = String(a[0]);
      if (away && !url.includes('/apps')) throw new TypeError('network');
      if (!url.includes('/app-favorite')) return real(...a);
      await main.loadConfig(true); // read from before the save, while the save runs
      const r = await real(...a);
      away = true;
      return r;
    };
  });
  await widget.locator('.ap-tile[title="Music"]').click();
  await expect(widget.locator('.ap-tile[title="Music"] .ap-star')).toHaveClass(/\bon\b/);
  // and the panel holds the version of that save, for the next star
  expect(await page.evaluate(async () => String((await import(document.querySelector('script[type=module]').src)).cfgVersion)))
    .toBe(await page.evaluate(() => localStorage.getItem('pb-demo-version')));
});

test('a save whose answer was lost shows all the same', async ({ page }) => {
  const widget = await show(page);
  await widget.locator('.ap-favs').click();
  await page.evaluate(() => {
    const real = window.fetch;
    window.fetch = async (...a) => { const r = await real(...a); if (String(a[0]).includes('/app-favorite')) throw new TypeError('network'); return r; };
  });
  await widget.locator('.ap-tile[title="Music"]').click();
  await expect(widget.locator('.ap-tile[title="Music"] .ap-star')).toHaveClass(/\bon\b/);
});
