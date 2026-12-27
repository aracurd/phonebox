// E-ink's High contrast choice (#2273): black outlines, no tints, stronger tracks and chart lines, and an approval card
// that reads without colour. It must change nothing unless E-ink screen, High contrast and the White theme are all on.
const { test, expect } = require('@playwright/test');

const BLACK = 'rgb(0, 0, 0)', WHITE = 'rgb(255, 255, 255)';
const PAGES = [{ id: 'one', title: 'One', widgets: [
  { id: 'cpu', type: 'chart', x: 0, y: 0, w: 4, h: 3, options: { metric: 'cpu' } },
  { id: 'gauge', type: 'gauge', x: 4, y: 0, w: 4, h: 3, options: { metric: 'gpu' } },
  { id: 'media', type: 'media', x: 8, y: 0, w: 4, h: 6 },
  { id: 'keys', type: 'shortcuts', x: 0, y: 3, w: 8, h: 3, options: { ids: ['a', 'b'] } },
] }, { id: 'two', title: 'Two', widgets: [{ id: 'clock', type: 'clock', x: 0, y: 0, w: 6, h: 3 }] }];
const SHORTCUTS = [{ id: 'a', label: 'Editor', icon: '🧰', color: '#2dd4bf' }, { id: 'b', label: 'Terminal', icon: '⌨️', color: '#f59e0b' }];

async function show(page, display) {
  await page.goto('/panel/style.css');
  await page.evaluate((config) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify(config));
  }, { night: { enabled: false }, shortcuts: SHORTCUTS, display: { idleReturnSec: 0, ...display }, pages: PAGES });
  await page.goto('/panel/');
  await expect(page.locator('.key')).toHaveCount(2);
}

/** What the look is made of: the computed styles it changes, read off the panel and an approval card. */
async function look(page) {
  await page.evaluate(() => window.PhoneBoxDemo.ask({ source: 'Claude Code', tool: 'Bash', detail: 'rm -rf build', highRisk: true }));
  await expect(page.locator('#apRisk')).toBeVisible();
  return page.evaluate(() => {
    const read = (selector, props, pseudo) => {
      const cs = getComputedStyle(document.querySelector(selector), pseudo);
      return Object.fromEntries(props.map((p) => [p, cs[p]]));
    };
    const box = ['backgroundColor', 'backgroundImage', 'borderTopColor', 'borderTopWidth', 'borderTopStyle', 'color'];
    return {
      card: read('[data-wid="cpu"]', box),
      key: read('.key', box),
      track: read('.w-media .bar', ['backgroundColor', 'outlineStyle'], '::before'),
      played: read('.w-media .fill', ['backgroundColor']),
      dial: read('.g-dial .bg', ['stroke', 'strokeWidth']),
      dot: read('#dots i:not(.on)', ['backgroundColor', 'borderTopWidth']),
      approval: read('.ap-card', box),
      allow: read('#apAllow', box), allowSign: read('#apAllow', ['content'], '::before'),
      deny: read('#apDeny', box), denySign: read('#apDeny', ['content'], '::before'),
      risk: read('#apRisk', box), riskSign: read('#apRisk', ['content'], '::before'),
    };
  });
}

test('high contrast draws black outlines without tints, and an approval card that reads without colour', async ({ page }) => {
  await show(page, { theme: 'white', eInk: true, eInkContrast: true });
  await expect(page.locator('body')).toHaveClass(/\be-ink-contrast\b/);
  const s = await look(page);
  for (const part of [s.card, s.key, s.approval]) {
    expect(part).toMatchObject({ backgroundColor: WHITE, backgroundImage: 'none', borderTopColor: BLACK, borderTopStyle: 'solid' });
    expect(parseFloat(part.borderTopWidth)).toBeGreaterThanOrEqual(2);
  }
  expect(s.track).toEqual({ backgroundColor: WHITE, outlineStyle: 'solid' });
  expect(s.played.backgroundColor).toBe('rgb(208, 0, 0)');
  expect(s.dial.stroke).toBe(BLACK);
  expect(s.dot.backgroundColor).toBe(WHITE);
  // Allow is solid and Deny outlined, and the two and the risk each carry their own sign
  expect(s.allow).toMatchObject({ backgroundColor: BLACK, color: WHITE });
  expect(s.deny).toMatchObject({ backgroundColor: WHITE, color: BLACK, borderTopColor: BLACK });
  expect(s.risk.color).toBe(WHITE);
  expect(s.allowSign.content).toContain('\u2713');
  expect(s.denySign.content).toContain('\u2715');
  expect(s.riskSign.content).toContain('\u26A0');
});

