const { test, expect } = require('@playwright/test');

// Rotation page picker: enabling needs two runnable pages, subsets persist,
// and shrinking below two while on is refused.
async function general(page) {
  await page.goto('/settings/');
  await page.getByRole('link', { name: 'General' }).click();
  await expect(page.locator('#rotationPages')).toBeVisible();
}

test('enabling rotation needs two enabled pages', async ({ page }) => {
  await general(page);
  await page.evaluate(() => {
    cfg.pages.filter((p) => p.id).forEach((p, i) => { p.enabled = i < 1; });
    renderPageEditor(); changed();
  });
  await page.locator('#rotationEnabledChk').click();
  await expect(page.locator('#toast')).toContainText('at least two pages');
  expect(await page.evaluate(() => !!cfg.display.rotationEnabled)).toBe(false);
  await page.evaluate(() => {
    cfg.pages.filter((p) => p.id).forEach((p, i) => { p.enabled = i < 2; });
    renderPageEditor(); changed();
  });
  await page.locator('#rotationEnabledChk').click();
  expect(await page.evaluate(() => !!cfg.display.rotationEnabled)).toBe(true);
});

test('a custom subset persists and rechecking all clears it', async ({ page }) => {
  await general(page);
  const ids = await page.evaluate(() => cfg.pages.filter((p) => p.id).map((p) => p.id));
  expect(ids.length).toBeGreaterThanOrEqual(4);
  const box = page.locator('#rotationPages');
  const checks = box.locator('input[type="checkbox"]');
  for (let i = 2; i < ids.length; i++) await checks.nth(i).uncheck({ force: true }); // the settings page ticks live data; force skips pointer-stability waits
  await expect.poll(async () => page.evaluate(() => cfg.display.rotationPages), { timeout: 5000 }).toEqual(ids.slice(0, 2));
  for (let i = 2; i < ids.length; i++) await checks.nth(i).check({ force: true }); // see above
  await expect.poll(async () => page.evaluate(() => cfg.display.rotationPages ?? null), { timeout: 5000 }).toBeNull();
});

test('shrinking below two pages while on is refused', async ({ page }) => {
  await general(page);
  await page.evaluate(() => {
    cfg.pages.filter((p) => p.id).forEach((p, i) => { p.enabled = i < 2; });
    cfg.display.rotationEnabled = true;
    renderPageEditor(); changed();
  });
  // raw DOM click: the settings page ticks live timers and the live preview reloads,
  // which defeat Playwright's pointer-stability and navigation waits
  await page.evaluate(() => {
    document.querySelectorAll('#rotationPages input[type="checkbox"]')[1].click();
  });
  await page.waitForTimeout(500);
  await expect(page.locator('#toast')).toContainText('at least two pages');
  expect(await page.evaluate(() => cfg.display.rotationPages ?? null)).toBeNull();
});

test('ticking a page while on is accepted even when the chosen pages were disabled since', async ({ page }) => {
  await general(page);
  const ids = await page.evaluate(() => {
    const all = cfg.pages.filter((p) => p.id);
    cfg.display.rotationPages = [all[0].id, all[1].id];
    cfg.display.rotationEnabled = true;
    all.forEach((p, i) => { p.enabled = i >= 2; }); // the two chosen pages are disabled now
    renderPageEditor(); changed();
    return all.map((p) => p.id);
  });
  await page.evaluate(() => {
    document.querySelectorAll('#rotationPages input[type="checkbox"]')[2].click();
  });
  await expect.poll(async () => page.evaluate(() => cfg.display.rotationPages), { timeout: 5000 })
    .toEqual([ids[0], ids[1], ids[2]]);
});

test('a page in the rotation has its own time field, cleared when empty or unchecked', async ({ page }) => {
  await general(page);
  const ids = await page.evaluate(() => cfg.pages.filter((p) => p.id && !p.subPage).map((p) => p.id));
  const field = (i) => page.locator('#rotationPages .rotation-page-sec').nth(i);
  await expect(page.locator('#rotationPages .rotation-page-sec')).toHaveCount(ids.length);
  // empty by default; the global value is the placeholder
  const global = await page.evaluate(() => String(cfg.display.rotationSec || 15));
  await expect(field(0)).toHaveValue('');
  await expect(field(0)).toHaveAttribute('placeholder', global);
  // a value is stored for that page only and clamped to 5-3600 s
  await field(0).fill('2');
  await field(0).dispatchEvent('change');
  await expect.poll(() => page.evaluate(() => cfg.display.rotationPageSec), { timeout: 5000 }).toEqual({ [ids[0]]: 5 });
  // emptying it removes the entry, and the setting goes back to null
  await field(0).fill('');
  await field(0).dispatchEvent('change');
  await expect.poll(() => page.evaluate(() => cfg.display.rotationPageSec ?? null), { timeout: 5000 }).toBeNull();
  // taking the page out of the rotation drops its time and its field
  await field(1).fill('45');
  await field(1).dispatchEvent('change');
  await expect.poll(() => page.evaluate(() => cfg.display.rotationPageSec), { timeout: 5000 }).toEqual({ [ids[1]]: 45 });
  await page.locator('#rotationPages input[type="checkbox"]').nth(1).uncheck({ force: true });
  await expect.poll(() => page.evaluate(() => cfg.display.rotationPageSec ?? null), { timeout: 5000 }).toBeNull();
  await expect(page.locator('#rotationPages .rotation-page-sec')).toHaveCount(ids.length - 1);
});

test('a typed page time counts before the field is left, and the global value refreshes the placeholders', async ({ page }) => {
  await general(page);
  const ids = await page.evaluate(() => cfg.pages.filter((p) => p.id && !p.subPage).map((p) => p.id));
  const fields = page.locator('#rotationPages .rotation-page-sec');
  // typing alone (no change event) is enough for a keyboard save to see it
  await fields.nth(0).fill('30');
  await expect.poll(() => page.evaluate(() => cfg.display.rotationPageSec), { timeout: 5000 }).toEqual({ [ids[0]]: 30 });
  expect(await page.evaluate(() => !$('save').disabled)).toBe(true);
  // the bound "Rotate every" input updates the placeholders of the pages without their own time
  await page.locator('[data-bind="display.rotationSec"]').fill('60');
  await expect(fields.nth(1)).toHaveAttribute('placeholder', '60');
  await expect(fields.nth(0)).toHaveValue('30');
});
