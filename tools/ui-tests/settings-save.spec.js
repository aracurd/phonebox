const { test, expect } = require('@playwright/test');

test('an unknown Settings icon draws the default shape', async ({ page }) => {
  await page.goto('/settings/');
  expect(await page.evaluate(() => {
    const drawing = icon('missing-test-icon');
    return { name: drawing.dataset.icon, hasPath: !!drawing.querySelector('path') };
  })).toEqual({ name: 'circle-dot', hasPath: true });
});

test('Settings draws the hourglass, monitor and pause icons', async ({ page }) => {
  await page.goto('/settings/');
  const drawings = await page.evaluate(() => [...rich('⏳ 🖥️ ⏸️').querySelectorAll('svg')]
    .filter(svg => svg.querySelector('path')).map(svg => svg.dataset.icon));
  expect(drawings).toEqual(['hourglass', 'monitor', 'pause']);
});

async function editTheme(page) {
  await page.goto('/settings/#general');
  const theme = page.locator('[data-bind="display.theme"]');
  await expect(theme).toBeVisible();
  const draft = (await theme.inputValue()) === 'graphite' ? 'warm' : 'graphite';
  await theme.selectOption(draft);
  await expect(page.locator('#save')).toBeEnabled();
  return draft;
}

async function saveWithFailedRequest(page, status) {
  return page.evaluate(async status => {
    const original = window.fetch;
    window.fetch = (url, options) => {
      if (String(url) !== '/api/settings' || options?.method !== 'PUT') return original(url, options);
      if (status === null) return Promise.reject(new TypeError('fixture connection lost'));
      return Promise.resolve(Response.json({ error: 'Settings changed elsewhere' }, { status }));
    };
    try {
      const result = await document.getElementById('save').onclick();
      return { result, toast: document.getElementById('toast').textContent };
    } catch (error) {
      return { result: String(error), toast: document.getElementById('toast').textContent };
    } finally {
      window.fetch = original;
    }
  }, status);
}

test('a hook button asks to save first while the settings have unsaved changes', async ({ page }) => {
  await page.goto('/settings/#general');
  const wsl = page.locator('[data-bind="cursor.watchWsl"]');
  await expect(wsl).toBeAttached();
  await wsl.evaluate(input => { input.checked = !input.checked; input.dispatchEvent(new Event('change', { bubbles: true })); });
  await expect(page.locator('#save')).toBeEnabled();
  const sent = await page.evaluate(async () => {
    const original = window.fetch, requests = [];
    window.fetch = (url, options) => {
      if (/\/api\/(cursor|claude|codex)\/hook$/.test(String(url))) { requests.push(`${options?.method || 'GET'} ${url}`); return Promise.resolve(Response.json({})); }
      return original(url, options);
    };
    try {
      for (const name of ['cursor', 'claude', 'codex']) await document.getElementById(`${name}HookBtn`).onclick();
    } finally { window.fetch = original; }
    return requests;
  });
  expect(sent, 'the agent would install with the saved "Also watch Cursor in WSL", not the one on the page').toEqual([]);
  await expect(page.locator('#toast')).toHaveText('Save your changes first');
});

test('confirm high-risk Allow with a second tap is on by default and saves when turned off', async ({ page }) => {
  await page.goto('/settings/#general');
  const box = page.locator('[data-bind="display.confirmHighRiskSecondTap"]');
  await expect(box).toBeChecked();
  await box.uncheck();
  await expect(page.locator('#save')).toBeEnabled();
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  await page.goto('/settings/#general');
  await expect(page.locator('[data-bind="display.confirmHighRiskSecondTap"]')).not.toBeChecked();
});

