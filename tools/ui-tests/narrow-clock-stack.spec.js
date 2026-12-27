const { test, expect } = require('@playwright/test');

// #2276: in a narrow tile the Clock side by side keeps the date above the time and gives the weather its column, with no
// text cut, no two texts drawn over each other and the status line's "waiting" readable; a Smart Stack leaves its dots a
// strip of their own, so they never lie over a stacked widget's buttons; and a stacked widget fills the stack at rest,
// with no second card inside it.

const SIZES = [[780, 360], [915, 412]];
// a fixed forecast and a fixed day: the test must not depend on the network or the season (a long date: Wednesday)
const FORECAST = {
  current: { temperature_2m: 5.2, apparent_temperature: 2.1, weather_code: 51, is_day: 1, relative_humidity_2m: 80 },
  hourly: { time: [], temperature_2m: [], weather_code: [], precipitation_probability: [], is_day: [] },
  daily: { time: ['2026-12-23'], weather_code: [51], temperature_2m_max: [6], temperature_2m_min: [4] },
};

async function open(page, [width, height], widgets, display = {}) {
  await page.clock.install({ time: new Date('2026-12-23T12:53:42') });
  await page.route('https://api.open-meteo.com/**', (route) => route.fulfill({ json: FORECAST }));
  await page.setViewportSize({ width, height });
  await page.goto('/panel/style.css');
  await page.evaluate(({ widgets, display }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { idleReturnSec: 0, ...display },
      weather: { city: 'Tallinn', lat: 59.44, lon: 24.75, unit: 'celsius', model: '' },
      pages: [{ id: 'test', title: 'Test', enabled: true, widgets }],
    }));
  }, { widgets, display });
  await page.goto('/panel/');
}

/** Waits until the clock shows the test's forecast and has had time to fit its lines to it. */
async function settled(page, tile, weather = true) {
  if (weather) await expect(tile.locator('.wx-temp')).toHaveText('5°');
  await page.waitForTimeout(400);
}

/** The text boxes of a widget that leave its tile or are cut on their line, as "class: text". */
const overflowing = (loc) => loc.evaluate((tile) => {
  const room = tile.getBoundingClientRect();
  return [...tile.querySelectorAll('.status > span, .clock, .date, .wx-temp, .wx-meta span')].filter((e) => {
    const r = e.getBoundingClientRect();
    if (!r.width || !r.height) return false;
    const out = r.left < room.left - 1 || r.right > room.right + 1 || r.top < room.top - 1 || r.bottom > room.bottom + 1;
    // cut: a box that clips (an ellipsis, a line clamp) with more text than room; the time's tall digits overflow its
    // line box visibly, which is not a cut
    const cut = getComputedStyle(e).overflow !== 'visible' && (e.scrollWidth > e.clientWidth + 1 || e.scrollHeight > e.clientHeight + 1);
    return out || cut;
  }).map((e) => `${e.className}: ${e.textContent}`);
});

/**
 * Pairs of texts drawn over each other: the time (its seconds and AM/PM included), the date and the weather's parts.
 * skip: pairs checked otherwise (the date above the time: its line sits in the time's empty line room above the digits).
 */
