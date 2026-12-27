const { test, expect } = require('@playwright/test');

// Settings › Night mode › Night screen text (#2010): warm by default, white or the accent for a desk clock by day.
async function openNight(page, textColor) {
  await page.clock.install({ time: new Date('2026-01-01T12:00:00') });
  await page.goto('/panel/');
  await expect(page.locator('#dots i')).not.toHaveCount(0);
  await page.evaluate(async (textColor) => {
    // the demo reloads its saved config every so often: keep the night settings there as well
    const key = 'pb-demo-config';
    const night = { enabled: true, start: '00:00', end: '23:59', brightness: 0.02, torch: 'off', torchMin: 5 };
    if (textColor) night.textColor = textColor;
    const saved = JSON.parse(localStorage.getItem(key) || '{}');
    localStorage.setItem(key, JSON.stringify({ ...saved, night }));
    const panel = await import('/panel/main.js');
    panel.cfg.night = night;
    panel.applyDisplay();
  }, textColor);
  await page.clock.runFor(1_100);
  await expect(page.locator('body')).toHaveClass(/(^|\s)night($|\s)/);
}

const colour = (page) => page.locator('#night').evaluate((el) => getComputedStyle(el).color);

test('the night screen text stays warm and dim by default', async ({ page }) => {
  await openNight(page);
  expect(await colour(page)).toBe('rgb(74, 58, 51)');
});

test('white makes the night screen text light grey', async ({ page }) => {
  await openNight(page, 'white');
  expect(await colour(page)).toBe('rgb(212, 212, 216)');
});

test('accent takes the theme accent colour', async ({ page }) => {
  await openNight(page, 'accent');
  const accent = await page.evaluate(() => {
    const probe = document.createElement('i');
    probe.style.color = 'var(--accent)';
    document.body.appendChild(probe);
    const c = getComputedStyle(probe).color;
    probe.remove();
    return c;
  });
  expect(await colour(page)).toBe(accent);
  expect(accent).not.toBe('rgb(74, 58, 51)');
});

test('an unknown value is the warm default', async ({ page }) => {
  await openNight(page, 'pink');
  expect(await colour(page)).toBe('rgb(74, 58, 51)');
});

test('a theme with its own clock colour (Terminal) still takes the chosen one', async ({ page }) => {
  await openNight(page, 'white');
  await page.evaluate(() => document.documentElement.setAttribute('data-theme', 'terminal'));
  expect(await page.locator('#nClock').evaluate((el) => getComputedStyle(el).color)).toBe('rgb(212, 212, 216)');
});

test('Settings › Night mode holds every option of the night screen, each once (#2212)', async ({ page }) => {
  await page.goto('/settings/#general');
  const card = page.locator('#nightCard');
  for (const key of ['nightWhenDark', 'nightWhenUnreachable', 'unreachableNightDelayMin', 'proximityWake']) {
    await expect(page.locator(`[data-bind="display.${key}"]`)).toHaveCount(1);
    await expect(card.locator(`[data-bind="display.${key}"]`)).toHaveCount(1);
  }
  await page.waitForFunction(() => typeof cfg === 'object' && cfg !== null);   // the settings are loaded
  // it works without the night hours, and is still kept under display
  await page.evaluate(() => { cfg.night.enabled = false; cfg.display.nightWhenDark = false; });
  await card.locator('[data-bind="display.nightWhenDark"]').check();
  expect(await page.evaluate(() => [cfg.display.nightWhenDark, cfg.night.enabled])).toEqual([true, false]);
});
