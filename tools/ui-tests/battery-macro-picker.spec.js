// Battery care pickers follow edits to a macro's steps at once (#2289 follow-up): a key that starts reaching the
// computer's Lock key must leave the pickers without a reload.
const { test, expect } = require('@playwright/test');
const CONFIG = {
  display: { language: 'en', theme: 'default' }, pages: [], night: { enabled: false },
  shortcuts: [{ id: 'usb', label: 'USB', cmd: 'uhubctl', args: '-a on' }, { id: 'macro', label: 'Macro', cmd: 'builtin:macro', steps: ['wait:1'] },
    { id: 'lock', label: 'Lock', cmd: 'builtin:lock' },
    { id: 'hub', label: 'Hub', cmd: 'uhubctl', steps: ['shortcut:lock'] },
    { id: 'bom', label: 'Bom', cmd: 'builtin:macro', steps: ['\uFEFFshortcut:lock'] }], // .NET Trim keeps U+FEFF: the executor never sees this as a shortcut step
  charge: { enabled: true, min: 50, max: 80, method: 'shortcuts', onShortcut: 'usb', offShortcut: 'usb' },
};
test('a macro that starts reaching the Lock key leaves the battery care pickers at once', async ({ page }) => {
  await page.addInitScript((c) => { if (!localStorage.getItem('pb-demo-config')) localStorage.setItem('pb-demo-config', c); }, JSON.stringify(CONFIG));
  await page.goto('/settings/#shortcuts');
  const picker = page.locator('#chargeOffSel option', { hasText: 'Macro' });
  await expect(picker).toHaveCount(1); // a macro of harmless steps can switch the power
  await expect(page.locator('#chargeOffSel option', { hasText: 'Hub' })).toHaveCount(1); // a program keeps its unused steps out of the check
  await expect(page.locator('#chargeOffSel option', { hasText: 'Bom' })).toHaveCount(1); // and a step with a byte order mark is not a shortcut step
  await page.locator('#deck .key:not(.add)').filter({ hasText: 'Macro' }).click();
  const steps = page.getByPlaceholder(/keys:ctrl\+c/);
  await steps.fill('wait:1\nshortcut:lock');
  await expect(picker).toHaveCount(0); // and one that reaches the Lock key cannot, without a reload
  await steps.fill('wait:1');
  await expect(picker).toHaveCount(1);
  // typing a command that acts on the computer takes its key out of the pickers as well
  await page.locator('#deck .key:not(.add)').filter({ hasText: 'Hub' }).click();
  await page.locator('#keyCmd').fill('builtin:lock');
  await expect(page.locator('#chargeOffSel option', { hasText: 'Hub' })).toHaveCount(0);
  await page.locator('#keyCmd').fill('uhubctl');
  await expect(page.locator('#chargeOffSel option', { hasText: 'Hub' })).toHaveCount(1);
});