test('a settings transport failure reports the error and keeps the draft', async ({ page }) => {
  const draft = await editTheme(page);
  const conflict = await saveWithFailedRequest(page, 409);
  expect(conflict).toEqual({ result: false, toast: 'Settings changed elsewhere' });
  await page.locator('#toast').evaluate(element => { element.textContent = ''; });
  const failure = await saveWithFailedRequest(page, null);
  expect(failure, `CONTROL: HTTP conflict displayed. EXPECTED: error toast and false | ACTUAL: ${JSON.stringify(failure)}`)
    .toEqual({ result: false, toast: 'Could not save' });
  await expect(page.locator('#toast')).toHaveClass(/\berr\b/);
  await expect(page.locator('[data-bind="display.theme"]')).toHaveValue(draft);
  await expect(page.locator('#save')).toBeEnabled();
});

test('a settings save can be retried after the connection recovers', async ({ page }) => {
  const draft = await editTheme(page);
  expect((await saveWithFailedRequest(page, null)).result).toBe(false);
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  await expect(page.locator('[data-bind="display.theme"]')).toHaveValue(draft);
  await expect(page.locator('#toast')).toHaveText(/^Saved/);
});

test('a save whose reload fails says it saved, not that it could not save', async ({ page }) => {
  const draft = await editTheme(page);
  const outcome = await page.evaluate(async () => {
    const original = window.fetch;
    let puts = 0, failedReads = 0;
    window.fetch = async (url, options) => {
      if (String(url) !== '/api/settings') return original(url, options);
      if (options?.method === 'PUT') { puts++; return original(url, options); }
      if (puts === 1) { failedReads++; return Response.json({ error: 'read back failed' }, { status: 503 }); }
      return original(url, options);
    };
    try {
      const result = await document.getElementById('save').onclick();
      return { result, puts, failedReads, toast: document.getElementById('toast').textContent };
    } finally {
      window.fetch = original;
    }
  });
  expect(outcome).toEqual({
    result: false, puts: 1, failedReads: 1,
    toast: 'Saved, but the settings could not be read back — reopen this page',
  });
  await expect(page.locator('[data-bind="display.theme"]')).toHaveValue(draft);
});

test('a save whose reload fails after newer in-flight edits warns to copy those edits before reopening', async ({ page }) => {
  const firstDraft = await editTheme(page);
  const secondDraft = firstDraft === 'graphite' ? 'warm' : 'graphite';
  await page.evaluate(() => {
    const original = window.fetch;
    const fx = window.reloadFailEditsFixture = { puts: 0, failedReads: 0 };
    const putGate = new Promise(resolve => { fx.releasePut = resolve; });
    window.fetch = async (url, options) => {
      if (String(url) !== '/api/settings') return original(url, options);
      if (options?.method === 'PUT') {
        fx.puts++;
        await putGate;
        return original(url, options);
      }
      if (fx.puts === 1) {
        fx.failedReads++;
        return Response.json({ error: 'read back failed' }, { status: 503 });
      }
      return original(url, options);
    };
    fx.saving = save();
  });
  await page.waitForFunction(() => window.reloadFailEditsFixture.puts === 1);
  await page.locator('[data-bind="display.theme"]').selectOption(secondDraft);
  await page.evaluate(() => window.reloadFailEditsFixture.releasePut());
  const outcome = await page.evaluate(async () => ({
    result: await window.reloadFailEditsFixture.saving,
    puts: window.reloadFailEditsFixture.puts,
    failedReads: window.reloadFailEditsFixture.failedReads,
    toast: document.getElementById('toast').textContent,
  }));
  expect(outcome).toEqual({
    result: false, puts: 1, failedReads: 1,
    toast: 'Saved, but the settings could not be read back — copy your newer edits before reopening this page',
  });
  await expect(page.locator('[data-bind="display.theme"]')).toHaveValue(secondDraft);
});

