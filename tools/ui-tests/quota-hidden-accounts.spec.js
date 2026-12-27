// hiddenAccounts (#2141): a widget with its own Providers list can keep single accounts of a provider out of its cards.
// A bare provider id there is ignored (the main account is hidden by unticking the provider), a widget that follows the
// shared list has nothing to hide from, and a widget without the option shows every account of its providers, as before.
const { test, expect } = require('@playwright/test');

const NOW = Date.now();
const limit = (percent) => [{ label: '5 hour', percent, resetsAt: NOW + 3600_000 }];
const QUOTAS = {
  providers: [
    { id: 'claude', name: 'Claude', plan: 'Max', updatedAt: NOW, limits: limit(40) },
    { id: 'claude@work', name: 'Claude (work)', plan: 'Team', updatedAt: NOW, limits: limit(12) },
    { id: 'claude@home', name: 'Claude (home)', plan: 'Pro', updatedAt: NOW, limits: limit(55) },
    { id: 'codex', name: 'Codex', plan: 'Plus', updatedAt: NOW, limits: limit(0) },
  ],
};

/** A panel with one widget, the given shared list (`undefined` = none saved) and the demo quotas. */
async function panel(page, widget, shared) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ widget, shared }) => {
    localStorage.clear();
    const cfg = { night: { enabled: false }, rules: [], shortcuts: [], display: { idleReturnSec: 0 },
      pages: [{ id: 'p', title: 'P', widgets: [{ id: 'w', x: 0, y: 0, w: 12, h: 6, ...widget }] }] };
    if (shared !== undefined) cfg.codexBar = { providers: shared, rotate: false, pageSize: 0, rotateInterval: 8 };
    localStorage.setItem('pb-demo-config', JSON.stringify(cfg));
  }, { widget, shared });
  await page.goto('/panel/');
  await expect(page.locator(`.w-${widget.type}`)).toHaveCount(1);
  await page.evaluate(async (q) => {
    const { D, emit } = await import('/panel/main.js');
    D.quotas = q;
    emit('quotas');
  }, QUOTAS);
}

const quotas = (options = {}) => ({ type: 'quotas', options: { rotate: false, pageSize: 0, ...options } });
const clock = (options = {}) => ({ type: 'clock', options: { status: true, date: false, weather: false, ...options } });
const cards = (page) => page.locator('.w-quotas .q-card:not(.q-overview-card) .q-name');
const statusQuotas = (page) => page.locator('.w-clock .status .qm');

// ---- the panel

test('a hidden account is left out of a widget that lists its provider, the other cards stay', async ({ page }) => {
  await panel(page, quotas({ providers: ['claude', 'codex'], hiddenAccounts: ['claude@work'] }));
  await expect(cards(page)).toHaveText(['Claude', 'Claude (home)', 'Codex']);
});

test('without hiddenAccounts a provider still shows every one of its accounts, as before', async ({ page }) => {
  await panel(page, quotas({ providers: ['claude', 'codex'] }));
  await expect(cards(page)).toHaveText(['Claude', 'Claude (work)', 'Claude (home)', 'Codex']);
  await panel(page, quotas({ providers: ['claude', 'codex'], hiddenAccounts: [] }));
  await expect(cards(page)).toHaveCount(4);
});

test('the Clock status line honours hiddenAccounts too', async ({ page }) => {
  await panel(page, clock({ providers: ['claude'], hiddenAccounts: ['claude@work'] }));
  await expect(statusQuotas(page)).toHaveCount(2); // Claude and Claude (home)
  await expect(page.locator('.w-clock .status')).not.toContainText('work');
});

test('a bare provider id in hiddenAccounts is ignored: the main account is never hidden this way', async ({ page }) => {
  await panel(page, quotas({ providers: ['claude', 'codex'], hiddenAccounts: ['claude', 'codex'] }));
  await expect(cards(page)).toHaveText(['Claude', 'Claude (work)', 'Claude (home)', 'Codex']);
});

test('a widget that follows the shared list has nothing to hide from', async ({ page }) => {
  await panel(page, quotas({ hiddenAccounts: ['claude@work'] }), ['claude']);
  await expect(cards(page)).toHaveText(['Claude', 'Claude (work)', 'Claude (home)']);
});

test('an account named in the list itself is hidden too when hiddenAccounts has it', async ({ page }) => {
  await panel(page, quotas({ providers: ['claude@work', 'claude@home'], hiddenAccounts: ['claude@work'] }));
  await expect(cards(page)).toHaveText(['Claude (home)']);
});

