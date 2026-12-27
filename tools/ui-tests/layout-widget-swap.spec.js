const { test, expect } = require('@playwright/test');

const notes = [
  { id: 'left', type: 'note', x: 0, y: 0, w: 3, h: 2, options: { text: 'First note' } },
  { id: 'right', type: 'note', x: 3, y: 0, w: 3, h: 2, options: { text: 'Second note' } },
];
const widgets = (page) => page.locator('#canvas .wb');
const draft = (page) => page.evaluate(() => cfg.pages[0]);
const swapped = (a, b) => [{ ...a, x: b.x, y: b.y }, { ...b, x: a.x, y: a.y }];

async function openLayout(page, items, screen = 'phone', custom = false) {
  await page.setViewportSize({ width: 1280, height: 960 });
  await page.goto('/panel/style.css');
  await page.evaluate(({ items, screen, custom }) => {
    localStorage.setItem('pb-editor-screen', screen);
    localStorage.setItem('pb-demo-config', JSON.stringify({
      display: { language: 'en', tabletRows: screen === 'tablet' },
      shortcuts: [], pages: [{ id: 'layout', title: 'Layout', upright: custom, widgets: items }],
    }));
  }, { items, screen, custom });
  await page.goto('/settings/#pages');
  await expect(widgets(page)).toHaveCount(items.length);
}

async function point(tile, x = 0.5, y = 0.5) {
  const box = await tile.boundingBox();
  return [box.x + box.width * x, box.y + box.height * y];
}

async function grab(page) {
  const origin = await point(widgets(page).first());
  await page.mouse.move(...origin);
  await page.mouse.down();
  return origin;
}

test('dragging onto an equal-size widget previews then saves a swap with the original position', async ({ page }) => {
  const items = [notes[0], { ...notes[1], x: 6 }];
  await openLayout(page, items);
  await grab(page);
  const target = widgets(page).nth(1);
  await page.mouse.move(...await point(target, 0.8, 0.6), { steps: 12 });
  await expect(target).toHaveClass(/swap-target/);
  expect((await draft(page)).widgets).toMatchObject(items);
  await page.mouse.up();
  await expect(target).not.toHaveClass(/swap-target/);
  await expect(widgets(page).first()).toHaveClass(/sel/);
  expect((await draft(page)).widgets).toMatchObject(swapped(...items));

  await page.locator('#save').click();
  await expect(page.locator('#toast')).toHaveText(/^Saved/);
  await page.reload();
  await expect(widgets(page)).toHaveCount(2);
  expect((await draft(page)).widgets).toMatchObject(swapped(...items));
});

test('dragging away from a swap target still lets the widget move to empty space', async ({ page }) => {
  await openLayout(page, notes);
  await grab(page);
  const target = widgets(page).nth(1);
  const [x, y] = await point(target);
  await page.mouse.move(x, y);
  await expect(target).toHaveClass(/swap-target/);
  const canvas = await page.locator('#canvas').boundingBox();
  await page.mouse.move(x, y + canvas.height / 2);
  await expect(target).not.toHaveClass(/swap-target/);
  await page.mouse.up();
  expect((await draft(page)).widgets).toMatchObject([{ ...notes[0], x: 3, y: 3 }, notes[1]]);
});

test('a widget that shares neither the row nor the column, or a clipped one, cannot be a swap target', async ({ page }) => {
  for (const target of [{ ...notes[1], w: 4, h: 3 }, { ...notes[1], w: 4, y: 1 }, { ...notes[1], y: 5 }]) {
    await openLayout(page, [notes[0], target]);
    await grab(page);
    await page.mouse.move(...await point(widgets(page).nth(1)));
    await expect(page.locator('#canvas .swap-target')).toHaveCount(0);
    await page.mouse.up();
    expect((await draft(page)).widgets).toMatchObject([notes[0], target]);
  }
});

// #1485: two of different sizes in one row (same height) or one column (same width) change their order there
for (const [name, held, target, after] of [
  ['a row, the left one held', { x: 0, y: 0, w: 3, h: 2 }, { x: 3, y: 0, w: 5, h: 2 }, [{ x: 5, y: 0, w: 3 }, { x: 0, y: 0, w: 5 }]],
  ['a row, the right one held', { x: 4, y: 0, w: 2, h: 2 }, { x: 0, y: 0, w: 4, h: 2 }, [{ x: 0, y: 0, w: 2 }, { x: 2, y: 0, w: 4 }]],
  ['a row with a gap between them', { x: 0, y: 0, w: 2, h: 2 }, { x: 5, y: 0, w: 4, h: 2 }, [{ x: 7, y: 0, w: 2 }, { x: 0, y: 0, w: 4 }]],
  ['a column', { x: 0, y: 0, w: 3, h: 2 }, { x: 0, y: 2, w: 3, h: 3 }, [{ x: 0, y: 3, h: 2 }, { x: 0, y: 0, h: 3 }]],
]) test('widgets of different sizes change places in ' + name, async ({ page }) => {
  const items = [{ ...notes[0], ...held }, { ...notes[1], ...target }];
  await openLayout(page, items);
  await grab(page);
  await page.mouse.move(...await point(widgets(page).nth(1)), { steps: 8 });
  await expect(widgets(page).nth(1)).toHaveClass(/swap-target/);
  expect((await draft(page)).widgets).toMatchObject(items);
  await page.mouse.up();
  expect((await draft(page)).widgets).toMatchObject(after);
});

