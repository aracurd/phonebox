// A Smart Stack is one card (#2201): the stack's own card is the only frame, the card inside draws none of its own
// (background, border, radius, shadow, blur) in any theme, and the indicator dots sit inside the stack's card without a
// pill of their own.
const { test, expect } = require('@playwright/test');

async function layout(page, display = {}, stackAppearance = undefined) {
  await page.setViewportSize({ width: 900, height: 520 });
  await page.goto('/panel/style.css');
  await page.evaluate(({ display, stackAppearance }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display,
      pages: [{ id: 'test', title: 'Test', enabled: true, widgets: [
        { id: 's', type: 'stack', x: 0, y: 0, w: 4, h: 3,
          ...(stackAppearance ? { appearance: stackAppearance } : {}),
          options: { interval: 0, widgets: [{ id: 'a', type: 'stat', options: { metric: 'cpu' } }, { id: 'b', type: 'clock' }] } },
      ] }] }));
  }, { display, stackAppearance });
  await page.goto('/panel/');
  await expect(page.locator('.w-stack .stack-item.active > .w')).toBeVisible();
}

const frames = (page) => page.evaluate(() => {
  const look = (el) => {
    const s = getComputedStyle(el);
    return { bg: s.backgroundColor, image: s.backgroundImage, border: s.borderTopWidth, shadow: s.boxShadow,
      blur: s.backdropFilter || s.webkitBackdropFilter || 'none', radius: s.borderTopLeftRadius };
  };
  const outer = document.querySelector('.w-stack');
  const inner = document.querySelector('.w-stack .stack-item.active > .w');
  const dots = document.querySelector('.w-stack .stack-dots');
  const o = outer.getBoundingClientRect(), d = dots.getBoundingClientRect();
  return { outer: look(outer), inner: look(inner), dots: look(dots),
    dotsInside: d.width > 0 && d.left >= o.left && d.right <= o.right && d.top >= o.top && d.bottom <= o.bottom };
});

for (const theme of ['dark', 'white', 'depth', 'neumorphism']) {
  test(`one frame and the dots inside the card (${theme})`, async ({ page }) => {
    await layout(page, { theme });
    const f = await frames(page);
    // the stack's card is a card: it has a face or an edge of its own
    expect(f.outer.bg !== 'rgba(0, 0, 0, 0)' || f.outer.border !== '0px' || f.outer.shadow !== 'none').toBe(true);
    // the card inside draws no frame of its own
    expect(f.inner).toMatchObject({ bg: 'rgba(0, 0, 0, 0)', image: 'none', border: '0px', shadow: 'none', blur: 'none', radius: '0px' });
    // the dots are part of the card: inside it, with no pill of their own
    expect(f.dotsInside).toBe(true);
    expect(f.dots).toMatchObject({ bg: 'rgba(0, 0, 0, 0)', blur: 'none', shadow: 'none' });
    await expect(page.locator('.w-stack .stack-dot')).toHaveCount(2);
  });
}

// a shadow chosen in Appearance, for every card or for the stack, is the stack's frame, not a second one inside it
for (const [name, display, own] of [['every card', { appearance: { shadow: true } }, undefined], ['the stack', {}, { shadow: true }],
  ['every card, neumorphism', { theme: 'neumorphism', appearance: { shadow: true } }, undefined]]) {
  test(`a shadow from Appearance stays on the stack's card (${name})`, async ({ page }) => {
    await layout(page, display, own);
    const f = await frames(page);
    expect(f.outer.shadow).not.toBe('none');
    expect(f.inner.shadow).toBe('none');
  });
}

test('the dots keep a halo of the background colour, so they read over a photo', async ({ page }) => {
  await layout(page);
  const { filter, bg } = await page.locator('.w-stack .stack-dots').evaluate((el) => {
    // the theme's background colour, resolved the way the filter resolves var(--bg)
    const probe = document.createElement('i');
    probe.style.color = 'var(--bg)';
    el.appendChild(probe);
    const bg = getComputedStyle(probe).color;
    probe.remove();
    return { filter: getComputedStyle(el).filter, bg };
  });
  expect(filter).toBe(`drop-shadow(${bg} 0px 0px 1px) drop-shadow(${bg} 0px 0px 2.5px)`);
});

