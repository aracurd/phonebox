const { test, expect } = require('@playwright/test');

test('an imported page keeps only the spelling of a name that Settings checks', async ({ page }) => {
  await page.goto('/settings/#pages');
  await expect(page.locator('#ver')).toHaveText(/^v\d/);
  await page.waitForFunction(() => cfg?.pages?.length);
  const asks = [];
  page.on('dialog', (d) => { asks.push(d.message()); return d.dismiss(); });
  const place = { x: 0, y: 0, w: 3, h: 2 }, code = { command: 'echo hi' };
  const file = { phonebox: 'pages', version: 1, pages: [{ title: 'Shared', Widgets: [{ type: 'command', ...place, options: code }],
    widgets: [{ type: 'clock', Type: 'command', ...place, options: { title: 'mine' }, OPTIONS: code, 'option\u017f': code }] }] };
  const chooser = page.waitForEvent('filechooser');
  await page.evaluate(() => { importPages(); });
  await (await chooser).setFiles({ name: 'p.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(file)) });
  await expect.poll(() => asks.length).toBe(1); // only whether to add or replace: nothing in the file runs code
  const added = await page.evaluate(() => cfg.pages.at(-1));
  expect(JSON.stringify(added)).not.toContain('echo hi');
  expect(added.widgets).toHaveLength(1);
  expect(added.widgets[0]).toMatchObject({ type: 'clock', options: { title: 'mine' } });
  expect(Object.keys(added)).not.toContain('Widgets');
});