test('two that lie on each other in an imported page do not swap', async ({ page }) => {
  const items = [{ ...notes[0], x: 0, w: 4 }, { ...notes[1], x: 2, w: 3 }];
  await openLayout(page, items);
  await page.mouse.move(...await point(widgets(page).first(), 0.2));
  await page.mouse.down();
  await page.mouse.move(...await point(widgets(page).nth(1), 0.8), { steps: 8 });
  await expect(page.locator('#canvas .swap-target')).toHaveCount(0);
  await page.mouse.up();
  expect((await draft(page)).widgets[1]).toMatchObject(items[1]);
});

test('no swap when a third widget between the two would be in the way', async ({ page }) => {
  const items = [{ ...notes[0], w: 2 }, { ...notes[1], x: 5, w: 4 }, { ...notes[0], id: 'mid', x: 2, w: 3 }];
  await openLayout(page, items);
  await grab(page);
  await page.mouse.move(...await point(widgets(page).nth(1)), { steps: 8 });
  await expect(page.locator('#canvas .swap-target')).toHaveCount(0);
  await page.mouse.up();
  expect((await draft(page)).widgets).toMatchObject(items);
});

test('cancelling a swap clears the highlight and leaves both widgets in place', async ({ page }) => {
  await openLayout(page, notes);
  await page.evaluate(() => document.addEventListener('pointerdown', (event) => {
    window.testPointerId = event.pointerId;
  }, { once: true }));
  await grab(page);
  await page.mouse.move(...await point(widgets(page).nth(1)));
  await expect(widgets(page).nth(1)).toHaveClass(/swap-target/);
  await page.locator('#canvas').evaluate((canvas) => canvas.dispatchEvent(
    new PointerEvent('pointercancel', { bubbles: true, pointerId: window.testPointerId })));
  await page.mouse.up();
  await expect(page.locator('#canvas .swap-target')).toHaveCount(0);
  await expect(page.locator('#save')).toBeDisabled();
  expect((await draft(page)).widgets).toMatchObject(notes);
});

test('swapping in the automatic upright layout saves a new upright layout', async ({ page }) => {
  await openLayout(page, notes, 'upright');
  const [x, y] = await grab(page);
  await page.mouse.move(x + 30, y); // the drag now shows the planned upright grid
  await page.mouse.move(...await point(widgets(page).nth(1)));
  await expect(widgets(page).nth(1)).toHaveClass(/swap-target/);
  expect((await draft(page)).upright).not.toBe(true);
  await page.mouse.up();
  await expect(page.locator('#canvas')).not.toHaveClass(/\bauto\b/);
  const saved = await draft(page);
  expect(saved.upright).toBe(true);
  expect(saved.widgets).toMatchObject(notes);
  expect(saved.widgets.map((widget) => widget.upright)).toEqual([
    { x: 3, y: 0, w: 3, h: 2 }, { x: 0, y: 0, w: 3, h: 2 },
  ]);
});

test('swapping on a custom upright grid uses the upright sizes and keeps the landscape coordinates', async ({ page }) => {
  const items = [
    { ...notes[0], w: 4, upright: { x: 0, y: 0, w: 3, h: 2 } },
    { ...notes[1], x: 4, upright: { x: 3, y: 0, w: 3, h: 2 } },
  ];
  await openLayout(page, items, 'upright', true);
  await grab(page);
  await page.mouse.move(...await point(widgets(page).nth(1)));
  await expect(widgets(page).nth(1)).toHaveClass(/swap-target/);
  await page.mouse.up();
  expect((await draft(page)).widgets).toMatchObject([
    { ...items[0], upright: items[1].upright }, { ...items[1], upright: items[0].upright },
  ]);
});

test('the tablet editor can swap widgets on the extra rows', async ({ page }) => {
  const items = [notes[0], { ...notes[1], y: 7 }];
  await openLayout(page, items, 'tablet');
  await grab(page);
  await page.mouse.move(...await point(widgets(page).nth(1)));
  await expect(widgets(page).nth(1)).toHaveClass(/swap-target/);
  await page.mouse.up();
  expect((await draft(page)).widgets).toMatchObject(swapped(...items));
});
