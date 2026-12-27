// The Mail widget: each account's unread count from /api/mail (the demo makes the counts up in the settings' order: the
// first account has 3 and 1 in its two folders, the second none, the third 12), the accounts a widget lists, the folders
// option, and what it says when the section is off.
const { test, expect } = require('@playwright/test');

const accounts = [
  { name: 'Work', host: 'imap.example.test', username: 'me@example.test', folders: 'INBOX, Clients' },
  { name: 'Home', host: 'imap.example.test', username: 'home@example.test' },
];
const config = (options = {}, mail = { enabled: true, accounts }, display = { language: 'en' }) => ({
  night: { enabled: false }, rules: [], shortcuts: [], display, mail,
  pages: [{ id: 'one', title: 'One', widgets: [{ id: 'ml', type: 'mail', x: 0, y: 0, w: 5, h: 4, options }] }],
});

async function open(page, cfg) {
  await page.goto('/panel/');
  await page.evaluate((c) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify(c));
  }, cfg);
  await page.reload();
}

test('each account gets its unread count, a folder line when it counts several, and the title the total', async ({ page }) => {
  await open(page, config());
  const work = page.locator('.w-mail .ml-acct');
  await expect(work.locator('.ml-row:not(.ml-folder) .ml-name')).toHaveText('Work');
  await expect(work.locator('.ml-row:not(.ml-folder) .ml-count')).toHaveText('4');
  await expect(work.locator('.ml-folder .ml-name')).toHaveText(['INBOX', 'Clients']);
  await expect(work.locator('.ml-folder .ml-count')).toHaveText(['3', '1']);
  await expect(page.locator('.w-mail .w-sub')).toHaveText('4 unread');
  // never the server or the user name
  await expect(page.locator('.w-mail')).not.toContainText('example.test');
});

test('a widget shows only the accounts it lists, and can leave the folder lines out', async ({ page }) => {
  await open(page, config({ accounts: 'home' }));
  await expect(page.locator('.w-mail .ml-row .ml-name')).toHaveText(['Home']);
  await open(page, config({ folders: false }));
  await expect(page.locator('.w-mail .ml-folder')).toHaveCount(0);
});

test('with the section off, or no accounts, the widget says where to set it up', async ({ page }) => {
  await open(page, config({}, { enabled: false, accounts }));
  await expect(page.locator('.w-mail .empty')).toHaveText('Turn on Mail in Settings › General');
  await open(page, config({}, { enabled: true, accounts: [] }));
  await expect(page.locator('.w-mail .empty')).toHaveText('No accounts. Add them in Settings › General › Mail');
});

test('a folder that could not be read is flagged next to the count of the others', async ({ page }) => {
  const partial = [{ name: 'Work', host: 'imap.example.test', username: 'me@example.test', folders: 'INBOX, Missing' }];
  await open(page, config({}, { enabled: true, accounts: partial }));
  const head = page.locator('.w-mail .ml-row:not(.ml-folder)');
  await expect(head).toHaveClass(/ml-err/);
  await expect(head.locator('.ml-count')).toHaveText('3 · folder not found');
  await expect(page.locator('.w-mail .ml-folder .ml-name')).toHaveText(['INBOX']);
  // the folders option still leaves the folder lines out
  await open(page, config({ folders: false }, { enabled: true, accounts: partial }));
  await expect(page.locator('.w-mail .ml-folder')).toHaveCount(0);
  await expect(page.locator('.w-mail .ml-row .ml-count')).toHaveText('3 · folder not found');
});

test('names that match no account are told apart from having no accounts', async ({ page }) => {
  await open(page, config({ accounts: 'wrok' }));
  await expect(page.locator('.w-mail .empty')).toHaveText('No account has the names set in this widget');
});

test('it speaks the panel language', async ({ page }) => {
  await open(page, config({}, undefined, { language: 'es' }));
  await expect(page.locator('.w-mail .w-title')).toContainText('Correo');
  await expect(page.locator('.w-mail .w-sub')).toHaveText('4 sin leer');
});