test('an app that does not know hiddenAccounts matches as before: every account of a listed provider shows', async ({ page }) => {
  await panel(page, quotas({ providers: ['claude'] }));
  // the two-argument call is what the panel made before hiddenAccounts, and what an older phone app still makes
  const shown = await page.evaluate(async () => {
    const { quotaWanted } = await import('/panel/main.js');
    return [quotaWanted(['claude'], 'claude@work'), quotaWanted(['claude'], 'claude'), quotaWanted(['claude@home'], 'claude@work')];
  });
  expect(shown).toEqual([true, true, false]);
});

test('hiddenAccountsFor trims, de-duplicates, drops what is no account id and keeps the first 32', async ({ page }) => {
  await panel(page, quotas({ providers: ['claude'] }));
  const result = await page.evaluate(async () => {
    const { hiddenAccountsFor } = await import('/panel/main.js');
    const many = Array.from({ length: 40 }, (_, i) => `claude@a${i + 1}`);
    const list = hiddenAccountsFor({ providers: ['claude'], hiddenAccounts: ['  claude@a1  ', 'claude@a1', 7, null, '', '@x', 'claude@', 'claude', ...many.slice(1)] });
    return {
      count: list.length, first: list[0], last: list[list.length - 1],
      followsShared: hiddenAccountsFor({ hiddenAccounts: ['claude@work'] }), notAList: hiddenAccountsFor({ providers: ['claude'], hiddenAccounts: 'claude@work' }),
      // ASCII white space only, as the agent trims: U+FEFF and U+0085 stay part of the id
      ascii: hiddenAccountsFor({ providers: ['claude'], hiddenAccounts: ['\tclaude@tab\r\n', '\uFEFFclaude@bom', 'claude@nel\u0085'] }),
    };
  });
  expect(result).toEqual({ count: 32, first: 'claude@a1', last: 'claude@a32', followsShared: [], notAList: [],
    ascii: ['claude@tab', '\uFEFFclaude@bom', 'claude@nel\u0085'] });
});

// ---- the editor (settings.html)

/** Opens the settings editor; the demo answers /api/quotas inside the page, so it reports the extra accounts. */
async function editor(page) {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => typeof cfg === 'object' && cfg && typeof optionField === 'function' && typeof widgetDef === 'function' && widgetDef('quotas'));
  await page.evaluate(() => {
    cfg.codexBar = { ...(cfg.codexBar || {}), providers: ['claude', 'codex'] };
    const original = window.fetch;
    window.fetch = (url, opts) => String(url).endsWith('/api/quotas')
      ? Promise.resolve(Response.json({ providers: [{ id: 'claude@work', name: 'Claude (work)' }, { id: 'claude@home', name: 'Claude (home)' }] }))
      : original(url, opts);
  });
}

/** Draws the Providers field of widget `w` into the page; keeps the widget in window.__w. */
async function inspect(page, w) {
  await page.evaluate((w) => {
    window.__w = w;
    const box = document.createElement('div');
    box.id = 'probe';
    box.append(optionField(w, widgetDef(w.type).options.find((o) => o.key === 'providers')));
    document.body.prepend(box);
  }, w);
  const probe = page.locator('#probe');
  await expect(probe.getByRole('checkbox', { name: 'Claude (work)' })).toHaveCount(1); // the accounts have arrived
  return probe;
}

const option = (page, key) => page.evaluate((key) => window.__w.options[key], key);
const hasOption = (page, key) => page.evaluate((key) => key in window.__w.options, key);

test('with the provider ticked its accounts show as ticked, and unticking one hides just that account', async ({ page }) => {
  await editor(page);
  const probe = await inspect(page, { type: 'quotas', options: { providers: ['claude', 'codex'] } });
  const work = probe.getByRole('checkbox', { name: 'Claude (work)' }), home = probe.getByRole('checkbox', { name: 'Claude (home)' });
  await expect(work).toBeChecked();
  await expect(home).toBeChecked();

  await work.uncheck();
  expect(await option(page, 'hiddenAccounts')).toEqual(['claude@work']);
  expect(await option(page, 'providers')).toEqual(['claude', 'codex']); // the list itself is not touched
  await expect(probe.getByRole('checkbox', { name: 'Claude', exact: true })).toBeChecked();

  await home.uncheck();
  expect(await option(page, 'hiddenAccounts')).toEqual(['claude@work', 'claude@home']);
});

test('ticking a hidden account again removes it, and the option goes with the last one', async ({ page }) => {
  await editor(page);
  const probe = await inspect(page, { type: 'quotas', options: { providers: ['claude'], hiddenAccounts: ['claude@work', 'claude@home'] } });
  const work = probe.getByRole('checkbox', { name: 'Claude (work)' }), home = probe.getByRole('checkbox', { name: 'Claude (home)' });
  await expect(work).not.toBeChecked();
  await expect(home).not.toBeChecked();

  await work.check();
  expect(await option(page, 'hiddenAccounts')).toEqual(['claude@home']);
  await home.check();
  expect(await hasOption(page, 'hiddenAccounts')).toBe(false); // written only when non-empty
});

