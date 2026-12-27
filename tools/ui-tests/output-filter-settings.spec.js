// Settings › Control Deck › Audio outputs shown in PhoneBox (#2091): controls.hiddenOutputs leaves outputs out of the audio
// widgets' lists; the default output, an application's output and a device picked on a widget keep working.
const { test, expect } = require('@playwright/test');

const seed = (page, controls, widgets = []) => page.evaluate(({ controls, widgets }) => localStorage.setItem('pb-demo-config', JSON.stringify({
  night: { enabled: false }, shortcuts: [], rules: [], display: { idleReturnSec: 0 },
  controls: { actions: [], profiles: [], ...controls }, pages: [{ id: 'p', title: 'P', widgets }],
})), { controls, widgets });
const saved = (page) => page.evaluate(() => JSON.parse(localStorage.getItem('pb-demo-config')).controls.hiddenOutputs);

test('an output is hidden and shown again in Settings, also one that is not connected', async ({ page }) => {
  await page.goto('/panel/style.css');
  await seed(page, { hiddenOutputs: ['unplugged', 'unplugged'] });
  await page.goto('/settings/#general');
  const list = page.locator('#cdOutputs');
  const headphones = list.getByRole('checkbox', { name: 'Headphones' });
  await expect(list.getByRole('checkbox', { name: 'Desk speakers' })).toBeChecked();
  await expect(headphones).toBeChecked();
  await expect(list.getByRole('checkbox', { name: /unplugged/ })).toHaveCount(1); // listed once
  await expect(list.getByRole('checkbox', { name: /unplugged/ })).not.toBeChecked();
  await headphones.uncheck();
  await list.getByRole('checkbox', { name: /unplugged/ }).check();
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  expect(await saved(page)).toEqual(['headphones']);
  await expect(headphones).not.toBeChecked();
  // the capture picker still offers it
  await expect(page.locator('#controlSettings select option', { hasText: 'Headphones' }).first()).toBeAttached();
  await headphones.check();
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  expect(await saved(page)).toEqual([]);
});

test('outputs that cannot be read say so once, however often Refresh is pressed', async ({ page }) => {
  await page.goto('/panel/style.css');
  await seed(page, { hiddenOutputs: ['headphones'] });
  await page.addInitScript(() => { window.__demoPulse = 'down'; window.__demoOs = 'linux'; });
  await page.goto('/settings/#general');
  const field = page.locator('#cdOutputs').locator('..');
  await expect(field.getByRole('status')).toHaveCount(1);
  await expect(field.getByRole('status')).toBeVisible();
  await field.getByRole('button').click();
  await field.getByRole('button').click();
  await expect(field.getByRole('status')).toHaveCount(1);
  await expect(field.getByRole('checkbox', { name: 'headphones' })).not.toBeChecked(); // can still be shown again
});

test('the widgets leave a hidden output out of their lists, and the default output keeps working', async ({ page }) => {
  await page.goto('/panel/style.css');
  const w = (id, type, x, y, options = {}) => ({ id, type, x, y, w: 6, h: 3, options });
  await seed(page, { hiddenOutputs: ['speaker'] }, [w('list', 'audio-outputs', 0, 0), w('levels', 'device-volume', 6, 0),
    w('picked', 'device-volume', 0, 3, { device: 'speaker' }), w('follow', 'device-volume', 6, 3, { device: 'default' })]);
  await page.goto('/panel/');
  const card = (id) => page.locator(`[data-wid="${id}"]`).first();
  await expect(card('list')).toContainText('Headphones', { timeout: 20_000 });
  await expect(card('list')).not.toContainText('Desk speakers');
  await expect(card('levels')).toContainText('Headphones');
  await expect(card('levels')).not.toContainText('Desk speakers');
  await expect(card('picked')).toContainText('Desk speakers');
  await expect(card('follow')).toContainText('Desk speakers');
});

test('the Control Deck card has its translated name as the heading', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ shortcuts: [], display: { language: 'zh-Hant' }, pages: [{ id: 'p', title: 'P', widgets: [] }] }));
  });
  await page.goto('/settings/#general');
  await expect(page.locator('#controlSettings h3').first()).toHaveText('控制面板');
});
