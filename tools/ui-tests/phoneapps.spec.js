const { test, expect } = require('@playwright/test');

// Like alarm.spec.js, use the real panel and demo config with a native bridge stub.
test.use({ timezoneId: 'UTC', locale: 'en-US' });
const NOW = new Date('2026-01-01T12:00:00Z');
const ICON_REQUESTS = new WeakMap();
const APPS = [
  { id: 'org.mozilla.firefox', name: 'Firefox', iconVersion: '1' },
  { id: 'org.example.calendar', name: 'Calendar' },
];

// app: true for the PhoneBox app, 'old' for an app from before this widget (a bridge without its calls), false for a
// browser. ready: false answers "null" (the phone is still reading the list) until window.__ready is set.
async function openWidget(page, { app = true, apps = APPS, options = {}, display = {}, w = 6, h = 4, ready = true, extraPage = false, badges } = {}) {
  await page.clock.install({ time: NOW });
  const requests = [];
  ICON_REQUESTS.set(page, requests);
  await page.route('**/phoneicons/**', async (route) => {
    const request = route.request();
    const headers = await request.allHeaders();
    requests.push({ url: request.url(), headers });
    // Match the native handler's panel-only access rather than accepting plain image requests.
    if (request.method() !== 'GET' || headers['x-phonebox-panel'] !== '1') {
      await route.fulfill({ status: 403, body: '' });
      return;
    }
    // the phone answers 204 for an icon that is not in its cache (cleared by the system)
    if (request.url().includes('.gone.')) { await route.fulfill({ status: 204, body: '' }); return; }
    await route.fulfill({
      contentType: 'image/svg+xml',
      body: '<svg xmlns="http://www.w3.org/2000/svg" width="44" height="44"><rect width="44" height="44" fill="purple"/></svg>',
    });
  });
  await page.addInitScript(({ app, apps, options, display, w, h, ready, extraPage, badges }) => {
    const config = JSON.stringify({
      display: { language: 'en', ...display }, night: { enabled: false }, rules: [], shortcuts: [],
      pages: [{ id: 'apps', title: 'Apps', widgets: [
        { id: 'pa', type: 'phoneapps', x: 0, y: 0, w, h, options },
      ] }, ...(extraPage ? [{ id: 'other', title: 'Other', widgets: [] }] : [])],
    });
    localStorage.setItem('cfg', config);
    localStorage.setItem('pb-demo-config', config);
    window.__phoneApps = apps;
    window.__launched = [];
    window.__info = [];
    window.__ready = ready;
    // a browser: keep the web demo from installing its pretend bridge
    if (!app) { Object.defineProperty(window, 'Android', { get: () => undefined, set() {} }); return; }
    if (app === 'old') { window.Android = { haptic() {}, battery: () => 'null' }; return; }
    window.Android = {
      phoneApps: () => (window.__ready ? JSON.stringify(window.__phoneApps) : 'null'),
      launchApp: (key, id) => { window.__launched.push(id); return true; },
      appInfo: (key, id) => { window.__info.push(id); return true; },
      haptic() {},
    };
    // undefined: an app from before the badges; null: the phone's badge switch is off
    if (badges !== undefined) {
      window.__badges = badges;
      window.__badgeReads = 0;
      window.Android.appBadges = () => { window.__badgeReads++; return JSON.stringify(window.__badges); };
      window.Android.openPhoneMedia = () => { window.__opened = true; };
    }
  }, { app, apps, options, display, w, h, ready, extraPage, badges });
  await page.goto('/panel/');
  const widget = page.locator('.w-phoneapps');
  await expect(widget).toBeVisible();
  await page.clock.pauseAt(new Date('2026-01-01T12:01:00Z'));
  return widget;
}

async function expectIcon(page, tile, path) {
  const url = new URL(path, page.url()).href;
  await expect.poll(() => ICON_REQUESTS.get(page).some((request) =>
    request.url === url && request.headers['x-phonebox-panel'] === '1')).toBe(true);
  const image = tile.locator('img');
  await expect(image).toHaveAttribute('src', /^blob:/);
  await expect.poll(() => image.evaluate((img) => img.complete && img.naturalWidth > 0)).toBe(true);
}

