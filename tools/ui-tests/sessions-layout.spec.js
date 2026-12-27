const { test, expect } = require('@playwright/test');

// The AI sessions widget's Layout option (#1147): Grid (the default) puts as many sessions side by side as fit, List one
// per row across the widget, with room for a long title on up to two lines.
// longer than two lines at full width, so the List has to wrap it and then clamp it
const LONG = 'Refactor the settings index so every area folds and keeps its state across reloads, with the tests and the docs. '.repeat(3).trim();

async function show(page, options) {
  await page.setViewportSize({ width: 780, height: 360 });
  await page.goto('/panel/');
  await page.evaluate((options) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' },
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 's', type: 'sessions', x: 0, y: 0, w: 12, h: 6, options }] }],
    }));
  }, options);
  await page.reload();
  await page.evaluate(async (long) => {
    const { D, emit, agentClock } = await import('/panel/main.js');
    window.onAppPause(true); // the demo's own feed stays out of it
    const now = agentClock();
    const session = (i, title) => ({ id: 'claude:' + i, tool: 'claude', title, project: 'repo', name: 'repo', status: 'busy',
      waitingFor: null, since: now - 60_000, startedAt: now - 120_000, heartbeat: now - 5_000, recent: true, outcome: null, pid: 100 + i });
    D.work = {
      sessions: [session(1, long), session(2, 'Second'), session(3, 'Third')],
      github: { user: null, notifications: 0, reviewRequests: [], myPrs: [], error: null },
    };
    emit('work');
  }, LONG);
  await expect(page.locator('button.sess')).toHaveCount(3);
}

// all measured in one step in the page: the widget draws its rows again every second, and a row replaced meanwhile measures 0
const measure = (page) => page.evaluate(() => {
  const els = [...document.querySelectorAll('button.sess')], nm = els[0].querySelector('.nm'), style = getComputedStyle(nm), box = nm.getBoundingClientRect();
  return { tops: els.map((e) => Math.round(e.getBoundingClientRect().top)), row: els[0].getBoundingClientRect().width,
    list: document.querySelector('.s-list').getBoundingClientRect().width, whiteSpace: style.whiteSpace, font: parseFloat(style.fontSize), height: box.height, width: box.width };
});

test('Grid is the default: a wide widget puts several sessions on one row', async ({ page }) => {
  await show(page, {});
  const m = await measure(page);
  expect(new Set(m.tops).size).toBeLessThan(m.tops.length); // at least two share a row
  expect(m.whiteSpace).toBe('nowrap');
});

test('List: one session per row across the widget, a long title on at most two lines', async ({ page }) => {
  await show(page, { layout: 'list' });
  const m = await measure(page);
  expect(new Set(m.tops).size).toBe(m.tops.length); // every session on its own row
  expect(m.row).toBeGreaterThan(m.list * 0.95);
  // two lines at most: no taller than two lines of its font, however long the title
  expect(m.height).toBeLessThanOrEqual(m.font * 2 * 1.5);
  expect(m.height).toBeGreaterThan(m.font * 1.5); // the long title does wrap
  // more of the title shows than the grid's narrow cell allowed
  expect(m.width).toBeGreaterThan(400);
});
