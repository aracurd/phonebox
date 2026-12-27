const { test, expect } = require('@playwright/test');

// A widget folder's styles (widgets/<folder>/widget.css) load after style.css, where they used to be in the middle of it
// (#2261). They must win and lose against the same rules as before: each theme is drawn once as shipped and once with the
// rules put back where they were, and every computed style has to match.
const THEMES = ['default', 'amoled', 'midnight', 'warm', 'graphite', 'white', 'instrument', 'terminal', 'neumorphism', 'depth', 'umber', 'slate', 'paper'];
const NEXT_RULE = '/* dictation: a big microphone button'; // what followed the Numpad's rules in style.css

async function styles(page, theme) {
  await page.goto('/panel/');
  await page.evaluate((theme) => {
    localStorage.clear();
    const numpad = (id, x, options) => ({ id, type: 'numpad', x, y: 0, w: 4, h: 5, options });
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { idleReturnSec: 0, theme },
      pages: [{ id: 'p', title: 'P', enabled: true, widgets: [numpad('on', 0, { control: true }), numpad('off', 4, {})] }] }));
  }, theme);
  await page.reload();
  await expect(page.locator('.w.np')).toHaveCount(2);
  await expect(page.locator(`body[data-theme="${theme}"], body[data-palette="${theme}"]`)).toHaveCount(1); // a quiet theme is a palette of another
  await page.addStyleTag({ content: '*, *::before, *::after { transition: none !important; animation: none !important; }' });
  const read = () => page.evaluate(() => [...document.querySelectorAll('.w.np, .w.np *')].flatMap((el) => [null, '::before', '::after'].map((pseudo) => {
    const s = getComputedStyle(el, pseudo);
    return `${el.className}${pseudo || ''} ` + [...s].map((p) => `${p}:${s.getPropertyValue(p)}`).join(';');
  })));
  const rest = await read();
  await page.locator('.np-key[data-key="7"]').first().hover();
  await page.mouse.down();
  const pressed = await read();
  await page.mouse.up();
  return { rest, pressed };
}

for (const theme of THEMES) test(`the numpad looks the same as with its rules inside style.css: ${theme}`, async ({ page }) => {
  const shipped = await styles(page, theme);
  expect(shipped.pressed).not.toEqual(shipped.rest);

  const moved = await (await page.request.get('/panel/widgets/numpad/widget.css')).text();
  expect(moved).toContain('.np-key');
  let putBack = 0;
  await page.route('**/widgets/numpad/widget.css', (route) => route.fulfill({ contentType: 'text/css', body: '' }));
  await page.route('**/panel/style.css', async (route) => {
    const response = await route.fetch(), css = await response.text();
    expect(css.split(NEXT_RULE)).toHaveLength(2);
    putBack++;
    await route.fulfill({ response, body: css.replace(NEXT_RULE, () => moved + NEXT_RULE) });
  });
  expect(await styles(page, theme)).toEqual(shipped);
  expect(putBack).toBeGreaterThan(0);
});

test('the page overview shows the icon a widget brings itself', async ({ page }) => {
  await page.goto('/panel/');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { idleReturnSec: 0 },
      pages: [{ id: 'p', title: 'P', enabled: true, widgets: [{ id: 'n', type: 'numpad', x: 0, y: 0, w: 4, h: 5, options: {} }] }] }));
  });
  await page.reload();
  await expect(page.locator('.w.np')).toBeVisible();
  await page.evaluate(() => window.openOverview());
  const icon = page.locator('.ov-map span').first();
  await expect(icon).toBeVisible();
  await expect(icon).not.toHaveText('◻');
  expect(await icon.evaluate((el) => el.innerHTML)).toBe(await page.evaluate(async () => {
    const { h, emo } = await import('/panel/main.js');
    return h('span', null, emo('🔢')).innerHTML;
  }));
});