async function saveScreenshot(page, name) {
  await page.evaluate(() => document.fonts.ready);
  const path = test.info().outputPath(name);
  await page.screenshot({ path, fullPage: true, animations: 'disabled' });
  await test.info().attach(name, { path, contentType: 'image/png' });
  console.log(`Phoneapps screenshot: ${path}`);
}

async function refresh(page) {
  // Advance the existing ten-minute refresh, without calling widget internals.
  await page.clock.fastForward(10 * 60_000 + 2_000);
  await page.clock.runFor(1_000);
}

for (const { app, text } of [
  { app: false, text: "Open this page in the PhoneBox app to see the device's apps" },
  { app: 'old', text: 'Update the PhoneBox app on this device to see its apps' },
]) {
  test(`without the bridge calls (${app === false ? 'a browser' : 'an older app'}) it shows a message without throwing`, async ({ page }) => {
    const errors = [];
    page.on('pageerror', (error) => errors.push(error.message));
    const widget = await openWidget(page, { app });
    await expect(widget.locator('.empty')).toHaveText(text);
    await expect(widget.locator('.empty')).toBeVisible();
    await expect(widget.locator('.ap-tile')).toHaveCount(0);
    await expect(widget.locator('.ap-count')).toHaveText('');
    expect(errors).toEqual([]);
  });
}

test('the message is in the panel language', async ({ page }) => {
  const widget = await openWidget(page, { app: 'old', display: { language: 'tr' } });
  await expect(widget.locator('.empty')).toHaveText('Uygulamalarını görmek için bu cihazdaki PhoneBox uygulamasını güncelle');
});

test('shows launchable apps with shared styling and same-origin icons; an app without an icon shows its initial', async ({ page }) => {
  const widget = await openWidget(page);
  await expect(widget).toHaveClass(/\bw-apps\b/);
  await expect(widget.locator('.ap-name')).toHaveText(['Calendar', 'Firefox']);
  await expect(widget.locator('.ap-count')).toHaveText('2');
  await expectIcon(page, widget.locator('[title="Firefox"]'), '/phoneicons/org.mozilla.firefox.png?v=1');
  // the phone sends no iconVersion when it could not draw the icon: no request, the first letter instead
  await expect(widget.locator('[title="Calendar"] .ap-letter')).toHaveText('C');
  expect(ICON_REQUESTS.get(page).some((request) => request.url.includes('org.example.calendar'))).toBe(false);
  expect(ICON_REQUESTS.get(page).every((request) =>
    new URL(request.url).origin === new URL(page.url()).origin && request.headers['x-phonebox-panel'] === '1')).toBe(true);
  await saveScreenshot(page, 'phoneapps-list.png');
});

test('"Apps to show" keeps only the named apps, by any part of the name and without case or accents, in the order given', async ({ page }) => {
  const apps = [
    { id: 'com.google.android.apps.chromecast.app', name: 'Google Home' },
    { id: 'com.xiaomi.smarthome', name: 'Xiaomi Home' },
    { id: 'com.google.android.apps.googleassistant', name: 'Asistente' },
    { id: 'org.mozilla.firefox', name: 'Firefox' },
    { id: 'com.anran.app', name: 'ANRAN' },
  ];
  const widget = await openWidget(page, { apps, options: { only: 'asístente, google home ,anran,  xiaomi, ,nothing-matches' } });
  await expect(widget.locator('.ap-name')).toHaveText(['Asistente', 'Google Home', 'ANRAN', 'Xiaomi Home']);
  await expect(widget.locator('.ap-count')).toHaveText('4');
  // the search box filters within the chosen apps
  await widget.getByRole('searchbox', { name: 'Search apps' }).fill('home');
  await expect(widget.locator('.ap-tile:visible .ap-name')).toHaveText(['Google Home', 'Xiaomi Home']);
  await expect(widget.locator('.ap-count')).toHaveText('2/4');
  await widget.locator('[title="Xiaomi Home"]').click();
  await expect.poll(() => page.evaluate(() => window.__launched)).toEqual(['com.xiaomi.smarthome']);
});