const overlapping = (loc, skip = []) => loc.evaluate((tile, skip) => {
  const groups = { time: '.clock .hh, .clock .colon, .clock .mm, .clock .sec, .clock .ap', date: '.date', icon: '.wx-icon', temp: '.wx-temp', desc: '.wx-desc', range: '.wx-range' };
  const rects = [];
  for (const [name, sel] of Object.entries(groups)) {
    for (const e of tile.querySelectorAll(sel)) {
      // a text by its letters' lines; a part drawn without text (the weather icon is an SVG) by its own box
      let boxes;
      if (e.textContent.trim()) { const r = document.createRange(); r.selectNodeContents(e); boxes = [...r.getClientRects()]; }
      else boxes = e.firstElementChild ? [e.getBoundingClientRect()] : [];
      for (const b of boxes) if (b.width && b.height) rects.push({ name, b });
    }
  }
  const out = new Set();
  for (let i = 0; i < rects.length; i++) for (let j = i + 1; j < rects.length; j++) {
    const [p, q] = [rects[i], rects[j]];
    if (p.name === q.name) continue;
    const x = Math.min(p.b.right, q.b.right) - Math.max(p.b.left, q.b.left), y = Math.min(p.b.bottom, q.b.bottom) - Math.max(p.b.top, q.b.top);
    // a text's box is its whole line, more than its letters (the time's digits leave room above them): a corner of one in
    // the other's empty line room is not a text drawn over another, a real overlap covers a fair part of the smaller one
    const small = Math.min(p.b.width * p.b.height, q.b.width * q.b.height);
    const pair = [p.name, q.name].sort().join(' over ');
    if (x > 1 && y > 1 && x * y > 0.15 * small && !skip.includes(pair)) out.add(pair);
  }
  return [...out];
}, skip);

/** The status line's "waiting" lies whole inside the line, not cut by its edge. */
async function waitingWhole(tile) {
  const waiting = tile.locator('.status .smini');
  await expect(waiting).toBeVisible();
  const [line, w] = [await tile.locator('.status').boundingBox(), await waiting.boundingBox()];
  expect(w.x).toBeGreaterThanOrEqual(line.x - 1);
  expect(w.x + w.width).toBeLessThanOrEqual(line.x + line.width + 1);
}

// Side by side with the weather: a 3-column tile (the issue's) and a 5-column one, in 24- and 12-hour time, with and
// without seconds, left to right and right to left, at both phone sizes
const SIDE = [];
for (const size of SIZES) for (const w of [3, 5]) for (const [time, display] of [['24-hour', {}], ['12-hour', { hour12: true }], ['12-hour without seconds', { hour12: true, showSeconds: false }]])
  for (const lang of ['en', 'ar']) SIDE.push({ size, w, time, display: { ...display, language: lang }, rtl: lang === 'ar' });

for (const { size, w, time, display, rtl } of SIDE) {
  test(`side by side, ${w} columns, ${time}${rtl ? ', right to left' : ''} at ${size.join('x')}: date above the time, weather beside, nothing cut or drawn over`, async ({ page }) => {
    await open(page, size, [{ id: 'c', type: 'clock', x: 0, y: 0, w, h: 3, options: { layout: 'side' } }], display);
    const tile = page.locator('.w-clock');
    await settled(page, tile);
    if (rtl) expect(await page.evaluate(() => document.documentElement.dir)).toBe('rtl');
    const [main, info, date, clock] = await Promise.all(['.clock-main', '.clock-info', '.clock-main .date', '.clock-main .clock'].map((s) => tile.locator(s).boundingBox()));
    expect(date.y + date.height).toBeLessThanOrEqual(clock.y + 1);      // the date above the time
    if (rtl) expect(info.x + info.width).toBeLessThanOrEqual(main.x + 1); // the weather beside them, on the reading side
    else expect(main.x + main.width).toBeLessThanOrEqual(info.x + 1);
    await expect(tile.locator('.clock-info .date')).toHaveCount(0);
    expect(await overflowing(tile)).toEqual([]);
    expect(await overlapping(tile, ['date over time'])).toEqual([]); // the date above the time: checked by their boxes above
    await waitingWhole(tile); // the line gives up the quotas and the battery first
  });
}

