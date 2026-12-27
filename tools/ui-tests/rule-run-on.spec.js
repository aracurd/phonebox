// "Run on" of a rule (#1800): the phones it is for, in Settings › Rules. The web demo lists two phones.
const { test, expect } = require('@playwright/test');

const BISON = '3f9a1c0d7b2e', TABLET = 'c81e728d9d4c';

async function openRules(page, rules, phones = []) {
  await page.goto('/panel/');
  await page.evaluate(async ({ rules, phones }) => {
    localStorage.clear();
    const config = await (await fetch('/api/settings')).json();
    config.rules = rules; config.phones = phones;
    localStorage.setItem('pb-demo-config', JSON.stringify(config));
  }, { rules, phones });
  await page.goto('/settings/#rules');
  const cards = page.locator('#ruleList > .rule');
  await expect(cards).toHaveCount(rules.length);
  return cards;
}
const inEditor = (page, i = 0) => page.evaluate((n) => cfg.rules[n].phones ?? null, i);

test('ticked phones are kept by the rule, named in its sentence, and none means every phone', async ({ page }) => {
  const card = (await openRules(page, [{ id: 'n', name: 'Live', enabled: true, when: 'always', then: 'notify' }],
    [{ id: TABLET, name: 'Desk tablet' }])).first();
  await expect(card.locator('.run-on')).toHaveCount(1); // once the phones are read
  await card.locator('.ropts summary').click();
  await expect(card.locator('.run-on').getByRole('checkbox')).toHaveCount(2);
  await expect(card.locator('.rsentence')).not.toContainText('Only on these phones');

  await card.getByRole('checkbox', { name: 'Desk tablet' }).check();
  expect(await inEditor(page)).toEqual([TABLET]);
  await expect(card.locator('.rsentence')).toContainText('Only on these phones: Desk tablet.');
  await expect(card.locator('.ropts summary')).toContainText('Desk tablet');

  await card.getByRole('checkbox', { name: 'Desk tablet' }).uncheck();
  expect(await inEditor(page)).toBeNull();
  await expect(card.locator('.ropts summary')).not.toContainText('Desk tablet');
  await expect(card.locator('.rsentence')).not.toContainText('Only on these phones');
});

test('a phone that is away stays listed, and the phone screen option leaves with chosen phones', async ({ page }) => {
  const card = (await openRules(page, [{ id: 'a', enabled: true, when: 'idle', value: 5, then: 'night', screenOff: true, phones: ['gone0342abcd'] }])).first();
  await expect(card.locator('.run-on').getByRole('checkbox')).toHaveCount(3);
  const away = card.getByRole('checkbox', { name: 'Phone gone0342… (not seen lately)' });
  await expect(away).toBeChecked();
  await expect(card.getByText("Also turn the phone's screen off")).toHaveCount(0);
  await away.click(); // unticked, it leaves the list
  await expect(away).toHaveCount(0);
  await expect(card.getByText("Also turn the phone's screen off")).toHaveCount(1);
});

test('what happens on the computer has no phones to choose', async ({ page }) => {
  const cards = await openRules(page, [
    { id: 'n', enabled: true, when: 'always', then: 'notify' }, { id: 'p', enabled: true, when: 'always', then: 'push', key: 'x' },
    { id: 's', enabled: true, when: 'always', then: 'shortcut', phones: [TABLET] }, // left from another action
  ]);
  await expect(cards.nth(0).locator('.run-on')).toHaveCount(1);
  await expect(cards.nth(1).locator('.run-on')).toHaveCount(0);
  await expect(cards.nth(2).locator('.run-on')).toHaveCount(0);
});