test('"Apps to show" matching nothing says no apps were found', async ({ page }) => {
  const widget = await openWidget(page, { options: { only: 'not installed' } });
  await expect(widget.locator('.empty')).toHaveText('No apps found');
  await expect(widget.locator('.ap-tile')).toHaveCount(0);
});

test('while the phone reads the list it says so, and the list appears on the phone event', async ({ page }) => {
  const widget = await openWidget(page, { ready: false });
  await expect(widget.locator('.empty')).toHaveText('Loading…');
  await expect(widget.locator('.ap-tile')).toHaveCount(0);
  await page.evaluate(() => { window.__ready = true; window.dispatchEvent(new Event('phoneapps')); });
  await expect(widget.locator('.ap-name')).toHaveText(['Calendar', 'Firefox']);
  await expect(widget.locator('.empty')).toBeHidden();
});

async function setBadges(page, badges) {
  await page.evaluate((b) => { window.__badges = b; window.dispatchEvent(new Event('phonebadges')); }, badges);
}

test('badges are off by default: the counts are not even asked for', async ({ page }) => {
  const widget = await openWidget(page, { badges: { 'org.mozilla.firefox': 3 } });
  await expect(widget.locator('.ap-tile')).toHaveCount(2);
  await setBadges(page, { 'org.mozilla.firefox': 4 });
  await expect(widget.locator('.ap-badge')).toHaveCount(0);
  await expect(widget.locator('.ap-hint')).toHaveCount(0);
  expect(await page.evaluate(() => window.__badgeReads)).toBe(0);
});

test('the count follows the notifications and goes away when they are read', async ({ page }) => {
  const widget = await openWidget(page, { options: { badges: 'count' }, badges: { 'org.mozilla.firefox': 3, 'not.in.the.list': 9 } });
  const badge = widget.locator('[title="Firefox"] .ap-badge');
  await expect(badge).toHaveText('3');
  await expect(badge).toHaveAttribute('aria-label', 'New notifications: 3');
  await expect(widget.locator('.ap-badge:visible')).toHaveCount(1);
  await expect(widget.locator('.ap-hint')).toBeHidden();
  await saveScreenshot(page, 'phoneapps-badges.png');
  await setBadges(page, { 'org.mozilla.firefox': 120, 'org.example.calendar': 1 });
  await expect(badge).toHaveText('99+');
  await expect(widget.locator('[title="Calendar"] .ap-badge')).toHaveText('1');
  await setBadges(page, { 'org.example.calendar': 1 });
  await expect(badge).toBeHidden();
  await expect(badge).not.toHaveAttribute('aria-label', /./);
  await setBadges(page, {});
  await expect(widget.locator('.ap-badge:visible')).toHaveCount(0);
  // the badge must stay inside the tile, where the grid cannot cut it
  await setBadges(page, { 'org.mozilla.firefox': 120 });
  expect(await badge.evaluate((el) => {
    const b = el.getBoundingClientRect(), tile = el.closest('.ap-tile').getBoundingClientRect();
    return b.left >= tile.left && b.right <= tile.right + 1 && b.top >= tile.top && b.width > 0;
  })).toBe(true);
});

test('a dot shows no number, and tells a screen reader what it means', async ({ page }) => {
  const widget = await openWidget(page, { options: { badges: 'dot' }, badges: { 'org.mozilla.firefox': 3 } });
  const badge = widget.locator('[title="Firefox"] .ap-badge');
  await expect(badge).toBeVisible();
  await expect(badge).toHaveText('');
  await expect(widget.getByRole('img', { name: 'New notifications' })).toHaveCount(1);
});

test('the badge label is in the panel language', async ({ page }) => {
  const widget = await openWidget(page, { options: { badges: 'count' }, display: { language: 'de' }, badges: { 'org.mozilla.firefox': 4 } });
  await expect(widget.locator('.ap-badge').first()).toHaveAttribute('aria-label', 'Neue Benachrichtigungen: 4');
});

