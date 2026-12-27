// Shortcut folders (#2319): a key that opens other keys in a window over the page.
const { test, expect } = require('@playwright/test');

const key = (id, more) => ({ id, label: id, icon: '💬', color: '#5865f2', cmd: id + '.exe', ...more });
const folder = (id, keys, more) => ({ id, label: id, icon: '', color: '#0ea5e9', cmd: '', folder: keys, ...more });
const SHORTCUTS = [folder('work', ['mail', 'gone', 'mute', 'chat', 'held']), folder('kept', ['mail', 'chat'], { folderKeepOpen: true }), folder('empty', []),
  key('mail'), key('mute', { toggle: true }), key('chat', { subPage: 'chat-sub' }), key('held', { longPress: 'mail' })];
const button = (id, x) => ({ id: 'b-' + id, type: 'button', x, y: 0, w: 3, h: 6, options: { id } });
const PAGES = [
  { id: 'one', title: 'One', widgets: [button('work', 0), button('kept', 3), button('empty', 6)] },
  { id: 'two', title: 'Two', widgets: [{ id: 'n', type: 'note', x: 0, y: 0, w: 6, h: 6, options: { text: 'Page two' } }] },
  { id: 'chat-sub', title: 'Chat', subPage: true, widgets: [{ id: 'n2', type: 'note', x: 0, y: 0, w: 6, h: 6, options: { text: 'Chat controls' } }] },
];

async function open(page, shortcuts = SHORTCUTS) {
  await page.addInitScript((config) => { if (!localStorage.getItem('pb-demo-config')) localStorage.setItem('pb-demo-config', config); },
    JSON.stringify({ night: { enabled: false }, rules: [], shortcuts, pages: PAGES, display: { idleReturnSec: 0 } }));
  await page.goto('/panel/');
  await expect(onPage(page, 'work')).toBeVisible();
  await expect(page.locator('body')).not.toHaveClass(/night/);
  await page.evaluate(() => {
    const original = window.fetch; window.__runs = []; window.__fail = false;
    window.fetch = (input, init) => {
      const u = new URL(String(input.url || input), location.href);
      if (!u.pathname.includes('/api/run/')) return original(input, init);
      window.__runs.push(u.pathname.split('/').pop() + u.search);
      return window.__fail ? Promise.reject(new Error('down')) : original(input, init);
    };
  });
}
const runs = (page) => page.evaluate(() => window.__runs);
const onPage = (page, id) => page.locator(`#pager .key[data-id="${id}"]`);
const win = (page) => page.locator('.folder-panel');
const inside = (page, id) => win(page).locator(`.key[data-id="${id}"]`);

test('a tap opens the folder without running anything, and a key in it runs and closes it', async ({ page }) => {
  await open(page);
  await onPage(page, 'work').click();
  await expect(win(page)).toBeVisible();
  await expect(win(page)).toHaveAttribute('aria-label', 'work');
  // the deleted key is left out, the others keep their order
  expect(await win(page).locator('.key').evaluateAll((all) => all.map((k) => k.dataset.id))).toEqual(['mail', 'mute', 'chat', 'held']);
  await expect(inside(page, 'mail')).toBeFocused();
  expect(await runs(page)).toEqual([]);
  await inside(page, 'mail').click();
  await expect(win(page)).toHaveCount(0);
  expect(await runs(page)).toEqual(['mail']);
  await expect(onPage(page, 'work')).toBeFocused();
});

test('the folder shows that a run failed once it has closed', async ({ page }) => {
  await open(page);
  await onPage(page, 'work').click();
  await page.evaluate(() => { window.__fail = true; });
  await inside(page, 'mail').click();
  await expect(onPage(page, 'work')).toHaveClass(/\berr\b/);
});

for (const [name, close] of [
  ['a tap outside', (page) => page.mouse.click(4, 4)],
  ['Back', (page) => page.evaluate(() => window.onAndroidBack())],
  ['Escape', (page) => page.keyboard.press('Escape')],
  ['its close button', (page) => win(page).locator('.session-close').click()],
]) {
  test(`${name} closes it without running anything`, async ({ page }) => {
    await open(page);
    await onPage(page, 'work').click();
    await expect(win(page)).toBeVisible();
    await close(page);
    await expect(win(page)).toHaveCount(0);
    expect(await runs(page)).toEqual([]);
    await expect(onPage(page, 'work')).toBeFocused();
    await expect(page.locator('#overview')).toBeHidden();
  });
}