// Side by side without the weather or the date: laid out as before #2276 (time | date, or the time beside the weather),
// kept here so the new columns don't leak into them
for (const [name, options] of [['without the weather', { weather: false }], ['without the date', { date: false }]]) {
  test(`side by side ${name} keeps its layout, nothing drawn over, "waiting" whole`, async ({ page }) => {
    await open(page, SIZES[0], [{ id: 'c', type: 'clock', x: 0, y: 0, w: 3, h: 3, options: { layout: 'side', ...options } }]);
    const tile = page.locator('.w-clock');
    await settled(page, tile, options.weather !== false);
    if (options.weather === false) {
      await expect(tile.locator('.clock-main')).toHaveCount(0);
      await expect(tile.locator('.clock-row > .clock + .clock-info > .date')).toHaveCount(1);
    }
    expect(await overlapping(tile)).toEqual([]);
    await waitingWhole(tile);
  });
}

// The default stacked layout keeps its parts; only a status line too long for its card gives up the battery before it
// cuts "waiting" (the issue's third screenshot: the stacked clock with a serif font in Chinese)
for (const [name, display] of [['English', {}], ['Chinese, serif', { language: 'zh', fontStyle: 'serif' }]]) {
  test(`the stacked clock keeps its layout, and a status line too long for it reads "waiting" whole (${name})`, async ({ page }) => {
    await open(page, SIZES[0], [{ id: 'c', type: 'clock', x: 0, y: 0, w: 3, h: 3 }], display);
    const tile = page.locator('.w-clock');
    await settled(page, tile);
    await expect(tile).not.toHaveClass(/clock-side/);
    await expect(tile.locator('.clock-main, .clock-row')).toHaveCount(0);
    await waitingWhole(tile);
  });
}

for (const size of SIZES) {
  test(`a Smart Stack's dots stay off a media widget's buttons at ${size.join('x')}`, async ({ page }) => {
    await open(page, size, [{ id: 's', type: 'stack', x: 0, y: 0, w: 4, h: 3, options: { interval: 0, widgets: [{ id: 'm', type: 'media' }, { id: 'k', type: 'clock' }] } }]);
    const stack = page.locator('.w-stack');
    await expect(stack.locator('.stack-dots')).toBeVisible();
    const hits = await stack.evaluate((s) => {
      const d = s.querySelector('.stack-dots').getBoundingClientRect();
      return [...s.querySelectorAll('.stack-item.active button, .stack-item.active [role="button"], .stack-item.active input')].filter((b) => {
        const r = b.getBoundingClientRect();
        return r.width && r.height && r.left < d.right && r.right > d.left && r.top < d.bottom && r.bottom > d.top;
      }).map((b) => b.className || b.tagName);
    });
    expect(hits).toEqual([]);
    await expect(stack).toHaveClass(/has-dots/);
  });
}

for (const [name, display] of [['Glass', { appearance: { style: 'glass' } }], ['Terminal', { theme: 'terminal' }], ['the default look', {}]]) {
  test(`a stacked widget fills the stack at rest, with no second card inside it (${name})`, async ({ page }) => {
    await open(page, SIZES[0], [{ id: 's', type: 'stack', x: 0, y: 0, w: 5, h: 4, options: { interval: 0, widgets: [{ id: 'p', type: 'pomodoro' }, { id: 'k', type: 'clock' }] } }], display);
    const stack = page.locator('.w-stack');
    await expect(stack.locator('.stack-item.active .w-pomodoro')).toBeVisible();
    const r = await stack.evaluate((s) => {
      const card = s.querySelector('.stack-item.active > .w');
      const a = s.getBoundingClientRect(), b = card.getBoundingClientRect(), c = getComputedStyle(card);
      const deco = (p) => { const x = getComputedStyle(card, p); return x.display !== 'none' && x.content !== 'none' && x.content !== 'normal'; };
      return { inset: Math.max(Math.abs(a.left - b.left), Math.abs(a.right - b.right), Math.abs(a.top - b.top), Math.abs(a.bottom - b.bottom)), radius: c.borderTopLeftRadius, before: deco('::before'), after: deco('::after') };
    });
    expect(r.inset).toBeLessThanOrEqual(2); // the stack's own 1px border at most
    expect(r.radius).toBe('0px');
    expect(r.before).toBe(false);
    expect(r.after).toBe(false);
  });
}