test('with the phone\'s switch off the widget says so and opens its screen', async ({ page }) => {
  const widget = await openWidget(page, { options: { badges: 'count' }, badges: null });
  const hint = widget.getByRole('button', { name: 'Turn on badges on this phone' });
  await hint.click();
  expect(await page.evaluate(() => window.__opened)).toBe(true);
  await setBadges(page, { 'org.mozilla.firefox': 2 });
  await expect(hint).toBeHidden();
  await expect(widget.locator('[title="Firefox"] .ap-badge')).toHaveText('2');
  await setBadges(page, null);
  await expect(widget.locator('.ap-badge:visible')).toHaveCount(0);
  await expect(hint).toBeVisible();
});

test('with the switch on but no notification access yet (the phone answers null) the hint stays', async ({ page }) => {
  // MainActivity.appBadges answers "null" until the listener is connected, as with the switch off
  const widget = await openWidget(page, { options: { badges: 'dot' }, badges: null });
  await expect(widget.getByRole('button', { name: 'Turn on badges on this phone' })).toBeVisible();
  await expect(widget.locator('.ap-badge')).toHaveCount(0);
  await setBadges(page, {});
  await expect(widget.locator('.ap-hint')).toBeHidden();
});

test('an app from before the badges shows the apps without them', async ({ page }) => {
  const widget = await openWidget(page, { options: { badges: 'count' } });
  await expect(widget.locator('.ap-tile')).toHaveCount(2);
  await expect(widget.locator('.ap-badge')).toHaveCount(0);
  await expect(widget.locator('.ap-hint')).toBeHidden();
});

test('an icon the phone no longer has shows the initial', async ({ page }) => {
  const widget = await openWidget(page, { apps: [{ id: 'org.gone.notes', name: 'notes', iconVersion: '1' }] });
  await expect(widget.locator('[title="notes"] .ap-letter')).toHaveText('N');
});

test('with 300 apps the tiles are built once and icons are fetched as they scroll into view', async ({ page }) => {
  const apps = Array.from({ length: 300 }, (_, i) => ({ id: `org.example.app${i}`, name: `App ${i + 1}`, iconVersion: '1' }));
  const widget = await openWidget(page, { apps, w: 12, h: 6 });
  await expect(widget.locator('.ap-tile')).toHaveCount(300);
  await expect(widget.locator('.ap-count')).toHaveText('300');
  await expect(widget.locator('.ap-name').first()).toHaveText('App 1');
  await expect(widget.locator('.ap-name').nth(1)).toHaveText('App 2'); // numbers in names sort as numbers
  const requests = () => ICON_REQUESTS.get(page).length;
  await expect.poll(requests).toBeGreaterThan(0);
  await page.waitForTimeout(300);
  // a screenful and a margin, not all 300 (the panel may build the page twice while it starts)
  expect(requests()).toBeLessThan(150);
  const search = widget.getByRole('searchbox', { name: 'Search apps' });
  await search.fill('app 29');
  await expect(widget.locator('.ap-tile:visible .ap-name')).toHaveText(['App 29', 'App 290', 'App 291', 'App 292', 'App 293', 'App 294',
    'App 295', 'App 296', 'App 297', 'App 298', 'App 299']);
  await expect(widget.locator('.ap-count')).toHaveText('11/300');
  await expectIcon(page, widget.locator('[title="App 299"]'), '/phoneicons/org.example.app298.png?v=1');
});

test('without IntersectionObserver every tile gets its icon or its initial', async ({ page }) => {
  await page.addInitScript(() => { delete window.IntersectionObserver; });
  const widget = await openWidget(page);
  await expect(widget.locator('[title="Calendar"] .ap-letter')).toHaveText('C');
  await expectIcon(page, widget.locator('[title="Firefox"]'), '/phoneicons/org.mozilla.firefox.png?v=1');
});