test('a paused stack still says so: the dots get the amber outline', async ({ page }) => {
  await layout(page);
  await page.locator('.w-stack .stack-pause').click();
  const dots = page.locator('.w-stack .stack-dots');
  await expect(dots).toHaveClass(/\bpaused\b/);
  expect(await dots.evaluate((el) => getComputedStyle(el).borderTopColor)).toBe('rgba(245, 158, 11, 0.55)');
});

// Over a card that fills the stack edge to edge, a near-white or a near-black photo (agent-171's review): each control as
// it is painted (the inactive dot, the active dot, the pause icon, with their own colour and opacity) must stand out
// from the photo by at least 3:1, either itself or through one of the soft edges the dots row draws around it.
const solid = (c) => 'data:image/svg+xml,' + encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" width="40" height="40"><rect width="40" height="40" fill="${c}"/></svg>`);
const rgba = (css) => { const v = css.match(/[\d.]+/g).map(Number); return [v[0], v[1], v[2], v.length > 3 ? v[3] : 1]; };
const over = ([r, g, b, a], [R, G, B]) => [r * a + R * (1 - a), g * a + G * (1 - a), b * a + B * (1 - a)];
const luminance = (rgb) => {
  const [r, g, b] = rgb.map((v) => { const c = v / 255; return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4; });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};
const contrast = (a, b) => { const [x, y] = [luminance(a), luminance(b)].sort((m, n) => n - m); return (x + 0.05) / (y + 0.05); };

for (const theme of ['dark', 'white']) {
  for (const [name, photo] of [['near-white', [247, 247, 247]], ['near-black', [7, 7, 7]]]) {
    test(`over a full-bleed ${name} photo every control keeps a contrasting edge (${theme})`, async ({ page }) => {
      await page.setViewportSize({ width: 900, height: 520 });
      await page.goto('/panel/style.css');
      await page.evaluate((theme) => {
        localStorage.clear();
        localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display: { theme },
          pages: [{ id: 'test', title: 'Test', enabled: true, widgets: [{ id: 's', type: 'stack', x: 0, y: 0, w: 4, h: 3,
            options: { interval: 0, widgets: [{ id: 'p', type: 'photos', options: { interval: 3600 } }, { id: 'c', type: 'clock' }] } }] }] }));
      }, theme);
      await page.goto('/panel/');
      // the widget's own first photo on screen first, so its crossfade is done; then the same layers show the test picture
      const shown = page.locator('.w-stack .stack-item.active .pf-img.on');
      await expect(shown).toHaveCount(1);
      const src = solid(`rgb(${photo.join(',')})`);
      await page.evaluate((src) => document.querySelectorAll('.w-stack .stack-item.active .pf-img').forEach((img) => { img.src = src; }), src);
      await expect.poll(() => shown.evaluate((img, src) => img.src === src && img.complete && img.naturalWidth > 0
        && getComputedStyle(img).opacity === '1', src)).toBe(true);
      await expect(page.locator('.w-stack .stack-dots')).toBeVisible();

      const painted = await page.evaluate(() => {
        const dots = document.querySelector('.w-stack .stack-dots');
        const halos = [...getComputedStyle(dots).filter.matchAll(/drop-shadow\((rgba?\([^)]*\))/g)].map((m) => m[1]);
        const look = (el, prop) => ({ color: getComputedStyle(el)[prop], opacity: Number(getComputedStyle(el).opacity) });
        return { halos, controls: {
          inactive: look(dots.querySelector('.stack-dot:not(.active)'), 'backgroundColor'),
          active: look(dots.querySelector('.stack-dot.active'), 'backgroundColor'),
          pause: look(dots.querySelector('.stack-pause'), 'color'),
        } };
      });
      expect(painted.halos.length).toBeGreaterThan(0);
      for (const [control, { color, opacity }] of Object.entries(painted.controls)) {
        const [r, g, b, a] = rgba(color);
        const alpha = a * opacity; // what the control paints; a drop-shadow is only as opaque as the shape that casts it
        const own = contrast(over([r, g, b, alpha], photo), photo);
        const edge = Math.max(...painted.halos.map((halo) => {
          const [hr, hg, hb, ha] = rgba(halo);
          return contrast(over([hr, hg, hb, ha * alpha], photo), photo);
        }));
        expect(Math.max(own, edge), `${control} over the ${name} photo`).toBeGreaterThanOrEqual(3);
      }
    });
  }
}
