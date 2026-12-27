const { test, expect } = require('@playwright/test');

// A page's photo background (Settings › Pages): one dimmed picture from the Photo frame's folder behind the
// page's widgets, per page. The demo answers /api/photos like PhotoFrame (a list only for a page with a photo
// background turned on or a photos widget), and /api/config carries the page's options like the agent's ToPublic.
const PAGE = (photoBg, id = 'bg') => ({ id, title: 'Background', enabled: true, photoBg, widgets: [
  { id: 'note', type: 'note', x: 0, y: 0, w: 6, h: 6, options: { text: 'Background sample' } } ] });

async function show(page, { pages } = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate((pages) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { idleReturnSec: 0 }, pages }));
  }, pages);
  await page.goto('/panel/');
  await expect(page.locator('.w-note').first()).toBeVisible();
}

test('a page with a photo background shows a dimmed picture behind its widgets', async ({ page }) => {
  const errors = []; page.on('pageerror', (e) => errors.push(String(e)));
  await show(page, { pages: [PAGE({ enabled: true, dim: 60 })] });
  // one background layer of two crossfading pictures and a dim layer, in every page that has the option on
  await expect(page.locator('.page-bg')).toHaveCount(1);
  await expect(page.locator('.page-bg-img')).toHaveCount(2);
  const dim = page.locator('.page-bg-dim');
  expect(await dim.evaluate((n) => getComputedStyle(n).getPropertyValue('--pb-dim').trim())).toBe('0.6');
  expect(await dim.evaluate((n) => getComputedStyle(n).backgroundColor)).toBe('rgba(0, 0, 0, 0.6)');
  // the first picture arrives from /api/photos, a blob, and one layer is showing it
  const img = page.locator('.page-bg-img.on');
  await expect(img).toBeVisible();
  expect(await img.getAttribute('src')).toMatch(/^blob:/);
  expect(errors).toEqual([]);
});

test('a page without a photo background has no background layer', async ({ page }) => {
  await show(page, { pages: [PAGE(null)] });
  await expect(page.locator('.page-bg')).toHaveCount(0);
});

test('settings: the photo background switch and dim are saved with the page', async ({ page }) => {
  await show(page, { pages: [PAGE(null)] });
  await page.setViewportSize({ width: 1280, height: 1000 });
  await page.goto('/settings/#pages');
  await page.locator('#pageSettingsBtn').click(); // the photo background lives under Page settings
  const toggle = page.locator('#peHead input[type="checkbox"][aria-label="Photo background"]');
  const switchLabel = page.locator('#peHead label.check', { hasText: 'Photo background' });
  await expect(switchLabel).toBeVisible();
  await switchLabel.click();
  await expect(toggle).toBeChecked();
  const slider = page.locator('#peHead input[type="range"][aria-label="Dim"]');
  await expect(slider).toBeVisible();
  await slider.evaluate((el) => { el.value = '75'; el.dispatchEvent(new Event('input', { bubbles: true })); });
  await expect(slider).toHaveValue('75');
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  const saved = await page.evaluate(async () => (await (await fetch('/api/settings')).json()).pages[0].photoBg);
  expect(saved).toEqual({ enabled: true, dim: 75, blur: 0, source: 'photos', fit: 'cover', position: 'center' });
});

for (const [fit, pos, expectedPos] of [
  ['cover', 'top', '50% 0%'],
  ['cover', 'center', '50% 50%'],
  ['cover', 'bottom', '50% 100%'],
  ['contain', 'top', '50% 0%'],
  ['contain', 'center', '50% 50%'],
  ['contain', 'bottom', '50% 100%'],
]) {
  test(`photo background applies fit=${fit} and position=${pos}`, async ({ page }) => {
    await show(page, { pages: [PAGE({ enabled: true, dim: 60, fit, position: pos })] });
    const img = page.locator('.page-bg-img').first();
    const css = await img.evaluate((n) => {
      const s = getComputedStyle(n);
      const bg = getComputedStyle(n.parentElement);
      const dim = getComputedStyle(n.parentElement.querySelector('.page-bg-dim'));
      return { fit: s.objectFit, pos: s.objectPosition, bgColor: bg.backgroundColor, dimColor: dim.backgroundColor };
    });
    expect(css.fit).toBe(fit);
    expect(css.pos).toBe(expectedPos);
    // under contain, spare space stays the page's own background under the same dim
    expect(css.bgColor).toBe('rgba(0, 0, 0, 0)');
    expect(css.dimColor).toBe('rgba(0, 0, 0, 0.6)');
  });
}

test('photo background normalizes invalid or padded fit and position values', async ({ page }) => {
  await show(page, { pages: [PAGE({ enabled: true, fit: 'stretch', position: 'left' }, 'a'), PAGE({ enabled: true, fit: ' CONTAIN ', position: ' TOP ' }, 'b')] });
  const a = await page.locator('.page[data-id="a"] .page-bg-img').first().evaluate((n) => [getComputedStyle(n).objectFit, getComputedStyle(n).objectPosition]);
  const b = await page.locator('.page[data-id="b"] .page-bg-img').first().evaluate((n) => [getComputedStyle(n).objectFit, getComputedStyle(n).objectPosition]);
  expect(a).toEqual(['cover', '50% 50%']);
  expect(b).toEqual(['contain', '50% 0%']);
});

test('settings: fit and position are saved for Photo frame backgrounds and hidden for a page picture', async ({ page }) => {
  await show(page, { pages: [PAGE({ enabled: true, dim: 50, blur: 0, source: 'photos' })] });
  await page.setViewportSize({ width: 1280, height: 1000 });
  await page.goto('/settings/#pages');
  await page.locator('#pageSettingsBtn').click();
  const fit = page.locator('#peHead select[aria-label="Fit"]');
  const pos = page.locator('#peHead select[aria-label="Position"]');
  await expect(fit).toHaveValue('cover');
  await expect(pos).toHaveValue('center');
  await fit.selectOption('contain');
  await pos.selectOption('top');
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  let saved = await page.evaluate(async () => (await (await fetch('/api/settings')).json()).pages[0].photoBg);
  expect(saved).toMatchObject({ enabled: true, dim: 50, blur: 0, source: 'photos', fit: 'contain', position: 'top' });

  // switching to a page's own picture hides Fit/Position (it uses the crop dialog instead) while keeping them saved
  await page.locator('#peHead select[aria-label="Picture"]').selectOption('image');
  await expect(fit).toHaveCount(0);
  await expect(pos).toHaveCount(0);
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  saved = await page.evaluate(async () => (await (await fetch('/api/settings')).json()).pages[0].photoBg);
  expect(saved).toMatchObject({ source: 'image', fit: 'contain', position: 'top' });
});

test('the photo background fit and position strings are in every interface language', async ({ page }) => {
  await page.goto('/panel/');
  await page.waitForFunction(() => window.__pbLocalesReady === true, null, { timeout: 20000 });
  const missing = await page.evaluate(() => {
    const keys = ['s.js.photoBgFit', 's.js.photoBgFitCover', 's.js.photoBgFitContain', 's.js.photoBgPosition', 's.js.photoBgPosTop', 's.js.photoBgPosCenter', 's.js.photoBgPosBottom'];
    return window.PhoneBoxI18n.LANGUAGES.flatMap(({ code }) => {
      const S = window.PhoneBoxI18n.STRINGS[code] || {};
      return keys.filter((k) => typeof S[k] !== 'string' || !S[k].trim()).map((k) => `${code}: ${k}`);
    });
  });
  expect(missing).toEqual([]);
});