test('a short tile hides the search box, but keeps it while it holds a query', async ({ page }) => {
  const apps = Array.from({ length: 12 }, (_, i) => ({ id: `org.example.app${i}`, name: `App ${i + 1}`, iconVersion: '1' }));
  const widget = await openWidget(page, { apps, w: 6, h: 2 });
  const search = widget.locator('.ap-search');
  await expect(search).toBeHidden();
  // a query typed while the tile was taller (or before a resize) stays visible so it can be cleared
  await search.evaluate((input) => { input.value = 'nothing like it'; input.dispatchEvent(new Event('input')); });
  await expect(search).toBeVisible();
  await expect(widget.locator('.empty')).toHaveText('No apps match "nothing like it"');
  await search.fill('');
  await expect(search).toBeHidden();
  await expect(widget.locator('.ap-tile:visible')).toHaveCount(12);
});

test('an empty list says there are no apps', async ({ page }) => {
  const widget = await openWidget(page, { apps: [] });
  await expect(widget.locator('.empty')).toHaveText('No apps found');
});

test('search ignores case and accents, in any script', async ({ page }) => {
  const apps = [
    { id: 'com.example.weather', name: 'Café Météo', iconVersion: '1' },
    { id: 'com.example.guide', name: 'İstanbul Rehberi', iconVersion: '1' },
    { id: 'com.example.greek', name: 'Καφές', iconVersion: '1' },
    { id: 'com.example.maps', name: 'Maps', iconVersion: '1' },
  ];
  const widget = await openWidget(page, { apps });
  await expect(widget.locator('.ap-tile')).toHaveCount(4);
  const requests = () => ICON_REQUESTS.get(page).length;
  // the panel may build the page twice while it starts; count from when this widget's icons are in
  await expect.poll(() => widget.locator('.ap-tile img').evaluateAll((imgs) => imgs.every((img) => img.complete && img.naturalWidth > 0))).toBe(true);
  const before = requests();
  const search = widget.getByRole('searchbox', { name: 'Search apps' });
  const visible = () => widget.locator('.ap-tile:visible .ap-name');
  for (const [text, names] of [
    ['cafe meteo', ['Café Météo']], ['MÉTÉO', ['Café Météo']], ['istanbul', ['İstanbul Rehberi']], ['ISTANBUL', ['İstanbul Rehberi']],
    ['ıstanbul', ['İstanbul Rehberi']], ['καφες', ['Καφές']], ['ΚΑΦΈΣ', ['Καφές']], ['a', ['Café Météo', 'İstanbul Rehberi', 'Maps']],
  ]) {
    await search.fill(text);
    await expect(visible()).toHaveText(names);
    await expect(widget.locator('.ap-count')).toHaveText(`${names.length}/4`);
  }
  // a search hides and shows the tiles it built once: no icon is fetched again
  await search.fill('');
  await expect(visible()).toHaveCount(4);
  expect(requests()).toBe(before);
});

test('searches by name, reports no matches and restores the list', async ({ page }) => {
  const widget = await openWidget(page);
  const search = widget.getByRole('searchbox', { name: 'Search apps' });
  await search.fill('  FiRe  ');
  await expect(widget.locator('.ap-tile:visible .ap-name')).toHaveText(['Firefox']);
  await expect(widget.locator('.ap-count')).toHaveText('1/2');
  await search.fill('missing');
  await expect(widget.locator('.empty')).toHaveText('No apps match "missing"');
  await search.fill('');
  await expect(widget.locator('.ap-tile')).toHaveCount(2);
});

test('with confirmation, Enter twice on the focused app opens it (the tile keeps its focus)', async ({ page }) => {
  const widget = await openWidget(page, { options: { confirm: true } });
  const tile = widget.locator('[title="Firefox"]');
  await tile.focus();
  await page.keyboard.press('Enter');
  await expect(tile).toHaveClass(/\barmed\b/);
  await expect(tile).toBeFocused();
  await page.keyboard.press('Enter');
  expect(await page.evaluate(() => window.__launched)).toEqual(['org.mozilla.firefox']);
});