test('it closes when the page changes, on the night screen and when the screen goes off', async ({ page }) => {
  await open(page);
  const again = async () => { await onPage(page, 'work').click(); await expect(win(page)).toBeVisible(); };
  await again();
  await page.evaluate(async () => (await import('/panel/main.js')).setNight(true));
  await expect(win(page)).toHaveCount(0);
  await page.evaluate(async () => (await import('/panel/main.js')).setNight(false));
  await again();
  await page.evaluate(() => {
    Object.defineProperty(document, 'hidden', { configurable: true, get: () => true });
    document.dispatchEvent(new Event('visibilitychange'));
    delete document.hidden;
  });
  await expect(win(page)).toHaveCount(0);
  await again();
  await page.evaluate(async () => { (await import('/panel/main.js')).goPage(1, true); });
  await expect(win(page)).toHaveCount(0);
  expect(await runs(page)).toEqual([]);
});

test('Keep open leaves it open after a tap', async ({ page }) => {
  await open(page);
  await onPage(page, 'kept').click();
  await inside(page, 'mail').click();
  await inside(page, 'mail').click();
  await expect.poll(() => runs(page)).toEqual(['mail', 'mail']);
  await expect(win(page)).toBeVisible();
  await inside(page, 'chat').click(); // it opens a page, which closes any folder
  await expect(win(page)).toHaveCount(0);
});

test('keys keep their state, long press and sub page in a folder', async ({ page }) => {
  await open(page);
  await onPage(page, 'work').click();
  await expect(inside(page, 'mute')).toHaveClass(/toggle/);
  await page.evaluate(async () => {
    const { D } = await import('/panel/main.js');
    D.state = { ...D.state, toggles: { mute: true } };
    window.dispatchEvent(new CustomEvent('phonebox-state'));
    if (!document.querySelector('.folder-panel .key[data-id="mute"]').classList.contains('on')) throw new Error('state not shown');
  });
  const box = await inside(page, 'held').boundingBox();
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.waitForTimeout(700);
  await page.mouse.up();
  await expect(win(page)).toHaveCount(0);
  expect(await runs(page)).toEqual(['held?hold=true']);

  await onPage(page, 'work').click();
  await inside(page, 'chat').click();
  await expect(page.locator('.w-note', { hasText: 'Chat controls' })).toBeInViewport({ ratio: 0.9 });
  await page.evaluate(() => window.onAndroidBack());
  await expect(onPage(page, 'work')).toBeInViewport({ ratio: 0.9 });
});

test('holding a folder does nothing', async ({ page }) => {
  await open(page);
  const box = await onPage(page, 'work').boundingBox();
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.waitForTimeout(700);
  await page.mouse.up();
  await page.waitForTimeout(200);
  await expect(win(page)).toHaveCount(0);
  expect(await runs(page)).toEqual([]);
});

test('a keyboard or TV remote stays in the window', async ({ page }) => {
  await open(page);
  await onPage(page, 'work').focus();
  await page.keyboard.press('Enter');
  await expect(inside(page, 'mail')).toBeFocused();
  await page.keyboard.press('ArrowRight');
  await expect(inside(page, 'mute')).toBeFocused();
  await page.keyboard.press('ArrowUp');
  await expect(win(page).locator('.session-close')).toBeFocused();
  await page.keyboard.press('Shift+Tab'); // from the first control round to the last
  await expect(inside(page, 'held')).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(win(page).locator('.session-close')).toBeFocused();
  expect(await runs(page)).toEqual([]);
});

test('an empty folder says so, and a deleted key is gone from its folder', async ({ page }) => {
  await open(page);
  await onPage(page, 'empty').click();
  await expect(win(page).locator('.empty')).toContainText('This folder is empty');
  await page.keyboard.press('Escape');
  await expect(onPage(page, 'work').locator('.k-mini')).toHaveCount(4);
  await expect(onPage(page, 'empty').locator('.k-mini')).toHaveCount(0);
  await page.evaluate(() => {
    const c = JSON.parse(localStorage.getItem('pb-demo-config'));
    c.shortcuts = c.shortcuts.filter((s) => s.id !== 'mail');
    localStorage.setItem('pb-demo-config', JSON.stringify(c));
  });
  await page.reload();
  await expect(onPage(page, 'work').locator('.k-mini')).toHaveCount(3);
  await onPage(page, 'work').click();
  await expect(inside(page, 'mail')).toHaveCount(0);
  await expect(win(page).locator('.key')).toHaveCount(3);
});

