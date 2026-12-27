// Now playing's Button size option (#1826): bigger buttons where the card has the room, never cut off, or none.
const { test, expect } = require('@playwright/test');

async function open(page, options, [w, h] = [12, 6], viewport = { width: 900, height: 420 }) {
  await page.setViewportSize(viewport);
  await page.goto('/panel/style.css');
  await page.evaluate(([options, w, h]) => localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], display: { idleReturnSec: 0 },
    pages: [{ id: 'home', title: 'Home', enabled: true, widgets: [{ id: 'media', type: 'media', x: 0, y: 0, w, h, options }] }] })), [options, w, h]);
  await page.goto('/panel/');
  await expect(page.locator('.w-media .m-controls')).toBeVisible();
}
const width = async (page, name) => (await page.locator(`.w-media [data-media="${name}"]`).boundingBox()).width;

test('normal is as before, large and extra large grow', async ({ page }) => {
  const sizes = [];
  for (const buttonSize of [undefined, 'normal', 'large', 'xlarge']) { await open(page, { buttonSize }); sizes.push([await width(page, 'prev'), await width(page, 'playpause')]); }
  expect(sizes[0]).toEqual([52, 62]);
  expect(sizes[1]).toEqual(sizes[0]);
  expect(sizes[2]).toEqual([60, 74]);
  expect(sizes[3]).toEqual([78, 98]);
});

test('in small cards the big buttons stay inside and are never smaller than the normal ones', async ({ page }) => {
  for (const [size, viewport] of [[[4, 2], { width: 900, height: 420 }], [[4, 2], { width: 640, height: 360 }], [[12, 2], { width: 360, height: 640 }], [[4, 6], { width: 800, height: 360 }]]) {
    for (const buttonSize of ['large', 'xlarge']) {
      await open(page, { buttonSize, skipButtons: true }, size, viewport);
      const card = await page.locator('.w-media').boundingBox();
      for (const skip of await page.locator('.w-media .m-skip:visible').all()) {
        const box = await skip.boundingBox();
        expect([box.x >= card.x, box.x + box.width <= card.x + card.width], `${buttonSize} skip ${JSON.stringify([size, viewport])}`).toEqual([true, true]);
      }
      for (const name of ['prev', 'playpause', 'next']) {
        const box = await page.locator(`.w-media [data-media="${name}"]`).boundingBox();
        expect(box.width).toBeGreaterThanOrEqual(44);
        expect([box.x >= card.x, box.x + box.width <= card.x + card.width, box.y + box.height <= card.y + card.height + 1], `${buttonSize} ${name} ${JSON.stringify([size, viewport])}`).toEqual([true, true, true]);
      }
    }
  }
});

test('no buttons leaves the volume', async ({ page }) => {
  await open(page, { buttonSize: 'none' });
  for (const name of ['prev', 'playpause', 'next']) await expect(page.locator(`.w-media [data-media="${name}"]`)).toBeHidden();
  await expect(page.locator('.w-media .volr')).toBeVisible();
});