test('a pressed key is inverted', async ({ page }) => {
  await show(page, { theme: 'white', eInk: true, eInkContrast: true });
  const key = page.locator('.key').first();
  const box = await key.boundingBox();
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await expect(key).toHaveCSS('background-color', BLACK);
  await expect(key.locator('.k-label')).toHaveCSS('color', WHITE);
  await page.mouse.up();
});

test('charts draw a thick line and no pale fill', async ({ page }) => {
  const drawn = async (eInkContrast) => {
    await show(page, { theme: 'white', eInk: true, eInkContrast });
    return page.evaluate(async () => {
      const { chart } = await import('/panel/main.js');
      const canvas = document.createElement('canvas');
      canvas.style.cssText = 'position:fixed;top:0;left:0;width:200px;height:100px';
      document.querySelector('.page').append(canvas);
      const g = canvas.getContext('2d'), calls = { fills: 0, width: 0 };
      const fill = g.fill.bind(g), stroke = g.stroke.bind(g);
      g.fill = () => { calls.fills++; fill(); };
      g.stroke = () => { calls.width = g.lineWidth / (window.devicePixelRatio || 1); stroke(); };
      chart(canvas, [{ data: [10, 60, 30], color: '#0047c2', max: 100 }]);
      canvas.remove();
      return calls;
    });
  };
  expect(await drawn(true)).toEqual({ fills: 0, width: 3 });
  const plain = await drawn(false);
  expect(plain.fills).toBe(1);
  expect(plain.width).toBeCloseTo(1.6);
});

// the same panel with and without the choice: only E-ink screen with the White theme may differ
for (const [name, display] of Object.entries({
  'E-ink screen off': { theme: 'white', eInk: false },
  'the Paper theme': { theme: 'paper', eInk: true },
  'a dark theme': { theme: 'graphite', eInk: true },
})) {
  test(`high contrast changes nothing with ${name}`, async ({ page }) => {
    await show(page, display);
    const before = await look(page);
    await show(page, { ...display, eInkContrast: true });
    await expect(page.locator('body')).not.toHaveClass(/\be-ink-contrast\b/);
    expect(await look(page)).toEqual(before);
  });
}

test('E-ink screen alone keeps the White theme as it is', async ({ page }) => {
  await show(page, { theme: 'white', eInk: true });
  await expect(page.locator('body')).not.toHaveClass(/\be-ink-contrast\b/);
  const s = await look(page);
  expect(s.card.borderTopColor).toBe('rgb(153, 153, 153)');
  expect(s.allowSign.content).toBe('none');
});

test('settings: High contrast waits for E-ink screen and is saved', async ({ page }) => {
  await page.goto('/settings/');
  const eInk = page.locator('[data-bind="display.eInk"]'), contrast = page.locator('#eInkContrast');
  await expect(contrast).toBeDisabled();
  await eInk.evaluate((el) => el.click());
  await expect(contrast).toBeEnabled();
  await contrast.evaluate((el) => el.click());
  expect(await page.evaluate(() => cfg.display.eInkContrast)).toBe(true);
  await eInk.evaluate((el) => el.click());
  await expect(contrast).toBeDisabled();
  await expect(contrast).toBeChecked(); // the choice is kept for when E-ink screen comes back
});