test('a refused launch says so', async ({ page }) => {
  const widget = await openWidget(page);
  await page.evaluate(() => { window.Android.launchApp = () => false; });
  await widget.getByRole('button', { name: 'Firefox', exact: true }).click();
  await expect(page.locator('#toast')).toContainText('Could not open Firefox');
});

test('a long press opens the app\'s App info and does not open the app', async ({ page }) => {
  const widget = await openWidget(page, { options: { confirm: true } });
  const tile = widget.getByRole('button', { name: 'Firefox', exact: true });
  await tile.dispatchEvent('contextmenu');
  // the tap that ends a long press on a phone
  await tile.click();
  expect(await page.evaluate(() => window.__info)).toEqual(['org.mozilla.firefox']);
  expect(await page.evaluate(() => window.__launched)).toEqual([]);
  await expect(tile).not.toHaveClass(/\barmed\b/);
  await page.evaluate(() => { window.Android.appInfo = () => false; });
  await widget.locator('[title="Calendar"]').dispatchEvent('contextmenu');
  await expect(page.locator('#toast')).toContainText('Could not open Calendar');
});

test('opening an app clears the search; a failed launch keeps it', async ({ page }) => {
  const widget = await openWidget(page);
  const search = widget.getByRole('searchbox', { name: 'Search apps' });
  await search.fill('fire');
  await page.evaluate(() => { window.Android.launchApp = () => false; });
  await widget.getByRole('button', { name: 'Firefox', exact: true }).click();
  await expect(search).toHaveValue('fire');
  await page.evaluate(() => { window.Android.launchApp = (key, id) => { window.__launched.push(id); return true; }; });
  await widget.getByRole('button', { name: 'Firefox', exact: true }).click();
  expect(await page.evaluate(() => window.__launched)).toEqual(['org.mozilla.firefox']);
  await expect(search).toHaveValue('');
  await expect(widget).not.toHaveClass(/\bhas-query\b/);
  await expect(widget.locator('.ap-tile:visible')).toHaveCount(2);
  await expect(widget.locator('.ap-count')).toHaveText('2');
});

test('moving to another page clears the search', async ({ page }) => {
  const widget = await openWidget(page, { extraPage: true });
  const search = widget.getByRole('searchbox', { name: 'Search apps' });
  await search.fill('fire');
  await expect(widget.locator('.ap-tile:visible')).toHaveCount(1);
  await page.evaluate(async () => { (await import('/panel/main.js')).goPage(1, true); });
  await expect(search).toHaveValue('');
  await page.evaluate(async () => { (await import('/panel/main.js')).goPage(0, true); });
  await expect(widget.locator('.ap-tile:visible')).toHaveCount(2);
  await expect(widget.locator('.ap-count')).toHaveText('2');
});

test('one tap launches the selected app by its exact id', async ({ page }) => {
  const widget = await openWidget(page);
  await widget.getByRole('button', { name: 'Firefox', exact: true }).click();
  expect(await page.evaluate(() => window.__launched)).toEqual(['org.mozilla.firefox']);
});

test('confirmation expires after four seconds and otherwise requires a second tap', async ({ page }) => {
  const widget = await openWidget(page, { options: { confirm: true } });
  const tile = widget.locator('[title="Firefox"]');
  await tile.click();
  await expect(tile).toHaveClass(/\barmed\b/);
  await expect(tile).toHaveText('Tap again to open');
  expect(await page.evaluate(() => window.__launched)).toEqual([]);
  await page.clock.runFor(4_001);
  await expect(tile).not.toHaveClass(/\barmed\b/);
  await expect(tile).toHaveText('Firefox');
  await tile.click();
  expect(await page.evaluate(() => window.__launched)).toEqual([]);
  await tile.click();
  expect(await page.evaluate(() => window.__launched)).toEqual(['org.mozilla.firefox']);
});

