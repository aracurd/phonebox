// Settings › Phone connection › "Reconnect the phone when the computer starts" (#1825): off until it is turned on, saved as
// usb.reconnect, and shown in the page's language.
const { test, expect } = require('@playwright/test');

async function open(page, language = 'en') {
  await page.goto('/panel/style.css');
  await page.evaluate((language) => localStorage.setItem('pb-demo-config',
    JSON.stringify({ display: { language, theme: 'default' }, usb: { reconnect: false }, pages: [] })), language);
  await page.goto('/settings/#s/system/conn');
  await expect(page.locator('#usbReconnectLabel')).toBeVisible();
}

const box = (page) => page.getByRole('checkbox', { name: 'Reconnect the phone when the computer starts' });
const saved = (page) => page.evaluate(() => JSON.parse(localStorage.getItem('pb-demo-config')).usb);

test('it is off until it is turned on, and is saved', async ({ page }) => {
  await open(page);
  await expect(box(page)).not.toBeChecked();
  await page.locator('label.switch', { has: box(page) }).click();
  await expect(box(page)).toBeChecked();
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  expect(await saved(page)).toEqual({ reconnect: true });

  await page.reload();
  await expect(box(page)).toBeChecked();
  await page.locator('label.switch', { has: box(page) }).click();
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  expect(await saved(page)).toEqual({ reconnect: false });
});

test('the switch and its explanation follow the page language', async ({ page }) => {
  await open(page, 'fr');
  await expect(page.locator('#usbReconnectLabel')).toHaveText("Reconnecter le téléphone au démarrage de l'ordinateur");
  await expect(page.locator('[data-i18n="s.conn.usbReconnectHint"]')).toContainText('chargeur mural');
});

test('the explanation says it was tried on one phone only', async ({ page }) => {
  await open(page);
  await expect(page.locator('[data-i18n="s.conn.usbReconnectHint"]')).toContainText('Tried on one phone so far (Pixel 6).');
});
