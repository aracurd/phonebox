const { test, expect } = require('@playwright/test');

// World clocks in Settings (#2105): the cities are rows (name, zone) that are searched for, moved and removed, with
// "Edit as text" for the same Name=Zone lines. The stored value never changes shape.
const ZONES = ['Tallinn=Europe/Tallinn', 'Tokyo=Asia/Tokyo', 'London=Europe/London'];

async function open(page, zones = ZONES, results = []) {
  await page.route('https://geocoding-api.open-meteo.com/**', (route) => route.fulfill({ json: { results } }));
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg && cfg.pages);
  await page.evaluate((zones) => {
    const p = curPage();
    p.widgets.push({ id: 'wc-test', type: 'worldclock', x: 0, y: 0, w: 12, h: 2, options: { zones } });
    selWidget = p.widgets.length - 1;
    renderInspector();
  }, zones);
}
const stored = (page) => page.evaluate(() => curPage().widgets[selWidget].options.zones);
const names = (page) => page.locator('#inspector [data-zone-row] input');

test('each city is a row, in the stored order, with the main-clock hint', async ({ page }) => {
  await open(page);
  await expect(names(page)).toHaveCount(3);
  expect(await names(page).evaluateAll((els) => els.map((e) => e.value))).toEqual(['Tallinn', 'Tokyo', 'London']);
  await expect(page.locator('#inspector')).toContainText('Europe/London');
  await expect(page.locator('#inspector')).toContainText('The first city is the main clock');
  expect(await stored(page)).toEqual(ZONES);
});

test('the buttons move a city, and the first and last cannot move past the ends', async ({ page }) => {
  await open(page);
  const row = (i) => page.locator('#inspector [data-zone-row]').nth(i);
  await expect(row(0).getByRole('button', { name: 'Move up' })).toBeDisabled();
  await expect(row(2).getByRole('button', { name: 'Move down' })).toBeDisabled();
  await row(1).getByRole('button', { name: 'Move up' }).click();
  expect(await stored(page)).toEqual(['Tokyo=Asia/Tokyo', 'Tallinn=Europe/Tallinn', 'London=Europe/London']);
  await row(0).getByRole('button', { name: 'Move down' }).click();
  expect(await stored(page)).toEqual(ZONES);
});

test('a city can be dragged to a new place', async ({ page }) => {
  await open(page);
  const row = (i) => page.locator('#inspector [data-zone-row]').nth(i);
  await row(2).locator('span[aria-hidden]').hover();
  await page.mouse.down();
  await row(2).dragTo(row(0));
  expect(await stored(page)).toEqual(['London=Europe/London', 'Tallinn=Europe/Tallinn', 'Tokyo=Asia/Tokyo']);
});

test('renaming keeps the zone, and removing drops the line', async ({ page }) => {
  await open(page);
  await names(page).nth(1).fill('Tóquio');
  await names(page).nth(1).blur();
  expect(await stored(page)).toEqual(['Tallinn=Europe/Tallinn', 'Tóquio=Asia/Tokyo', 'London=Europe/London']);
  await page.locator('#inspector [data-zone-row]').nth(0).getByRole('button', { name: 'Remove' }).click();
  expect(await stored(page)).toEqual(['Tóquio=Asia/Tokyo', 'London=Europe/London']);
});

test('a name typed with = loses it, so the Name=Zone line still splits at the right place', async ({ page }) => {
  await open(page);
  await names(page).nth(1).fill('To=kyo');
  await names(page).nth(1).blur();
  expect(await stored(page)).toEqual(['Tallinn=Europe/Tallinn', 'Tokyo=Asia/Tokyo', 'London=Europe/London']);
  await expect(names(page).nth(1)).toHaveValue('Tokyo');
  await names(page).nth(2).fill('=');
  await names(page).nth(2).blur();
  expect(await stored(page)).toEqual(['Tallinn=Europe/Tallinn', 'Tokyo=Asia/Tokyo', 'London=Europe/London']);
  await expect(names(page).nth(2)).toHaveValue('London'); // the box shows the kept name, not the typed '='
});

test('a search adds the city with its zone; a place without a known zone cannot be picked; no line twice', async ({ page }) => {
  await open(page, ZONES, [
    { name: 'Lisbon', admin1: 'Lisbon', country: 'Portugal', timezone: 'Europe/Lisbon' },
    { name: 'Nowhere', country: 'Atlantis', timezone: 'Mars/Olympus' },
    { name: 'Tokyo', country: 'Japan', timezone: 'Asia/Tokyo' },
  ]);
  const find = page.getByPlaceholder('Search for a city to add');
  await find.fill('lis');
  await find.press('Enter');
  const results = page.locator('#inspector .results button');
  await expect(results).toHaveCount(3);
  await expect(results.nth(1)).toBeDisabled();
  await results.nth(0).click();
  expect(await stored(page)).toEqual([...ZONES, 'Lisbon=Europe/Lisbon']);
  await expect(names(page)).toHaveCount(4);
  await find.fill('tok');
  await find.press('Enter');
  await page.locator('#inspector .results button').nth(2).click();
  expect(await stored(page)).toEqual([...ZONES, 'Lisbon=Europe/Lisbon']);
});

test('Edit as text shows the same lines and writes them back', async ({ page }) => {
  await open(page);
  await page.getByRole('button', { name: 'Edit as text' }).click();
  const box = page.locator('#inspector textarea');
  await expect(box).toHaveValue(ZONES.join('\n'));
  await box.fill('UTC=Etc/UTC\nBerlin=Europe/Berlin');
  expect(await stored(page)).toEqual(['UTC=Etc/UTC', 'Berlin=Europe/Berlin']);
  await page.getByRole('button', { name: 'Edit as list' }).click();
  expect(await names(page).evaluateAll((els) => els.map((e) => e.value))).toEqual(['UTC', 'Berlin']);
});

test('a zone the panel does not know is marked in its row', async ({ page }) => {
  await open(page, ['Home=Mars/Olympus']);
  await expect(page.locator('#inspector [data-zone-row]')).toContainText('Unknown time zone');
});

test('the new strings exist in every language', async ({ page }) => {
  await page.goto('/settings/');
  const missing = await page.evaluate(() => {
    const I = window.PhoneBoxI18n;
    const keys = ['s.wc.search', 's.wc.first', 's.wc.editText', 's.wc.editList', 's.wc.up', 's.wc.down', 's.wc.remove', 's.wc.unknown', 's.wc.noZone'];
    return I.LANGUAGES.filter(({ code }) => keys.some((k) => !I.STRINGS[code]?.[k])).map((l) => l.code);
  });
  expect(missing).toEqual([]);
});