test('a partial settings load and repeated Revert leave the form clean', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => localStorage.setItem('pb-demo-config', JSON.stringify({
    display: { language: 'en', theme: 'default' },
    pages: [],
  })));
  await page.goto('/settings/#general');
  await expect(page.locator('#displayLangSel')).toHaveValue('en');
  const save = page.locator('#save');
  const initialClean = await save.isDisabled();
  const theme = page.locator('[data-bind="display.theme"]');
  await theme.selectOption('graphite');
  await expect(save).toBeEnabled();
  await page.locator('#revert').click();
  await expect(theme).toHaveValue('default');
  const revertedClean = await save.isDisabled();
  expect({ initialClean, revertedClean },
    `CONTROL: theme changed and reverted. EXPECTED: clean on load and revert | ACTUAL: load=${initialClean}, revert=${revertedClean}`)
    .toEqual({ initialClean: true, revertedClean: true });
  await page.locator('#displayLangSel').selectOption('tr');
  await expect(save).toBeEnabled();
  await page.locator('#revert').click();
  await expect(page.locator('#displayLangSel')).toHaveValue('en');
  await expect(save).toBeDisabled();
});

test('pressing Save twice while a save runs sends one request and keeps the busy state until it ends', async ({ page }) => {
  await editTheme(page);
  const outcome = await page.evaluate(async () => {
    const original = window.fetch;
    let puts = 0;
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    window.fetch = async (url, options) => {
      if (String(url) !== '/api/settings' || options?.method !== 'PUT') return original(url, options);
      puts++;
      await gate;
      return Response.json({ error: 'Settings changed elsewhere' }, { status: 409 });
    };
    const btn = document.getElementById('save');
    try {
      const first = btn.onclick();
      const second = btn.onclick();
      const busyWhileRunning = btn.classList.contains('busy');
      release();
      const results = await Promise.all([first, second]);
      return { puts, busyWhileRunning, busyAfter: btn.classList.contains('busy'), results };
    } finally {
      window.fetch = original;
    }
  });
  expect(outcome).toEqual({ puts: 1, busyWhileRunning: true, busyAfter: false, results: [false, false] });
});

test('a section introduction is measured again after the language changes', async ({ page }) => {
  await page.goto('/settings/#pages');
  const lead = page.locator('#pages > .lead');
  await expect(lead).toHaveClass(/\blong\b/);
  // a short text marks it as not expandable; switching the language puts the full text back
  await lead.evaluate(el => { el.textContent = 'Short.'; fitLeads(); });
  await expect(lead).not.toHaveClass(/\blong\b/);
  await page.evaluate(() => applyLanguageUi('en'));
  await expect(lead).toHaveClass(/\blong\b/);
  await expect(lead).toHaveAttribute('role', 'button');
});

// An option that does nothing while another is off is not offered: the Trackpad's scroll ticks follow its haptic feedback.
test('a widget option that needs another is shown only while that one is on', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg && cfg.pages); // the settings are loaded
  await page.evaluate(() => {
    const p = curPage();
    p.widgets.push({ id: 'tp-test', type: 'trackpad', x: 0, y: 0, w: 6, h: 6, options: { control: true } });
    selWidget = p.widgets.length - 1;
    renderInspector();
  });
  const inspector = page.locator('#inspector');
  const ticks = inspector.getByText('Tick while scrolling');
  const haptics = inspector.locator('.field', { hasText: 'Haptic feedback' }).locator('select');
  const inertial = inspector.locator('label.check', { hasText: 'Inertial scrolling' }).locator('input[type="checkbox"]');
  const doubleTap = inspector.locator('label.check', { hasText: 'Double-tap to drag' }).locator('input[type="checkbox"]');
  const holdInput = inspector.locator('.field', { hasText: /Drag hold duration|Double-tap interval/ }).locator('label');
  // the Trackpad's options come in groups, each under its own heading, with the switch that allows control first
  await expect(inspector.locator('h4.opt-section')).toHaveText(['Pointer', 'Scrolling', 'Haptics']);
  expect(await inspector.locator('h4.opt-section, .field label, label.check').allTextContents().then((t) => t.slice(0, 6).map((x) => x.trim())))
    .toEqual(['Allow controlling the mouse from the phone', 'Pointer', 'Pointer sensitivity', 'Pointer acceleration', 'Double-tap to drag', 'Drag hold duration (ms)']);
  await doubleTap.check();
  await expect(holdInput).toHaveText('Double-tap interval (ms)');
  await doubleTap.uncheck();
  await expect(holdInput).toHaveText('Drag hold duration (ms)');
  await expect(haptics).toHaveValue('normal');
  await expect(inertial).toBeChecked();
  await expect(ticks).toBeVisible();
  await haptics.selectOption('off');
  await expect(ticks).toHaveCount(0);
  await haptics.selectOption('light');
  await expect(ticks).toBeVisible();
});

