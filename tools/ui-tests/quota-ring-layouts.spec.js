const { test, expect } = require('@playwright/test');

// The demo's reset times are relative to now, and a reset after midnight gains a weekday ("Sat 01:09 · in 2 h 36 min"),
// which leaves the bar's limit name less room. A fixed clock and zone keep the texts, and so the fit checks, the same
// whenever the tests run; without them a run late in the UTC evening cut a name by a pixel or two.
test.use({ timezoneId: 'UTC' });
const NOW = new Date('2026-12-18T10:00:00Z');

async function openRing(page, widgets, size = { width: 780, height: 360 }) {
  await page.clock.setFixedTime(NOW);
  await page.setViewportSize(size);
  await page.goto('/panel/style.css');
  await page.evaluate((widgets) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false },
      rules: [],
      shortcuts: [],
      display: { language: 'en', idleReturnSec: 0 },
      pages: [{ id: 'q', title: 'Quotas', widgets }],
    }));
  }, widgets);
  await page.goto('/panel/');
  await expect(page.locator('.w-quotaring')).toHaveCount(widgets.length);
  await expect(page.locator('.w-quotaring').first()).toHaveAttribute('data-layout', /.+/);
}

async function checkNoClipping(ring) {
  const issues = await ring.evaluate((box) => {
    const out = [];
    const b = box.getBoundingClientRect();
    if (box.scrollWidth > box.clientWidth + 1) out.push(`box scrollWidth ${box.scrollWidth} > ${box.clientWidth}`);
    if (box.scrollHeight > box.clientHeight + 1) out.push(`box scrollHeight ${box.scrollHeight} > ${box.clientHeight}`);
    const dial = box.querySelector('.g-dial');
    const d = dial ? dial.getBoundingClientRect() : null;
    const hit = (a, c) => a.left < c.right - 1 && c.left < a.right - 1 && a.top < c.bottom - 1 && c.top < a.bottom - 1;
    const els = box.querySelectorAll('.g-label, .g-sub, .g-val, .qr-name, .qr-bar-lbl, .qr-bar-pct, .qr-bar-reset, .qr-empty');
    for (const el of els) {
      if (!el.getClientRects().length) continue;
      const r = el.getBoundingClientRect();
      if (r.height === 0 && r.width === 0) continue;
      if (el.scrollWidth > el.clientWidth + 1) out.push(`${el.className} clipped horizontally (${el.scrollWidth} > ${el.clientWidth})`);
      if (r.left < b.left - 1 || r.right > b.right + 1 || r.top < b.top - 1 || r.bottom > b.bottom + 1) {
        out.push(`${el.className} outside box`);
      }
      if (d && !dial.contains(el) && hit(d, r)) out.push(`${el.className} overlaps dial`);
    }
    return out;
  });
  expect(issues).toEqual([]);
}

test('single layout keeps the existing ring behaviour', async ({ page }) => {
  await openRing(page, [
    { id: 'r1', type: 'quotaring', x: 0, y: 0, w: 3, h: 3, options: { provider: 'claude', limit: '0' } },
    { id: 'r2', type: 'quotaring', x: 3, y: 0, w: 2, h: 2, options: { provider: 'claude', layout: 'single', limit: '0' } },
  ]);
  for (const ring of [page.locator('.w-quotaring').nth(0), page.locator('.w-quotaring').nth(1)]) {
    await expect(ring).toHaveAttribute('data-layout', 'single');
    await expect(ring.locator('.g-dial svg circle.fg')).toHaveCount(1);
    await expect(ring.locator('.g-dial svg line.pace')).toHaveCount(1);
    await expect(ring.locator('.g-val')).toHaveText('34%');
    await expect(ring.locator('.g-label')).toContainText('5-hour session');
    await expect(ring.locator('.g-sub')).not.toBeEmpty();
  }
  await checkNoClipping(page.locator('.w-quotaring').nth(0));
});