test('Settings: a saved password is shown as kept only while the connection is the one it was saved with', async ({ page }) => {
  await page.goto('/settings/');
  await page.waitForFunction(() => typeof cfg === 'object' && cfg && typeof renderMail === 'function');
  // as the agent sent them: "saved" is the settings page's copy of what it last read
  await page.evaluate(() => { cfg.mail = { enabled: true, accounts: [{ name: 'Work', host: 'imap.example.test', port: 993, username: 'me@example.test', passwordSet: true }] }; takeMailSaved(cfg); renderMail(); });
  const row = page.locator('#mailAccounts .mail-account');
  const password = row.locator('input[type=password]');
  const retype = row.locator('.mail-retype'); // the Mail card may be off screen: its own hidden flag is what counts
  const type = (el, value) => el.evaluate((e, v) => { e.value = v; e.dispatchEvent(new Event('input')); }, value);
  await expect(password).toHaveAttribute('placeholder', '••••••••');
  await expect.poll(() => retype.evaluate((e) => e.hidden)).toBe(true);
  // another user name: the agent would drop the saved password, so the row asks for it again
  const user = row.locator('input[aria-label="User name"]');
  await type(user, 'you@example.test');
  await expect.poll(() => retype.evaluate((e) => e.hidden)).toBe(false);
  await expect(retype).toHaveText('The connection changed: type the password again');
  await expect(password).not.toHaveAttribute('placeholder', '••••••••');
  await type(password, 'secret');
  await expect.poll(() => retype.evaluate((e) => e.hidden)).toBe(true);
  // back to the saved user name, nothing typed: kept again
  await type(password, '');
  await type(user, 'me@example.test');
  await expect(password).toHaveAttribute('placeholder', '••••••••');
  await expect.poll(() => retype.evaluate((e) => e.hidden)).toBe(true);
});

test('Settings: an emptied port falls back to the one STARTTLS or TLS uses', async ({ page }) => {
  await page.goto('/settings/');
  await page.waitForFunction(() => typeof cfg === 'object' && cfg && typeof renderMail === 'function');
  await page.evaluate(() => { cfg.mail = { enabled: true, accounts: [{ name: 'Work', host: 'imap.example.test', port: 143, startTls: true, username: 'me@example.test' }] }; renderMail(); });
  await page.locator('#mailAccounts input[type=number]').evaluate((e) => { e.value = ''; e.dispatchEvent(new Event('input')); });
  expect(await page.evaluate(() => cfg.mail.accounts[0].port)).toBe(143);
});

test('Settings: after Apply JSON a changed connection still asks for the password again', async ({ page }) => {
  await page.goto('/settings/');
  await page.waitForFunction(() => typeof cfg === 'object' && cfg && typeof renderMail === 'function');
  await page.evaluate(() => { cfg.mail = { enabled: true, accounts: [{ name: 'Work', host: 'imap.example.test', port: 993, username: 'me@example.test', passwordSet: true }] }; takeMailSaved(cfg); renderMail(); });
  // the user name changed in the JSON, then applied: the form's rows are new objects
  await page.evaluate(() => {
    const c = JSON.parse(JSON.stringify(cfg));
    c.mail.accounts[0].username = 'you@example.test';
    document.getElementById('json').value = JSON.stringify(c);
    document.getElementById('applyJson').click();
  });
  const row = page.locator('#mailAccounts .mail-account');
  await expect.poll(() => row.locator('.mail-retype').evaluate((e) => e.hidden)).toBe(false);
  await expect(row.locator('input[type=password]')).not.toHaveAttribute('placeholder', '••••••••');
});

test('Settings: an account name drops "," and "|", which separate names in a widget\'s and a rule\'s list', async ({ page }) => {
  await page.goto('/settings/');
  await page.waitForFunction(() => typeof cfg === 'object' && cfg && typeof renderMail === 'function');
  await page.evaluate(() => { cfg.mail = { enabled: true, accounts: [{ name: '', host: 'imap.example.test', port: 993, username: 'me@example.test' }] }; renderMail(); });
  await page.locator('#mailAccounts input[aria-label="Name"]').evaluate((e) => { e.value = 'Work|Home, 2'; e.dispatchEvent(new Event('input')); });
  expect(await page.evaluate(() => cfg.mail.accounts[0].name)).toBe('WorkHome 2');
});

test('Settings: on a fresh load an unchanged account shows its saved password, not a request to type it', async ({ page }) => {
  // the settings as the agent sends them, read by load() itself: the Mail rows are drawn before the page's baseline is taken
  const sent = config({}, { enabled: true, accounts: [{ name: 'Work', host: 'imap.example.test', port: 993, username: 'me@example.test', passwordSet: true }] });
  await page.goto('/panel/');
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, sent);
  await page.goto('/settings/');
  const row = page.locator('#mailAccounts .mail-account');
  await expect(row).toHaveCount(1);
  await expect(row.locator('input[type=password]')).toHaveAttribute('placeholder', '••••••••');
  expect(await row.locator('.mail-retype').evaluate((e) => e.hidden)).toBe(true);
  expect(await row.locator('button', { hasText: 'Remove the saved password' }).evaluate((e) => e.hidden)).toBe(false);
});