for (const { field, change, name, icon } of [
  { field: 'id', change: { id: 'org.example.browser' }, name: 'Firefox', icon: '/phoneicons/org.example.browser.png?v=1' },
  { field: 'name', change: { name: 'Browser' }, name: 'Browser', icon: '/phoneicons/org.mozilla.firefox.png?v=1' },
  { field: 'iconVersion', change: { iconVersion: '2' }, name: 'Firefox', icon: '/phoneicons/org.mozilla.firefox.png?v=2' },
]) {
  test(`ten-minute refresh detects a changed ${field} with the same app count`, async ({ page }) => {
    const widget = await openWidget(page);
    await expectIcon(page, widget.locator('[title="Firefox"]'), '/phoneicons/org.mozilla.firefox.png?v=1');
    const requestsBefore = ICON_REQUESTS.get(page).length;
    await page.evaluate((change) => { window.__phoneApps[0] = { ...window.__phoneApps[0], ...change }; }, change);
    await refresh(page);
    await expect(widget.locator('.ap-tile')).toHaveCount(2);
    await expect(widget.locator('.ap-name')).toHaveText(['Calendar', name].sort());
    await expect.poll(() => ICON_REQUESTS.get(page).length).toBeGreaterThan(requestsBefore);
    await expectIcon(page, widget.getByRole('button', { name, exact: true }), icon);
  });
}

for (const { language, theme, size, width, height, w, h } of [
  { language: 'en', theme: 'default', size: 'small', width: 780, height: 360, w: 6, h: 4 },
  { language: 'en', theme: 'white', size: 'large', width: 1280, height: 720, w: 8, h: 4 },
  { language: 'zh', theme: 'default', size: 'large', width: 1280, height: 720, w: 8, h: 4 },
  { language: 'zh', theme: 'white', size: 'small', width: 780, height: 360, w: 6, h: 4 },
]) {
  test(`layout screenshot ${language} ${theme} ${size} keeps long app names inside the scrollable grid`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    const longName = language === 'zh'
      ? '用于检查长应用名称是否正确省略并保持按钮布局的摄影工作室应用程序'
      : 'PhotographyStudioApplicationWithAnExtremelyLongUnbrokenNameForOverflowChecks';
    const apps = Array.from({ length: 48 }, (_, index) => ({
      id: `org.example.app${index}`, iconVersion: '1',
      name: `${String(index + 1).padStart(2, '0')} ${index % 3 === 0 ? longName : language === 'zh' ? '应用' : 'App'}`,
    }));
    const widget = await openWidget(page, { apps, w, h, display: {
      language, theme,
      // Use the same saved appearance settings as appearance.spec.js, not DOM overrides.
      appearance: { style: 'flat', radius: 24, gap: 16, padding: 8, pagePadding: 4 },
    } });
    await expect(page.locator('body')).toHaveAttribute('data-theme', theme);
    await expect(widget).toHaveAttribute('data-widget-surface', 'flat');
    await expect(widget).toHaveCSS('border-top-left-radius', '24px');
    await expect(page.locator('.grid')).toHaveCSS('gap', '16px');
    await expect(widget.locator('.w-title')).toContainText(language === 'zh' ? '应用' : 'Apps');
    await expect(widget.getByRole('searchbox')).toHaveAccessibleName(language === 'zh' ? '搜索应用' : 'Search apps');
    await expect(widget.locator('.ap-tile')).toHaveCount(apps.length);
    await expectIcon(page, widget.locator('.ap-tile').first(), '/phoneicons/org.example.app0.png?v=1');
    await page.evaluate(() => document.fonts.ready);
    const layout = await widget.evaluate((box) => {
      const grid = box.querySelector('.ap-grid');
      const bounds = box.getBoundingClientRect(), gridBounds = grid.getBoundingClientRect();
      const inside = (a, b) => a.left >= b.left - 1 && a.right <= b.right + 1
        && a.top >= b.top - 1 && a.bottom <= b.bottom + 1;
      const bad = [];
      for (const selector of ['.w-title', '.ap-search', '.ap-grid']) {
        if (!inside(box.querySelector(selector).getBoundingClientRect(), bounds)) bad.push(selector);
      }
      for (const tile of grid.querySelectorAll('.ap-tile')) {
        const rect = tile.getBoundingClientRect(), name = tile.querySelector('.ap-name');
        // Rows outside the vertical scrollport are intentional; horizontal overflow is not.
        if (rect.left < gridBounds.left - 1 || rect.right > gridBounds.right + 1
          || !inside(name.getBoundingClientRect(), rect)) bad.push(tile.title);
      }
      const firstName = grid.querySelector('.ap-name'), style = getComputedStyle(firstName);
      return {
        bad, outerFits: box.scrollWidth <= box.clientWidth + 1 && box.scrollHeight <= box.clientHeight + 1,
        horizontalFits: grid.scrollWidth <= grid.clientWidth + 1
          && document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1,
        scrolls: grid.scrollHeight > grid.clientHeight,
        truncates: firstName.scrollWidth > firstName.clientWidth && style.textOverflow === 'ellipsis'
          && style.overflowX === 'hidden' && style.whiteSpace === 'nowrap',
      };
    });
    await saveScreenshot(page, `phoneapps-${language}-${theme}-${size}.png`);
    expect(layout.bad).toEqual([]);
    expect(layout.outerFits).toBe(true);
    expect(layout.horizontalFits).toBe(true);
    expect(layout.scrolls).toBe(true);
    expect(layout.truncates).toBe(true);
    const last = widget.locator('.ap-tile').last();
    await last.scrollIntoViewIfNeeded();
    expect(await last.evaluate((tile) => {
      const bounds = tile.closest('.ap-grid').getBoundingClientRect(), rect = tile.getBoundingClientRect();
      return rect.top >= bounds.top - 1 && rect.bottom <= bounds.bottom + 1;
    })).toBe(true);
  });
}