test('with the provider unticked an account is chosen through the list, as before', async ({ page }) => {
  await editor(page);
  const probe = await inspect(page, { type: 'quotas', options: { providers: ['codex', 'claude@work'] } });
  const work = probe.getByRole('checkbox', { name: 'Claude (work)' }), home = probe.getByRole('checkbox', { name: 'Claude (home)' });
  await expect(work).toBeChecked();
  await expect(home).not.toBeChecked();

  await home.check();
  expect(await option(page, 'providers')).toEqual(expect.arrayContaining(['codex', 'claude@work', 'claude@home']));
  await work.uncheck();
  expect(await option(page, 'providers')).not.toContain('claude@work');
  expect(await hasOption(page, 'hiddenAccounts')).toBe(false);
});

test('unticking the provider keeps its hidden accounts, so ticking it again restores the choice', async ({ page }) => {
  await editor(page);
  const probe = await inspect(page, { type: 'quotas', options: { providers: ['claude', 'codex'], hiddenAccounts: ['claude@work'] } });
  const claude = probe.getByRole('checkbox', { name: 'Claude', exact: true });
  await claude.uncheck();
  expect(await option(page, 'providers')).toEqual(['codex']);
  expect(await option(page, 'hiddenAccounts')).toEqual(['claude@work']);
  await claude.check();
  await expect(probe.getByRole('checkbox', { name: 'Claude (work)' })).not.toBeChecked();
});

test('the account boxes follow their provider at once, keeping hiddenAccounts and the focus', async ({ page }) => {
  await editor(page);
  const probe = await inspect(page, { type: 'quotas', options: { providers: ['claude', 'codex'], hiddenAccounts: ['claude@work'] } });
  const claude = probe.getByRole('checkbox', { name: 'Claude', exact: true });
  const work = probe.getByRole('checkbox', { name: 'Claude (work)' }), home = probe.getByRole('checkbox', { name: 'Claude (home)' });
  await expect(home).toBeChecked();

  await claude.focus();
  await page.keyboard.press('Space'); // untick Claude from the keyboard: its cards are gone, so are their ticks
  await expect(claude).not.toBeChecked();
  await expect(home).not.toBeChecked();
  await expect(work).not.toBeChecked();
  await expect(claude).toBeFocused();
  expect(await option(page, 'hiddenAccounts')).toEqual(['claude@work']);

  await page.keyboard.press('Space'); // and back: the shown account is ticked again, the hidden one is not
  await expect(claude).toBeChecked();
  await expect(home).toBeChecked();
  await expect(work).not.toBeChecked();
  await expect(claude).toBeFocused();
  expect(await option(page, 'providers')).toEqual(['claude', 'codex']);
  expect(await option(page, 'hiddenAccounts')).toEqual(['claude@work']);
});

test('the picker trims hidden ids the same way: ASCII white space only', async ({ page }) => {
  await editor(page);
  const probe = await inspect(page, { type: 'quotas', options: { providers: ['claude'], hiddenAccounts: ['\tclaude@home\n', '\uFEFFclaude@work'] } });
  await expect(probe.getByRole('checkbox', { name: 'Claude (home)' })).not.toBeChecked(); // a tab and a line end are trimmed
  await expect(probe.getByRole('checkbox', { name: 'Claude (work)' })).toBeChecked();     // U+FEFF stays: another id
});

test('an account hidden in every widget keeps its box after a save, so it can be shown again', async ({ page }) => {
  await editor(page);
  const probe = await inspect(page, { type: 'quotas', options: { providers: ['claude', 'codex'] } });
  await probe.getByRole('checkbox', { name: 'Claude (work)' }).uncheck();
  const saved = await page.evaluate(() => JSON.parse(JSON.stringify(window.__w)));
  expect(saved.options.hiddenAccounts).toEqual(['claude@work']);

  // reopened: the agent no longer reads the hidden account, so /api/quotas leaves it out
  await page.evaluate((w) => {
    document.getElementById('probe').remove();
    window.fetch = (url, opts) => String(url).endsWith('/api/quotas')
      ? Promise.resolve(Response.json({ providers: [{ id: 'claude@home', name: 'Claude (home)' }] }))
      : Promise.reject(new Error('offline'));
    window.__w = w;
    const box = document.createElement('div');
    box.id = 'probe';
    box.append(optionField(w, widgetDef(w.type).options.find((o) => o.key === 'providers')));
    document.body.prepend(box);
  }, saved);
  const reopened = page.locator('#probe');
  await expect(reopened.getByRole('checkbox', { name: 'Claude (home)' })).toBeChecked();
  const work = reopened.getByRole('checkbox', { name: 'Claude · work' });
  await expect(work).not.toBeChecked();
  await work.check();
  expect(await hasOption(page, 'hiddenAccounts')).toBe(false);
  expect(await option(page, 'providers')).toEqual(['claude', 'codex']);
});