test('single layout at 2x2 has the ring and label sizes it had before Dual and Bars', async ({ page }) => {
  await openRing(page, [
    { id: 'r2', type: 'quotaring', x: 0, y: 0, w: 2, h: 2, options: { provider: 'claude', layout: 'single', limit: '0' } },
  ]);
  const got = await page.locator('.w-quotaring').first().evaluate((box) => {
    const cs = getComputedStyle(box);
    // container units count the content box
    const w = box.clientWidth - parseFloat(cs.paddingLeft) - parseFloat(cs.paddingRight);
    const hh = box.clientHeight - parseFloat(cs.paddingTop) - parseFloat(cs.paddingBottom);
    const label = getComputedStyle(box.querySelector('.g-label'));
    return {
      w, hh,
      dial: box.querySelector('.g-dial').getBoundingClientRect().height,
      labelSize: parseFloat(label.fontSize), labelWrap: label.whiteSpace, labelSpacing: label.letterSpacing,
      subShown: getComputedStyle(box.querySelector('.g-sub')).display !== 'none',
    };
  });
  // the rules of main's style.css: .g-dial min(66cqh, 88cqw); .g-label clamp(9px, 6cqh, 13px), one line, .12em spacing
  expect(got.dial).toBeCloseTo(Math.min(0.66 * got.hh, 0.88 * got.w), 0);
  expect(got.labelSize).toBeCloseTo(Math.min(13, Math.max(9, 0.06 * got.hh)), 0);
  expect(got.labelWrap).toBe('nowrap');
  expect(got.labelSpacing).not.toBe('0px');
  expect(got.subShown).toBe(true);
});

test('dual layout renders two concentric rings with pace markers and fits at 2x2', async ({ page }) => {
  await openRing(page, [
    { id: 'd1', type: 'quotaring', x: 0, y: 0, w: 3, h: 3, options: { provider: 'claude', layout: 'dual', limit: '0', limit2: '1' } },
    { id: 'd2', type: 'quotaring', x: 3, y: 0, w: 2, h: 2, options: { provider: 'claude', layout: 'dual', limit: '0', limit2: '1' } },
    { id: 'd3', type: 'quotaring', x: 5, y: 0, w: 2, h: 2, options: { provider: 'grok', layout: 'dual', limit: '0' } },
  ]);
  for (const ring of [page.locator('.w-quotaring').nth(0), page.locator('.w-quotaring').nth(1)]) {
    await expect(ring).toHaveAttribute('data-layout', 'dual');
    await expect(ring.locator('.qr-dual-dial svg circle.fg')).toHaveCount(2);
    await expect(ring.locator('.qr-dual-dial svg line.pace')).toHaveCount(2);
    await expect(ring.locator('.qr-v1')).toHaveText('34%');
    await expect(ring.locator('.qr-v2')).toHaveText('52%');
    await expect(ring.locator('.qr-dual-sub')).toHaveCount(2);
    await expect(ring.locator('.qr-dot')).toHaveCount(2);
    await checkNoClipping(ring);

    // Each ring has its own tone; its number and reset dot repeat that tone; markers stay on their own track.
    const info = await ring.evaluate((box) => {
      const cs = (el, p) => getComputedStyle(el)[p];
      const out = box.querySelector('circle.fg.qr-out'), inn = box.querySelector('circle.fg.qr-in');
      const lines = [...box.querySelectorAll('.qr-dual-dial svg line.pace')];
      const radii = (l) => ['1', '2'].map((n) => Math.hypot(+l.getAttribute('x' + n) - 50, +l.getAttribute('y' + n) - 50));
      const dots = [...box.querySelectorAll('.qr-dot')].map((d) => cs(d, 'backgroundColor'));
      return {
        outer: cs(out, 'stroke'), inner: cs(inn, 'stroke'),
        v1: cs(box.querySelector('.qr-v1'), 'color'), v2: cs(box.querySelector('.qr-v2'), 'color'),
        dots, outR: radii(lines[0]), inR: radii(lines[1]),
      };
    });
    expect(info.outer).not.toBe(info.inner);
    expect(info.v1).toBe(info.outer);
    expect(info.v2).toBe(info.inner);
    expect(info.dots).toEqual([info.outer, info.inner]);
    for (const r of info.outR) { expect(r).toBeGreaterThan(38.5); expect(r).toBeLessThan(47.5); }
    for (const r of info.inR) { expect(r).toBeGreaterThan(26.5); expect(r).toBeLessThan(35.5); }
  }
  const oneLimit = page.locator('.w-quotaring').nth(2);
  await expect(oneLimit.locator('.g-dial svg circle.fg')).toHaveCount(1);
  await expect(oneLimit.locator('.g-val')).toHaveText('41%');
  await checkNoClipping(oneLimit);
});