// The latest unread senders and subjects (#981): the demo, like the agent, sends them only for the widget asking, with
// its option on, cut to its own number.
test('with its option on, a widget lists the newest unread senders and subjects under each account', async ({ page }) => {
  await open(page, config({ latest: true, latestCount: 2, folders: false }));
  const work = page.locator('.w-mail .ml-acct').first();
  await expect(work.locator('.ml-msg .ml-from')).toHaveText(['Ana Lima', 'GitHub']);
  await expect(work.locator('.ml-msg .ml-subj')).toHaveText(['Invoice 42 for December', '[phonebox] New issue: lyrics in Japanese']);
  await expect(work.locator('.ml-msg .ml-when').first()).toHaveText(/ago/);
  await expect(work.locator('.ml-msg .ml-subj').first()).toHaveAttribute('dir', 'auto'); // each part keeps its own direction
  await expect(page.locator('.w-mail .ml-folder')).toHaveCount(0);
});

/** Rewrites /api/mail's replies from the first one on, around the demo's own fetch, and records the paths asked. */
async function doctorMail(page, latest) {
  await page.addInitScript((latest) => {
    const native = window.fetch;
    let inner = native;
    window.__mailAsked = [];
    Object.defineProperty(window, 'fetch', { configurable: true, set(v) { inner = v; }, get() {
      const target = inner; // the demo keeps the first one as its way to the server
      return async (url, init) => {
        const r = await target(url, init);
        if (!String(url).includes('/api/mail')) return r;
        window.__mailAsked.push(String(url));
        const body = await r.json();
        for (const a of body.accounts || []) a.latest = latest;
        return new Response(JSON.stringify(body), { status: 200, headers: { 'content-type': 'application/json' } });
      };
    } });
  }, latest);
}

test('a widget with the option off shows no senders, even when the reply carries some', async ({ page }) => {
  await doctorMail(page, [{ sender: 'Leak', subject: 'Should not show', folder: 'INBOX', date: Date.now() }]);
  await open(page, config({ latest: false }));
  await expect(page.locator('.w-mail .ml-folder').first()).toBeVisible();
  await expect.poll(() => page.evaluate(() => window.__mailAsked.length)).toBeGreaterThan(0);
  await expect(page.locator('.w-mail .ml-msg')).toHaveCount(0);
});

test('the widget asks for its own page and id, and an empty subject says so', async ({ page }) => {
  await doctorMail(page, [{ sender: 'Ana', subject: '', folder: 'INBOX', date: Date.now() - 120_000 }]);
  await open(page, config({ latest: true, latestCount: 1 }));
  await expect(page.locator('.w-mail .ml-msg .ml-subj').first()).toHaveText('(no subject)');
  const asked = await page.evaluate(() => window.__mailAsked.at(-1));
  expect(new URL(asked, 'http://x').searchParams.get('page')).toBe('one');
  expect(new URL(asked, 'http://x').searchParams.get('widget')).toBe('ml');
});

test('the editor offers how many only with the option on', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg && cfg.pages);
  await page.evaluate(() => {
    const p = curPage();
    p.widgets.push({ id: 'mail-test', type: 'mail', x: 0, y: 0, w: 4, h: 3, options: {} });
    selWidget = p.widgets.length - 1;
    renderInspector();
  });
  const inspector = page.locator('#inspector');
  await expect(inspector.getByText('How many to show', { exact: true })).toHaveCount(0);
  await inspector.getByRole('checkbox', { name: 'Show the latest unread senders and subjects' }).check();
  await expect(inspector.getByText('How many to show', { exact: true })).toHaveCount(1);
});

test('how long ago a message came moves on without a new count', async ({ page }) => {
  await doctorMail(page, [{ sender: 'Ana', subject: 'Hi', folder: 'INBOX', date: Date.now() - 180_000 }]);
  await open(page, config({ latest: true, latestCount: 1 }));
  const when = page.locator('.w-mail .ml-msg .ml-when').first();
  const before = await when.textContent();
  await page.evaluate(() => { const now = Date.now; Date.now = () => now() + 5 * 60_000; });
  await expect(when).not.toHaveText(before);
});

test('a card in a Smart Stack shows its own senders', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], rules: [], display: { language: 'en' }, mail: { enabled: true, accounts: [{ name: 'Work', host: 'x', username: 'u', folders: 'INBOX' }] },
      pages: [{ id: 'one', title: 'One', enabled: true, widgets: [{ id: 's', type: 'stack', x: 0, y: 0, w: 8, h: 4, options: { widgets: [{ id: 'm', type: 'mail', options: { latest: true, latestCount: 1 } }] } }] }] }));
  });
  await page.goto('/panel/');
  await expect(page.locator('.w-mail .ml-msg .ml-from').first()).toHaveText('Ana Lima');
});