// The Smart Stack's own settings for a card draw the same groups and hide the same options as the widget's.
test('the settings of a Trackpad inside a Smart Stack have its groups and hide the scroll tick with haptics off', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg && cfg.pages);
  await page.evaluate(() => {
    const p = curPage();
    p.widgets.push({ id: 'stack-test', type: 'stack', x: 0, y: 0, w: 6, h: 6, options: { widgets: [{ type: 'trackpad', options: { control: true, haptics: 'off' } }] } });
    selWidget = p.widgets.length - 1;
    activeStackSubIdx = 0;
    renderInspector();
  });
  const config = page.locator('#inspector .stack-sub-config');
  await expect(config.locator('h4.opt-section')).toHaveText(['Pointer', 'Scrolling', 'Haptics']);
  await expect(config.getByText('Drag hold duration (ms)')).toBeVisible();
  await config.locator('label.check', { hasText: 'Double-tap to drag' }).locator('input[type="checkbox"]').check();
  await expect(config.getByText('Double-tap interval (ms)')).toBeVisible();
  await expect(config.getByText('Haptic feedback')).toBeVisible();
  await expect(config.getByText('Tick while scrolling')).toHaveCount(0);
});

test('edits during a save and its reload stay dirty on top of the new server version', async ({ page }) => {
  const submittedTheme = await editTheme(page);
  const nextTheme = submittedTheme === 'graphite' ? 'warm' : 'graphite';
  await page.evaluate(() => {
    const original = window.fetch;
    const saved = window.settingsSaveFixture = { puts: [], reading: false };
    const putGate = new Promise(resolve => { saved.releasePut = resolve; });
    const readGate = new Promise(resolve => { saved.releaseRead = resolve; });
    window.fetch = async (url, options) => {
      if (String(url) !== '/api/settings') return original(url, options);
      if (options?.method === 'PUT') {
        const body = JSON.parse(options.body);
        saved.puts.push({ display: body.display, version: options.headers['X-Config-Version'] });
        if (saved.puts.length === 1) await putGate;
        return original(url, options);
      }
      const response = await original(url, options);
      if (saved.puts.length !== 1) return response;
      saved.reading = true;
      await readGate;
      const server = await response.json();
      server.display.idleReturnSec = 45;
      server.pages[0].icon = '🧭';
      return Response.json(server, { headers: response.headers });
    };
    saved.first = save();
  });
  await page.waitForFunction(() => window.settingsSaveFixture.puts.length === 1);
  await page.locator('[data-bind="display.theme"]').selectOption(nextTheme);
  await page.evaluate(() => window.settingsSaveFixture.releasePut());
  await page.waitForFunction(() => window.settingsSaveFixture.reading);
  await page.evaluate(() => {
    const accent = document.querySelector('[data-bind="display.accent"]');
    accent.value = '#225588';
    accent.dispatchEvent(new Event('input'));
    cfg.pages[0].title = 'Edited during reload';
    changed();
    window.settingsSaveFixture.releaseRead();
  });

  expect(await page.evaluate(() => window.settingsSaveFixture.first)).toBe(true);
  await expect(page.locator('[data-bind="display.theme"]')).toHaveValue(nextTheme);
  await expect(page.locator('[data-bind="display.accent"]')).toHaveValue('#225588');
  expect(await page.evaluate(() => cfg.display.idleReturnSec)).toBe(45);
  expect(await page.evaluate(() => cfg.pages[0])).toMatchObject({ title: 'Edited during reload', icon: '🧭' });
  await expect(page.locator('#save')).toBeEnabled();

  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  const [first, second] = await page.evaluate(() => window.settingsSaveFixture.puts);
  expect(first.display.theme).toBe(submittedTheme);
  expect(second.display).toMatchObject({ theme: nextTheme, accent: '#225588', idleReturnSec: 45 });
  expect(second.version).not.toBe(first.version);
});