for (const { name, w, h, display } of [
  { name: 'a narrow 3 x 2 tile', w: 3, h: 2, display: {} },
  { name: 'e-ink', w: 6, h: 4, display: { theme: 'graphite', eInk: true } },
]) {
  test(`${name} keeps the apps inside the widget`, async ({ page }) => {
    const apps = Array.from({ length: 30 }, (_, i) => ({ id: `org.example.app${i}`, name: `App ${i + 1}`, iconVersion: '1' }));
    const widget = await openWidget(page, { apps, w, h, display });
    if (display.eInk) await expect(page.locator('body')).toHaveClass(/\be-ink\b/);
    await expect(widget.locator('.ap-tile')).toHaveCount(apps.length);
    const fits = await widget.evaluate((box) => {
      const grid = box.querySelector('.ap-grid'), b = box.getBoundingClientRect(), g = grid.getBoundingClientRect();
      return { outer: box.scrollWidth <= box.clientWidth + 1 && box.scrollHeight <= box.clientHeight + 1,
        grid: g.left >= b.left - 1 && g.right <= b.right + 1 && g.bottom <= b.bottom + 1 && g.height > 0,
        across: grid.scrollWidth <= grid.clientWidth + 1 };
    });
    expect(fits).toEqual({ outer: true, grid: true, across: true });
    await saveScreenshot(page, `phoneapps-${display.eInk ? 'e-ink' : 'narrow'}.png`);
  });
}

test('the web demo lists its made-up apps and opens nothing', async ({ page }) => {
  await page.goto('/panel/');
  await page.evaluate(async () => {
    const demo = JSON.parse(localStorage.getItem('pb-demo-config'));
    demo.night = { enabled: false };
    demo.pages = [{ id: 'apps', widgets: [{ id: 'pa', type: 'phoneapps', x: 0, y: 0, w: 6, h: 4, options: {} }] }];
    localStorage.setItem('pb-demo-config', JSON.stringify(demo));
    const { loadConfig } = await import('/panel/main.js');
    await loadConfig();
  });
  const widget = page.locator('.w-phoneapps');
  await expect(widget.locator('.ap-tile')).toHaveCount(16);
  await expect(widget.locator('[title="Camera"] .ap-letter')).toHaveText('C');
});