test('dual layout ignores a third limit kept from Bars and falls back to one ring', async ({ page }) => {
  await openRing(page, [
    { id: 'd3', type: 'quotaring', x: 0, y: 0, w: 3, h: 3, options: { provider: 'claude', layout: 'dual', limit: '0', limit2: '', limit3: '2' } },
  ]);
  const ring = page.locator('.w-quotaring').first();
  await expect(ring).toHaveAttribute('data-layout', 'dual');
  await expect(ring.locator('.qr-dual-dial')).toHaveCount(0);
  await expect(ring.locator('.g-dial svg circle.fg')).toHaveCount(1);
  await expect(ring.locator('.g-val')).toHaveText('34%');
});

test('bars layout renders up to three horizontal bars with reset times and pace markers and fits at 2x2', async ({ page }) => {
  await openRing(page, [
    { id: 'b1', type: 'quotaring', x: 0, y: 0, w: 6, h: 3, options: { provider: 'claude', layout: 'bars', limit: '0', limit2: '1', limit3: '2' } },
    { id: 'b2', type: 'quotaring', x: 6, y: 0, w: 2, h: 2, options: { provider: 'claude', layout: 'bars', limit: '0', limit2: '1', limit3: '2' } },
    { id: 'b3', type: 'quotaring', x: 8, y: 0, w: 2, h: 2, options: { provider: 'claude', layout: 'bars', limit: '0' } },
  ]);
  const wide = page.locator('.w-quotaring').nth(0);
  await expect(wide).toHaveAttribute('data-layout', 'bars');
  await expect(wide.locator('.qr-bar-row')).toHaveCount(3);
  await expect(wide.locator('.qr-bar-lbl')).toHaveText(['5-hour session', 'Weekly', 'Weekly · Fable']);
  await expect(wide.locator('.qr-bar-pct')).toHaveText(['34%', '52%', '9%']);
  await expect(wide.locator('.qr-bar-reset')).toHaveCount(3);
  await expect(wide.locator('.qr-bar-pace')).toHaveCount(3);
  await checkNoClipping(wide);

  // With room the bars grow (up to 10 px) and the rows stay together instead of spreading to the edges.
  const geo = (box) => box.evaluate((el) => {
    const rows = [...el.querySelectorAll('.qr-bar-row')].map((r) => r.getBoundingClientRect());
    return {
      track: el.querySelector('.qr-bar-track').getBoundingClientRect().height,
      span: rows[rows.length - 1].top - rows[0].top,
      box: el.getBoundingClientRect().height,
    };
  });
  const gw = await geo(wide), gs = await geo(page.locator('.w-quotaring').nth(1));
  expect(gw.track).toBeGreaterThan(gs.track);
  expect(gw.track).toBeLessThanOrEqual(10.5);
  expect(gw.span).toBeLessThan(gw.box * 0.7);

  const smallThree = page.locator('.w-quotaring').nth(1);
  await expect(smallThree.locator('.qr-bar-row')).toHaveCount(3);
  await expect(smallThree.locator('.qr-bar-pace')).toHaveCount(3);
  await checkNoClipping(smallThree);

  const smallOne = page.locator('.w-quotaring').nth(2);
  await expect(smallOne.locator('.qr-bar-row')).toHaveCount(1);
  await expect(smallOne.locator('.qr-bar-reset')).toHaveCount(1);
  await checkNoClipping(smallOne);
});

test('auto layout chooses bars for wide shapes and dual or single for square shapes', async ({ page }) => {
  await openRing(page, [
    { id: 'a1', type: 'quotaring', x: 0, y: 0, w: 4, h: 2, options: { provider: 'claude', layout: 'auto', limit: '0', limit2: '1', limit3: '2' } },
    { id: 'a2', type: 'quotaring', x: 4, y: 0, w: 3, h: 3, options: { provider: 'claude', layout: 'auto', limit: '0', limit2: '1' } },
    { id: 'a3', type: 'quotaring', x: 7, y: 0, w: 2, h: 2, options: { provider: 'claude', layout: 'auto', limit: '0' } },
  ]);
  const wide = page.locator('.w-quotaring').nth(0);
  await expect(wide).toHaveAttribute('data-layout', 'bars');
  await expect(wide.locator('.qr-bar-row')).toHaveCount(3);
  await checkNoClipping(wide);

  const squareDual = page.locator('.w-quotaring').nth(1);
  await expect(squareDual).toHaveAttribute('data-layout', 'dual');
  await expect(squareDual.locator('.qr-dual-dial svg circle.fg')).toHaveCount(2);
  await checkNoClipping(squareDual);

  const squareSingle = page.locator('.w-quotaring').nth(2);
  await expect(squareSingle).toHaveAttribute('data-layout', 'single');
  await expect(squareSingle.locator('.g-dial svg circle.fg')).toHaveCount(1);
  // Single is drawn as it is on main, long label included (see the 2x2 Single test), so no clipping check here
});

