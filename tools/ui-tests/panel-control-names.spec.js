// Every button, slider and field of the panel's widgets has a name a screen reader can say, and one that isn't only a sign.
const { test, expect } = require('@playwright/test');
const catalog = require('../../agent/PhoneBox.Agent/widgets.json');

const widgets = Array.isArray(catalog) ? catalog : catalog.widgets;
const PARTS = 4;
const SIGNS = ['numpad-w']; // its keys are the signs themselves

async function open(page, list, language = 'en') {
  await page.goto('/panel/style.css');
  await page.evaluate((cfg) => localStorage.setItem('pb-demo-config', JSON.stringify(cfg)), {
    night: { enabled: false }, rules: [], display: { language },
    // twelve fill a page; the panel draws the pages that are not on screen too
    pages: Array.from({ length: Math.ceil(list.length / 12) }, (_, p) => ({ id: `p${p}`, title: `P${p}`, enabled: true,
      widgets: list.slice(p * 12, p * 12 + 12).map((w, i) => ({ id: `${w.type}-w`, type: w.type, x: (i % 4) * 3, y: Math.floor(i / 4) * 2, w: 3, h: 2, options: {} })) })),
  });
  await page.goto('/panel/');
  await expect(page.locator('[data-wid]')).toHaveCount(list.length);
}

for (let part = 0; part < PARTS; part++) {
  test(`every control of the widgets has a name (${part + 1} of ${PARTS})`, async ({ page }) => {
    await open(page, widgets.filter((w, i) => i % PARTS === part));
    await page.waitForTimeout(1500); // the first readings draw most of the controls
    const { count, unnamed } = await page.evaluate((signs) => {
      const said = (e) => (e.getAttribute('aria-label')
        || (e.getAttribute('aria-labelledby') || '').split(/\s+/).map((id) => document.getElementById(id)?.textContent || '').join(' ').trim()
        || [...(e.labels || [])].map((l) => l.textContent).join(' ').trim()
        || (/^(INPUT|SELECT|TEXTAREA)$/.test(e.tagName) ? '' : e.textContent.trim())
        || e.title || e.placeholder || e.querySelector('img[alt]')?.alt || '');
      const all = [...document.querySelectorAll('[data-wid] :is(button, input, select, textarea, a[href], [role=button], [role=slider], [role=switch])')]
        .filter((e) => !['hidden', 'file'].includes(e.type))
        .filter((e) => e.tagName !== 'BUTTON' || e.firstElementChild || e.textContent); // an empty button waits for its first reading
      const of = (e) => e.closest('[data-wid]').dataset.wid;
      return { count: all.length, unnamed: all.filter((e) => !signs.includes(of(e)) && !/[\p{L}\p{N}]/u.test(said(e))).map((e) => `${of(e)}: ${e.outerHTML.slice(0, 120)}`) };
    }, SIGNS);
    expect(count).toBeGreaterThan(20);
    expect(unnamed).toEqual([]);
  });
}

test('the player\'s buttons are named in the panel\'s language', async ({ page }) => {
  await open(page, [{ type: 'media' }], 'de');
  const media = page.locator('.w-media');
  await expect(media.locator('[data-media=prev]')).toHaveAttribute('aria-label', 'Vorheriger Titel');
  await expect(media.locator('[data-media=playpause]')).toHaveAttribute('aria-label', 'Wiedergabe / Pause');
  await expect(media.locator('.mute')).toHaveAttribute('aria-label', 'Stummschalten');
});
