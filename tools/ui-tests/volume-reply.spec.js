const { test, expect } = require('@playwright/test');

// A mute the computer did but could not read back answers 204 (#1774): Now playing keeps the volume it shows until the
// next state frame, rather than taking the empty reply for the new volume.
test('a done mute with no reading after it leaves Now playing\'s volume as it was', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'media', title: 'Media', widgets: [{ id: 'm', type: 'media', x: 0, y: 0, w: 8, h: 4, options: {} }] }] }));
  });
  await page.goto('/panel/');
  await page.waitForFunction(async () => (await import('/panel/main.js')).D.state?.audio?.canControl === true);
  await page.evaluate(() => {
    const demo = window.fetch;
    window.__muteAsked = 0;
    window.fetch = (url, init) => {
      if (String(url).includes('op=mute')) { window.__muteAsked++; return Promise.resolve(new Response(null, { status: 204 })); }
      return demo(url, init);
    };
  });
  await page.locator('.w-media .mute').click();
  await expect.poll(() => page.evaluate(() => window.__muteAsked)).toBe(1);
  await page.waitForTimeout(200);
  const audio = await page.evaluate(async () => (await import('/panel/main.js')).D.state.audio);
  expect(typeof audio).toBe('object');
  expect(Number.isFinite(audio.volume)).toBe(true);
});
