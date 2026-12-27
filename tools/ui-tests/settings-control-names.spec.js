// Every control of the settings page has a name a screen reader can say. Most texts stand beside their control, so the
// page ties them together (nameControls in settings.html); a new field gets its name the same way.
const { test, expect } = require('@playwright/test');

const loaded = (page) => expect.poll(() => page.evaluate(() => typeof settingsLoaded !== 'undefined' && settingsLoaded === true), { timeout: 15_000 }).toBe(true);

test('every control that can be reached has a name', async ({ page }) => {
  await page.goto('/settings/#general');
  await loaded(page);
  // a rule with a group inside a group: its lines have no words before the controls
  await page.evaluate(() => {
    cfg.rules.push({ id: 'nested', enabled: true, when: 'all', then: 'goto', page: cfg.pages[0].id, conditions: [
      { when: 'cpu-above', value: 80 }, { when: 'any', conditions: [{ when: 'session-waiting' }, { when: 'quota-above', value: 80 }, { when: 'push', match: 'door', op: 'stale', arg: '60' }] }] });
    renderRules();
  });
  // a condition's number is named after what it limits, not "When" like the list before it
  const numbers = await page.evaluate(() => [...document.querySelectorAll('.rgroup input[type=number]')].map((e) => e.getAttribute('aria-label')));
  expect(numbers.length).toBe(3);
  for (const name of numbers) expect(name).toMatch(/(CPU|quota).*%|no update for seconds/i);
  // a field with an example in words keeps it as its name instead of the row's "When"; one that only shows 0 takes the row's
  const fields = await page.evaluate(() => [...document.querySelectorAll('.line input[placeholder]:not([placeholder=""])')]
    .map((e) => [e.placeholder, (e.getAttribute('aria-labelledby') || '').split(' ').map((id) => document.getElementById(id)?.textContent || '').join(' ').trim() || e.getAttribute('aria-label') || '']));
  expect(fields.filter(([example]) => example === '0').length).toBeGreaterThan(0);
  for (const [example, name] of fields) if (!/\p{L}/u.test(example)) expect(name, example).toMatch(/\p{L}/u);
  expect(fields.filter(([example, name]) => /\p{L}/u.test(example) && /^(When|Then)$/.test(name))).toEqual([]);
  const nameless = await page.evaluate(() => {
    const said = (e) => e.getAttribute('aria-label')
      || (e.getAttribute('aria-labelledby') || '').split(/\s+/).map((id) => document.getElementById(id)?.textContent || '').join(' ').trim()
      || [...(e.labels || [])].map((l) => l.textContent).join(' ').trim()
      || (e.tagName === 'BUTTON' ? e.textContent.trim() : '') || e.title || e.placeholder;
    return [...document.querySelectorAll('input, select, textarea')]
      // the file inputs are hidden: a button with a name opens each
      .filter((e) => !['hidden', 'file'].includes(e.type) && !said(e))
      .map((e) => `${e.closest('.card')?.querySelector('h3')?.textContent || ''} / ${e.dataset.bind || e.id || e.outerHTML.slice(0, 120)}`);
  });
  // the list of examples beside a key's command field, which has the name itself
  expect(nameless.filter((n) => !n.startsWith('Edit shortcut / <select'))).toEqual([]);
});

test('a name follows the language, and a click on a field\'s label goes to its control', async ({ page }) => {
  await page.goto('/settings/#s/connections/wifi');
  await loaded(page);
  await expect(page.getByRole('checkbox', { name: 'Let the phone connect without the USB cable', includeHidden: true })).toHaveCount(1);
  await expect(page.getByLabel('Latitude', { exact: true })).toHaveAttribute('data-bind', 'weather.lat');
  // a field inside another keeps its own label
  await expect(page.getByLabel('Darken (%)', { exact: true })).toHaveAttribute('data-bind', 'display.wallpaper.dim');
  const ids = await page.evaluate(() => {
    const all = [...document.querySelectorAll('[id]')].map((e) => e.id);
    return all.filter((id, i) => all.indexOf(id) !== i);
  });
  expect(ids).toEqual([]);
  await page.evaluate(() => { cfg.display.language = 'de'; renderSettings(); });
  const name = await page.evaluate(() => {
    const e = document.querySelector('[data-bind="lan.enabled"]');
    return document.getElementById(e.getAttribute('aria-labelledby')).textContent;
  });
  expect(name).toBe('Verbindung ohne USB-Kabel erlauben');
  await page.goto('/settings/#general');
  await loaded(page);
  await page.evaluate(() => { document.querySelector('[data-bind="weather.lat"]').closest('.field').querySelector('label').click(); });
  expect(await page.evaluate(() => document.activeElement?.dataset.bind)).toBe('weather.lat');
});
