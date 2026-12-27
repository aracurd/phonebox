// A Now playing card in a Smart Stack that shows only while something plays (#1491), and stays a minute after it stops.
const { test, expect } = require('@playwright/test');

async function layout(page, media, stack = {}) {
  await page.clock.install();
  await page.goto('/panel/style.css');
  await page.evaluate(({ media, stack }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display: { language: 'en' }, pages: [{ id: 'test', title: 'Test', enabled: true,
      widgets: [{ id: 's', type: 'stack', x: 0, y: 0, w: 6, h: 4, options: { interval: 0, ...stack,
        widgets: [{ id: 'cpu', type: 'stat', options: { metric: 'cpu' } }, { id: 'm', type: 'media', options: { source: 'pc' }, ...media }, { id: 'c', type: 'clock' }] } }] }] }));
  }, { media, stack });
  await page.goto('/panel/');
  await expect(page.locator('.w-stack')).toBeVisible();
}
// The demo's player keeps reporting its song, so its play state is changed there, through the panel's own API call.
const press = (page, action) => page.evaluate(async (action) => {
  const m = await import('/panel/main.js');
  const res = await m.api('/media/' + action, 'POST');
  if (res && 'media' in res) m.setMediaState(res.media);
  m.emit('media');
}, action);
const active = (page) => page.locator('.stack-item.active');

test('the card comes to the front while something plays and leaves a minute after a pause', async ({ page }) => {
  await layout(page, { attentionOnly: true });
  await expect(active(page).locator('.w-media')).toHaveCount(1); // the demo's song plays
  await press(page, 'pause');
  await page.clock.runFor(30_000);
  await expect(active(page).locator('.w-media')).toHaveCount(1); // the play button stays within reach
  await press(page, 'play');
  await page.clock.runFor(40_000);
  await expect(active(page).locator('.w-media')).toHaveCount(1); // the first pause doesn't count any more
  await press(page, 'pause');
  await page.clock.runFor(62_000);
  await expect(active(page).locator('.w-media')).toHaveCount(0);
  await expect(page.locator('.stack-dot:not([hidden])')).toHaveCount(2);
  await press(page, 'play');
  await expect(active(page).locator('.w-media')).toHaveCount(1);
});

test('without the choice a playing card neither comes to the front nor stops the rotation', async ({ page }) => {
  await layout(page, {}, { interval: 3 });
  await expect(active(page).locator('.w-stat')).toHaveCount(1);
  await page.clock.runFor(4_000);
  await expect(active(page).locator('.w-media')).toHaveCount(1);
  await page.clock.runFor(4_000);
  await expect(active(page).locator('.w-clock')).toHaveCount(1);
});

test('Settings offers the choice on a Now playing card and saves it', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ display: { language: 'en' }, pages: [{ id: 'p', title: 'P', widgets: [{ id: 's', type: 'stack', x: 0, y: 0, w: 6, h: 4,
      options: { widgets: [{ id: 'm', type: 'media', options: {} }, { id: 'c', type: 'clock', options: {} }] } }] }] }));
  });
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg?.pages?.length);
  await page.evaluate(() => { selPage = 0; selWidget = 0; activeStackSubIdx = 0; renderInspector(); });
  await page.getByText('Only while something plays').click();
  await expect.poll(() => page.evaluate(() => cfg.pages[0].widgets[0].options.widgets[0].attentionOnly)).toBe(true);
});