test('dual layout gives a grey brand colour an inner ring of its own on White', async ({ page }) => {
  await page.setViewportSize({ width: 780, height: 360 });
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [],
      display: { language: 'en', idleReturnSec: 0, theme: 'white' },
      pages: [{ id: 'q', title: 'Quotas', widgets: [
        { id: 'c1', type: 'quotaring', x: 0, y: 0, w: 3, h: 3, options: { provider: 'codex', layout: 'dual', limit: '0', limit2: '1' } },
        // not in the brand list: White draws it in var(--muted)
        { id: 'c2', type: 'quotaring', x: 3, y: 0, w: 3, h: 3, options: { provider: 'copilot', layout: 'dual', limit: '0', limit2: '1' } },
      ] }],
    }));
  });
  await page.goto('/panel/');
  await expect(page.locator('body')).toHaveAttribute('data-theme', 'white');
  const ring = page.locator('.w-quotaring').first();
  await expect(ring.locator('.qr-dual-dial svg circle.fg')).toHaveCount(2);
  const tones = await ring.evaluate((box) => ({
    outer: getComputedStyle(box.querySelector('circle.fg.qr-out')).stroke,
    inner: getComputedStyle(box.querySelector('circle.fg.qr-in')).stroke,
    v2: getComputedStyle(box.querySelector('.qr-v2')).color,
    dot2: getComputedStyle(box.querySelectorAll('.qr-dot')[1]).backgroundColor,
  }));
  expect(tones.outer).toBe('rgb(22, 22, 22)');
  expect(tones.inner).not.toBe(tones.outer);
  expect(tones.v2).toBe(tones.inner);
  expect(tones.dot2).toBe(tones.inner);
  // a colour given as a theme variable is read from the theme and toned the same way
  const muted = await page.evaluate(() => {
    const box = document.querySelectorAll('.w-quotaring')[1];
    return { q: box.style.getPropertyValue('--q'), q2: box.style.getPropertyValue('--q2') };
  });
  expect(muted.q).toBe('var(--muted)');
  expect(muted.q2).toMatch(/^#[0-9a-f]{6}$/);
});

test('a quota update with the same figures leaves the ring as it is; a changed figure animates the bar (#1976)', async ({ page }) => {
  // openRing fixes the clock, so the reset times and pace markers can't move between the two updates
  await openRing(page, [
    { id: 'd1', type: 'quotaring', x: 0, y: 0, w: 3, h: 3, options: { provider: 'claude', layout: 'dual', limit: '0', limit2: '1' } },
    { id: 'b1', type: 'quotaring', x: 3, y: 0, w: 6, h: 3, options: { provider: 'claude', layout: 'bars', limit: '0', limit2: '1', limit3: '2' } },
  ]);
  await expect(page.locator('.qr-dual-dial')).toHaveCount(1);
  await expect(page.locator('.qr-bar-fill')).toHaveCount(3);
  // marks on the elements themselves, not attributes
  await page.evaluate(() => { window.__dial = document.querySelector('.qr-dual-dial'); window.__fill = document.querySelector('.qr-bar-fill'); });
  const kept = () => page.evaluate(() => [window.__dial.isConnected, window.__fill.isConnected]);
  const push = (pct) => page.evaluate(async (pct) => {
    const { D, emit } = await import('/panel/main.js');
    const next = JSON.parse(JSON.stringify(D.quotas));
    if (pct != null) next.providers.find((p) => p.id === 'claude').limits[0].percent = pct;
    D.quotas = next;
    emit('quotas');
  }, pct);

  await push(null);
  expect(await kept()).toEqual([true, true]);

  await push(70);
  await expect.poll(kept).toEqual([false, false]);
  await expect(page.locator('.qr-v1')).toHaveText('70%');
  // the new bar starts from the old width and moves to 70 %: its width transition runs
  const moving = await page.locator('.qr-bar-fill').first().evaluate((el) => ({
    target: el.style.width,
    transitions: el.getAnimations().filter((a) => a.transitionProperty === 'width').length,
  }));
  expect(moving.target).toBe('70%');
  expect(moving.transitions).toBe(1);
});