test('an Apply JSON copilot array becomes the default Copilot section', async ({ page }) => {
  await page.goto('/settings/#general');
  await page.waitForFunction(() => typeof cfg === 'object' && cfg !== null);
  const copilot = await page.evaluate(() => {
    cfg.copilot = [];
    fillDefaults();
    return { isArray: Array.isArray(cfg.copilot), value: { ...cfg.copilot } };
  });
  expect(copilot).toEqual({ isArray: false, value: { sessions: false, watchWsl: false, shareSessionTitles: false } });
});

test('reordering two newly added blank-id pages during a save keeps each server-assigned id on the right page (#1646)', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg && Array.isArray(cfg.pages) && cfg.pages.length > 0);
  await page.evaluate(() => {
    cfg.pages.push(
      { id: '', title: 'Alpha page', icon: 'A', enabled: true, widgets: [] },
      { id: '', title: 'Beta page', icon: 'B', enabled: true, widgets: [] },
    );
    renderPages();
    changed();
    const original = window.fetch;
    const fx = window.pageOrderSaveFixture = { puts: 0 };
    const putGate = new Promise(resolve => { fx.releasePut = resolve; });
    window.fetch = async (url, options) => {
      if (String(url) !== '/api/settings') return original(url, options);
      if (options?.method === 'PUT') {
        fx.puts++;
        await putGate;
        return original(url, options);
      }
      const response = await original(url, options);
      const server = await response.json();
      // Record the ids the server assigned to the two new pages in submitted order (Alpha first, Beta second).
      const alpha = server.pages.find(p => p.title === 'Alpha page');
      const beta = server.pages.find(p => p.title === 'Beta page');
      fx.assigned = { alpha: alpha?.id, beta: beta?.id };
      return Response.json(server, { headers: response.headers });
    };
    fx.saving = save();
  });
  await page.waitForFunction(() => window.pageOrderSaveFixture.puts === 1);
  // Swap the two new blank-id pages and rename the moved one while the PUT is in flight.
  await page.evaluate(() => {
    const n = cfg.pages.length;
    [cfg.pages[n - 2], cfg.pages[n - 1]] = [cfg.pages[n - 1], cfg.pages[n - 2]];
    cfg.pages[n - 2].title = 'Beta renamed';
    renderPages();
    changed();
    window.pageOrderSaveFixture.releasePut();
  });
  expect(await page.evaluate(() => window.pageOrderSaveFixture.saving)).toBe(true);
  const assigned = await page.evaluate(() => window.pageOrderSaveFixture.assigned);
  expect(assigned.alpha).toBeTruthy();
  expect(assigned.beta).toBeTruthy();
  expect(assigned.alpha).not.toBe(assigned.beta);
  const lastTwo = await page.evaluate(() => cfg.pages.slice(-2).map(p => ({ id: p.id, title: p.title })));
  expect(lastTwo).toEqual([
    { id: assigned.beta, title: 'Beta renamed' },
    { id: assigned.alpha, title: 'Alpha page' },
  ]);
  await expect(page.locator('#save')).toBeEnabled();
});

