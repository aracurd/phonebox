// Settings › Calendars: Config.cs keeps only the first 20 calendars on save, so adding a 21st calendar (as an ICS row
// or from this Mac's Calendar app picker) stops at 20 with an error toast and leaves the picker button in place.
const { test, expect } = require('@playwright/test');

const TWENTY_CALENDARS = Array.from({ length: 20 }, (_, i) => ({
  name: `Calendar ${i + 1}`,
  url: `https://example.com/${i + 1}.ics`,
  color: '#60a5fa',
}));

// the macOS web demo, whose agent lists two made-up calendars of this Mac (Work and Family)
async function openCalendars(page, calendars) {
  await page.setViewportSize({ width: 1280, height: 900 });
  await page.addInitScript(() => { window.__demoOs = 'macos'; });
  await page.goto('/panel/style.css');
  await page.evaluate((calendars) => {
    localStorage.setItem('pb-demo-config', JSON.stringify({ display: { language: 'en' }, pages: [], calendars }));
  }, calendars);
  await page.goto('/settings/#s/data/calendars');
  await expect(page.locator('.cal-row')).toHaveCount(calendars.length);
}

async function expectLimitToast(page) {
  await expect(page.locator('#toast')).toHaveClass(/\bon\b/);
  await expect(page.locator('#toast')).toHaveClass(/\berr\b/);
  await expect(page.locator('#toast')).toHaveText('Up to 20 calendars: remove one to add another.');
}

test('Add a calendar stops at 20 rows and shows the limit toast', async ({ page }) => {
  await openCalendars(page, TWENTY_CALENDARS);
  await page.locator('#calAdd').click();
  await expect(page.locator('.cal-row')).toHaveCount(20);
  await expectLimitToast(page);
});

test('the Mac calendar picker adds below 20 and stops at 20, leaving the button in place', async ({ page }) => {
  await openCalendars(page, TWENTY_CALENDARS.slice(0, 19));
  await page.locator('#calAddMac').click();
  await page.locator('#calMacPick button', { hasText: 'Work' }).click();
  await expect(page.locator('.cal-row')).toHaveCount(20);
  const family = page.locator('#calMacPick button', { hasText: 'Family' });
  await family.click();
  await expect(page.locator('.cal-row')).toHaveCount(20);
  await expectLimitToast(page);
  await expect(family).toBeVisible();
});