for (const [name, size] of [['a small phone in landscape', { width: 568, height: 320 }], ['a narrow upright phone', { width: 320, height: 568 }]]) {
  test(`many keys scroll in a window that fits ${name}`, async ({ page }) => {
    await page.setViewportSize(size);
    const many = Array.from({ length: 40 }, (_, i) => key('k' + i));
    await open(page, [folder('work', many.map((k) => k.id)), folder('kept', []), folder('empty', []), ...many]);
    await onPage(page, 'work').click();
    const box = await win(page).boundingBox();
    expect(box.x).toBeGreaterThanOrEqual(0);
    expect(box.y).toBeGreaterThanOrEqual(0);
    expect(box.x + box.width).toBeLessThanOrEqual(size.width);
    expect(box.y + box.height).toBeLessThanOrEqual(size.height);
    expect(await win(page).evaluate((el) => [el.scrollHeight > el.clientHeight, el.scrollWidth <= el.clientWidth])).toEqual([true, true]);
    const small = await win(page).locator('.key').evaluateAll((all) => all.filter((k) => k.offsetHeight < 44 || k.offsetWidth < 44).length);
    expect(small).toBe(0);
    await inside(page, 'k39').click(); // scrolls to it
    expect(await runs(page)).toEqual(['k39']);
  });
}

test('the settings make a key a folder, and offer a folder or a sub page, not both', async ({ page }) => {
  await page.addInitScript((config) => { if (!localStorage.getItem('pb-demo-config')) localStorage.setItem('pb-demo-config', config); },
    JSON.stringify({ rules: [], pages: PAGES, display: {}, shortcuts: [key('box', { icon: '⭐', longPress: 'mail', args: 'x' }), key('mail', { longPress: 'box' }), key('chat', { subPage: 'chat-sub' }),
      key('round', { cmd: 'builtin:cycle', cycle: ['box', 'mail'] })] }));
  await page.goto('/settings/#shortcuts');
  const cards = page.locator('#deck .key:not(.add)'), kind = page.locator('#editor select').filter({ has: page.locator('option[value="folder"]') });
  await cards.nth(0).click();
  await kind.selectOption('folder');
  await expect(page.locator('#keySubPage')).toHaveCount(0);
  const box = page.locator('#keyFolder');
  await expect(box).toContainText('shortcut:'); // the help names the macro that runs several keys
  for (const name of ['chat', 'mail']) await box.locator('label.check', { hasText: name }).locator('input').check();
  await page.locator('#editor label.check', { hasText: 'Keep the folder open' }).locator('input').check();
  const saved = await page.evaluate(() => JSON.parse(JSON.stringify(cfg.shortcuts)));
  expect(saved[0]).toMatchObject({ cmd: '', icon: '', longPress: null, folder: ['chat', 'mail'], folderKeepOpen: true });
  expect(saved[1].longPress).toBe(null);
  expect(saved[3].cycle).toEqual(['mail']);

  await cards.nth(2).click(); // a key with a sub page is not offered a folder
  await expect(kind.locator('option[value="folder"]')).toBeDisabled();
  await cards.nth(1).click(); // nor can a folder hold a folder
  await kind.selectOption('folder');
  await expect(box.locator('label.check')).toHaveText([/chat/, /round/]);
  expect(await page.evaluate(() => cfg.shortcuts[0].folder)).toEqual(['chat']);

  page.on('dialog', (d) => d.accept());
  await cards.nth(2).click();
  await page.locator('#editor .btn.danger').first().click(); // a deleted key leaves the folder
  expect(await page.evaluate(() => cfg.shortcuts[0].folder)).toEqual([]);
  await cards.nth(0).click();
  await kind.selectOption('run');
  expect(await page.evaluate(() => 'folder' in cfg.shortcuts[0] || 'folderKeepOpen' in cfg.shortcuts[0])).toBe(false);
});

test('a folder takes at most 60 keys, in the settings and on the phone', async ({ page }) => {
  const many = Array.from({ length: 61 }, (_, i) => key('k' + i));
  await open(page, [folder('work', [' k0 ', ...many.map((k) => k.id)]), ...many, folder('kept', []), folder('empty', [])]);
  await onPage(page, 'work').click();
  await expect(win(page).locator('.key')).toHaveCount(60);

  await page.evaluate(() => {
    const c = JSON.parse(localStorage.getItem('pb-demo-config'));
    c.shortcuts[0].folder = c.shortcuts.slice(1, 60).map((s) => s.id); // 59 of the 61 keys
    localStorage.setItem('pb-demo-config', JSON.stringify(c));
  });
  await page.goto('/settings/#shortcuts');
  await page.locator('#deck .key:not(.add)').first().click();
  const box = (id) => page.locator('#keyFolder label.check').nth(id).locator('input');
  await box(59).check();
  await expect(box(60)).toBeDisabled();
  await box(0).uncheck(); // a ticked key can still be taken out, which makes room
  await box(60).check();
  await expect(box(0)).toBeDisabled();
  expect(await page.evaluate(() => cfg.shortcuts[0].folder.length)).toBe(60);
});