test('editing mail accounts during a save preserves the server passwordSet flag (#1646)', async ({ page }) => {
  await page.goto('/settings/#connections');
  await page.waitForFunction(() => cfg && cfg.mail && Array.isArray(cfg.mail.accounts));
  await page.evaluate(() => {
    cfg.mail.enabled = true;
    cfg.mail.accounts = [{
      name: 'Work', host: 'imap.example.com', port: 993, startTls: false,
      username: 'alice@example.com', password: 'secret-password', folders: 'INBOX',
    }];
    renderMail();
    changed();
    const original = window.fetch;
    const fx = window.mailSaveFixture = { puts: 0 };
    const putGate = new Promise(resolve => { fx.releasePut = resolve; });
    window.fetch = async (url, options) => {
      if (String(url) !== '/api/settings') return original(url, options);
      if (options?.method === 'PUT') {
        fx.puts++;
        await putGate;
        return original(url, options);
      }
      const response = await original(url, options);
      const server = await response.json();
      // Simulate the agent storing the write-only password and returning passwordSet: true instead.
      server.mail.accounts = server.mail.accounts.map(({ password, ...rest }) => ({
        ...rest, passwordSet: !!(password || rest.passwordSet),
      }));
      return Response.json(server, { headers: response.headers });
    };
    fx.saving = save();
  });
  await page.waitForFunction(() => window.mailSaveFixture.puts === 1);
  // While the save is in flight, edit the existing account and add a second one.
  await page.evaluate(() => {
    cfg.mail.accounts[0].folders = 'INBOX, Alerts';
    cfg.mail.accounts.push({
      name: 'Personal', host: 'imap.personal.example', port: 993, startTls: false,
      username: 'bob@personal.example', folders: 'INBOX',
    });
    renderMail();
    changed();
    window.mailSaveFixture.releasePut();
  });
  expect(await page.evaluate(() => window.mailSaveFixture.saving)).toBe(true);
  const accounts = await page.evaluate(() => cfg.mail.accounts.map(a => ({
    name: a.name, folders: a.folders, passwordSet: !!a.passwordSet, hasPlainPassword: Object.prototype.hasOwnProperty.call(a, 'password'),
  })));
  expect(accounts).toEqual([
    { name: 'Work', folders: 'INBOX, Alerts', passwordSet: true, hasPlainPassword: false },
    { name: 'Personal', folders: 'INBOX', passwordSet: false, hasPlainPassword: false },
  ]);
  await expect(page.locator('#save')).toBeEnabled();
});