test('accounts and Codex homes set up in Settings get a box under their ticked provider, even if the agent lists none', async ({ page }) => {
  await editor(page);
  await page.evaluate(() => {
    cfg.quotaAccounts = [{ provider: 'zai', label: ' work ' }, { provider: 'kimi', label: 'side' }];
    cfg.codexBar.extraCodexHomes = [{ label: 'play', dir: '~/.codex-play' }];
    window.fetch = (url, opts) => String(url).endsWith('/api/quotas') ? Promise.resolve(Response.json({ providers: [] })) : Promise.reject(new Error('offline'));
    window.__w = { type: 'quotas', options: { providers: ['zai', 'codex'] } };
    const box = document.createElement('div');
    box.id = 'probe';
    box.append(optionField(window.__w, widgetDef('quotas').options.find((o) => o.key === 'providers')));
    document.body.prepend(box);
  });
  const probe = page.locator('#probe');
  await expect(probe.getByRole('checkbox', { name: /^Z\.ai · work$/ })).toBeChecked();
  await expect(probe.getByRole('checkbox', { name: /^Codex · play$/ })).toBeChecked();
  await expect(probe.getByRole('checkbox', { name: /· side$/ })).toHaveCount(0); // Kimi isn't ticked
  await probe.getByRole('checkbox', { name: /^Z\.ai · work$/ }).uncheck();
  expect(await option(page, 'hiddenAccounts')).toEqual(['zai@work']);
  // unticking Codex takes its home's box with it (the agent doesn't list it); the hidden Z.ai account keeps its box
  await probe.getByRole('checkbox', { name: 'Codex', exact: true }).uncheck();
  await expect(probe.getByRole('checkbox', { name: /^Codex · play$/ })).toHaveCount(0);
  await expect(probe.getByRole('checkbox', { name: /^Z\.ai · work$/ })).toHaveCount(1);
});

test('an account the agent lists stays after its provider is unticked, and can be picked alone as before', async ({ page }) => {
  await editor(page);
  const probe = await inspect(page, { type: 'quotas', options: { providers: ['claude', 'codex'] } });
  await probe.getByRole('checkbox', { name: 'Claude', exact: true }).uncheck();
  const work = probe.getByRole('checkbox', { name: 'Claude (work)' });
  await expect(work).not.toBeChecked();
  await work.check();
  expect(await option(page, 'providers')).toEqual(expect.arrayContaining(['codex', 'claude@work']));
  expect(await option(page, 'providers')).not.toContain('claude');
});

test('a widget that follows the shared list cannot change its accounts, and keeps no hiddenAccounts', async ({ page }) => {
  await editor(page);
  const probe = await inspect(page, { type: 'quotas', options: {} });
  await expect(probe.getByRole('checkbox', { name: 'Claude (work)' })).toBeDisabled();
  expect(await hasOption(page, 'hiddenAccounts')).toBe(false);
});

test('a hidden account is saved with the widget, and only when there is one', async ({ page }) => {
  await editor(page);
  await inspect(page, { type: 'quotas', options: { providers: ['claude'] } });
  expect(await page.evaluate(() => JSON.stringify(window.__w.options))).toBe('{"providers":["claude"]}');
  await page.locator('#probe').getByRole('checkbox', { name: 'Claude (home)' }).uncheck();
  expect(await page.evaluate(() => JSON.stringify(window.__w.options))).toBe('{"providers":["claude"],"hiddenAccounts":["claude@home"]}');
});

test('a Smart Stack card hides an account the same way, and keeps no list when none is hidden', async ({ page }) => {
  await editor(page);
  await page.evaluate(() => {
    window.__w = { type: 'stack', options: { widgets: [{ id: 'card-1', type: 'quotas', enabled: true, options: { providers: ['claude'] } }] } };
    const box = document.createElement('div');
    box.id = 'probe';
    activeStackSubIdx = 0; // the first card's settings are open
    box.append(renderStackWidgetsOption(window.__w, widgetDef('stack').options.find((o) => o.key === 'widgets')));
    document.body.prepend(box);
  });
  const work = page.locator('#probe').getByRole('checkbox', { name: 'Claude (work)' });
  await expect(work).toBeChecked();
  const card = () => page.evaluate(() => window.__w.options.widgets[0].options);

  await work.uncheck();
  expect(await card()).toEqual({ providers: ['claude'], hiddenAccounts: ['claude@work'] });
  await work.check();
  expect(await card()).toEqual({ providers: ['claude'] });
});