test('concurrently replaced or prepended mail accounts never rebase onto a different account (#1646)', async ({ page }) => {
  await page.goto('/settings/#connections');
  await page.waitForFunction(() => cfg && cfg.mail && Array.isArray(cfg.mail.accounts));
  const result = await page.evaluate(() => {
    const a = { name: 'Alpha', host: 'imap.alpha.example', port: 993, startTls: false, username: 'a@example.com', folders: 'INBOX' };
    const b = { name: 'Beta', host: 'imap.beta.example', port: 993, startTls: false, username: 'b@example.com', folders: 'INBOX' };
    const c = { name: 'Gamma', host: 'imap.gamma.example', port: 993, startTls: false, username: 'c@example.com', folders: 'INBOX', passwordSet: true };
    const x = { name: 'Extra', host: 'imap.extra.example', port: 993, startTls: false, username: 'x@example.com', folders: 'INBOX', passwordSet: true };

    // Case 1: equal lengths [A, B] -> [B, C]; editing A must not overwrite B.
    const root1 = { mail: { accounts: [a, b] } };
    const submitted1 = JSON.parse(JSON.stringify(root1));
    const rows1 = captureSettingsRows(root1);
    a.password = 'new-alpha-secret';
    const server1 = { mail: { accounts: [{ ...b, passwordSet: true }, c] } };
    const rebased1 = rebaseSettings(submitted1, root1, server1, rows1);

    // Case 2: prepended extra server row [A, B] -> [X, A, B]; editing A must rebase onto A, not X.
    const a2 = { name: 'Alpha', host: 'imap.alpha.example', port: 993, startTls: false, username: 'a@example.com', folders: 'INBOX' };
    const b2 = { name: 'Beta', host: 'imap.beta.example', port: 993, startTls: false, username: 'b@example.com', folders: 'INBOX' };
    const root2 = { mail: { accounts: [a2, b2] } };
    const submitted2 = JSON.parse(JSON.stringify(root2));
    const rows2 = captureSettingsRows(root2);
    a2.folders = 'INBOX, Work';
    const server2 = { mail: { accounts: [x, { ...a2, folders: 'INBOX', passwordSet: true }, { ...b2, passwordSet: true }] } };
    const rebased2 = rebaseSettings(submitted2, root2, server2, rows2);

    return { r1: rebased1.mail.accounts, r2: rebased2.mail.accounts };
  });

  expect(result.r1.map(r => ({ host: r.host, password: r.password ?? null, passwordSet: !!r.passwordSet }))).toEqual([
    { host: 'imap.alpha.example', password: 'new-alpha-secret', passwordSet: false },
    { host: 'imap.beta.example', password: null, passwordSet: true },
    { host: 'imap.gamma.example', password: null, passwordSet: true },
  ]);
  expect(result.r2.map(r => ({ host: r.host, folders: r.folders, passwordSet: !!r.passwordSet }))).toEqual([
    { host: 'imap.alpha.example', folders: 'INBOX, Work', passwordSet: true },
    { host: 'imap.beta.example', folders: 'INBOX', passwordSet: true },
    { host: 'imap.extra.example', folders: 'INBOX', passwordSet: true },
  ]);
});

test('renaming a printer while normalization drops an incomplete row does not duplicate it (#1646)', async ({ page }) => {
  await page.goto('/settings/#connections');
  await page.waitForFunction(() => typeof rebaseSettings === 'function');
  const printers = await page.evaluate(() => {
    const valid = { name: 'Voron', host: '192.168.1.10', port: 7125 };
    const incomplete = { name: 'Draft', host: '', port: 7125 };
    const root = { klipper: { printers: [valid, incomplete] } };
    const submitted = JSON.parse(JSON.stringify(root));
    const rows = captureSettingsRows(root);
    valid.name = 'Voron 2.4';
    const server = { klipper: { printers: [{ name: 'Voron', host: '192.168.1.10', port: 7125, apiKeySet: true }] } };
    return rebaseSettings(submitted, root, server, rows).klipper.printers;
  });
  expect(printers).toEqual([{ name: 'Voron 2.4', host: '192.168.1.10', port: 7125, apiKeySet: true }]);
});

test('Apply JSON recreating blank-id pages in unchanged order during a save retains server-assigned ids (#1646)', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => typeof rebaseSettings === 'function');
  const pages = await page.evaluate(() => {
    const p1 = { id: 'home', title: 'Home', widgets: [] };
    const p2 = { id: '', title: 'New page', widgets: [] };
    const root = { pages: [p1, p2] };
    const submitted = JSON.parse(JSON.stringify(root));
    const rows = captureSettingsRows(root);
    // Simulate Apply JSON replacing cfg with brand-new row objects in the same order while editing the new page.
    const draft = JSON.parse(JSON.stringify(root));
    draft.pages[1].title = 'Edited via JSON';
    const server = { pages: [{ id: 'home', title: 'Home', widgets: [] }, { id: 'page-2', title: 'New page', widgets: [] }] };
    return rebaseSettings(submitted, draft, server, rows).pages;
  });
  expect(pages.map(p => ({ id: p.id, title: p.title }))).toEqual([
    { id: 'home', title: 'Home' },
    { id: 'page-2', title: 'Edited via JSON' },
  ]);
});
