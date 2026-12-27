const { test, expect } = require('@playwright/test');

// #2029: a phone whose own clock is off shows the computer's time. #2272: and, when asked to, the computer's time zone
test.use({ timezoneId: 'Etc/GMT+8' }); // an old web view's Vancouver in winter: always UTC-8

async function open(page, { skew = 0, offset = -420, zone = false, night = { enabled: false }, at = '2026-12-24T20:30:00Z' } = {}) {
  await page.clock.install({ time: new Date(at) });
  await page.addInitScript(({ skew, offset, zone, night }) => {
    window.__demoClockSkew = skew;
    window.__demoUtcOffset = offset;
    localStorage.setItem('pb-demo-config', JSON.stringify({
      display: { computerTimeZone: zone, showSeconds: false, idleReturnSec: 0 }, night, rules: [], shortcuts: [],
      pages: [{ id: 'p', title: 'P', widgets: [
        { id: 'c', type: 'clock', x: 0, y: 0, w: 6, h: 4, options: {} }, { id: 'w', type: 'wordclock', x: 6, y: 0, w: 6, h: 4 },
        { id: 'a', type: 'analog', x: 0, y: 4, w: 3, h: 2, options: { zone: 'UTC' } }] }],
    }));
  }, { skew, offset, zone, night });
  await page.goto('/panel/');
  await expect(page.locator('.w')).toHaveCount(3);
}
const run = (page) => page.clock.runFor(15_000); // two states and a tick
const time = (page) => page.locator('.w-clock .clock').first();

test('a phone clock that is right is left alone, whatever the time zone', async ({ page }) => {
  await open(page, { skew: 1500 });
  await run(page);
  await expect(time(page)).toContainText('12:30');
});

test('a phone clock that is 20 minutes slow shows the computer\'s time, also with a widget\'s own zone', async ({ page }) => {
  await open(page, { skew: 20 * 60_000 });
  await run(page);
  await expect(time(page)).toContainText('12:50');
  await expect(page.locator('.wc-main')).toHaveText(/ten to one/);
  await expect(page.locator('.analog .mh')).toHaveAttribute('transform', /rotate\(30[0-5]/); // ten to nine in UTC
});

test('states that arrive late do not move the clock', async ({ page }) => {
  await open(page);
  await run(page);
  const shown = await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    const state = (late) => ({ ...m.D.state, ts: Date.now() - late, events: [] });
    m.applyState(state(9000));
    m.applyState(state(14_000)); // late too, but not by the same time (a state up to 10 s older is dropped anyway)
    m.applyState(state(26_000));
    const once = m.clockNow() - Date.now();
    m.applyState(state(0));
    m.applyState(state(-60_000));
    m.applyState(state(-60_000));
    return [once, m.clockNow() - Date.now()];
  });
  expect(shown[0]).toBe(0);
  expect(shown[1]).toBeGreaterThan(59_000); // two in a row are a clock that was set
});

test('with the switch on, the clocks and the date use the computer\'s time zone', async ({ page }) => {
  await open(page, { zone: true, at: '2026-12-25T07:30:00Z' }); // 23:30 on the phone, half past midnight on the computer
  await run(page);
  await expect(time(page)).toContainText('00:30');
  await expect(page.locator('.wc-main')).toHaveText(/half past twelve/);
  await expect(page.locator('.wc-date')).toContainText('25');
  await expect(page.locator('.analog .hh')).toHaveAttribute('transform', /rotate\(225/); // its own zone stays: half past seven
});

test('with the switch on, the night hours follow the computer too', async ({ page }) => {
  await open(page, { zone: true, night: { enabled: true, start: '13:00', end: '14:00', brightness: 0.02 }, at: '2026-12-24T20:30:00Z' });
  await run(page);
  await expect(page.locator('body')).toHaveClass(/(^|\s)night(\s|$)/); // 12:30 on the phone
  await expect(page.locator('#nClock')).toHaveText(/13:30/);
});

test('an older agent sends no offset: the phone\'s time zone stays', async ({ page }) => {
  await open(page, { zone: true, offset: null });
  await run(page);
  await expect(time(page)).toContainText('12:30');
});

// ---- the widgets that show the time of day of something else

const H = 3_600_000;
async function calendarOf(page, events) {
  await page.evaluate(async (events) => {
    const { D, emit } = await import('/panel/main.js');
    D.calendar = { updated: Date.now(), errors: [], events: events.map((e) => ({ calendar: 'c', color: '#fff', location: '', allDay: false, ...e })) };
    emit('calendar');
  }, events);
}
async function openCalendar(page, options) {
  await page.addInitScript((next) => { window.__demoUtcOffsetNext = next; }, options.next || null);
  await open(page, options);
  await run(page);
  await page.evaluate(async () => {
    const { cfg, buildLayout } = await import('/panel/main.js');
    cfg.pages = [{ id: 'p', title: 'P', enabled: true, widgets: [{ id: 'a', type: 'agenda', x: 0, y: 0, w: 6, h: 6, options: { days: 14 } }, { id: 'n', type: 'nextup', x: 6, y: 0, w: 6, h: 6 }] }];
    buildLayout();
  });
  await expect(page.locator('.w')).toHaveCount(2);
}

test('Agenda and Next up show an event at the computer\'s time and on its day', async ({ page }) => {
  await openCalendar(page, { zone: true, at: '2026-12-25T07:30:00Z' }); // Thursday 23:30 on the phone, Friday 00:30 on the computer
  const start = Date.parse('2026-12-25T16:00:00Z');
  await calendarOf(page, [{ title: 'Breakfast', start, end: start + H }]);
  await expect(page.locator('.ag-time')).toHaveText('09:00'); // 08:00 on the phone
  await expect(page.locator('.ag-day')).toHaveText(/today/i); // tomorrow on the phone
  await expect(page.locator('.nu-meta')).toContainText('09:00–10:00');
});

test('an event after the computer\'s next clock change is shown with the new offset', async ({ page }) => {
  const at = Date.parse('2026-12-27T09:00:00Z');
  await openCalendar(page, { zone: true, next: { at, min: -360 } });
  await calendarOf(page, [{ title: 'Before', start: at - H, end: at }, { title: 'After', start: at, end: at + H }]);
  await expect(page.locator('.ag-time')).toHaveText(['01:00', '03:00']); // the clocks go from 02:00 to 03:00
});

test('with the switch off, an event keeps the phone\'s time zone', async ({ page }) => {
  await openCalendar(page, {});
  const start = Date.parse('2026-12-24T22:00:00Z');
  await calendarOf(page, [{ title: 'Tea', start, end: start + H }]);
  await expect(page.locator('.ag-time')).toHaveText('14:00');
});

test('ages, reset times and due cards count from the computer\'s clock', async ({ page }) => {
  await open(page, { skew: 20 * 60_000, zone: true, at: '2026-12-25T06:30:00Z' }); // the computer: 23:50 on the 24th
  await run(page);
  const seen = await page.evaluate(async () => {
    const m = await import('/panel/main.js'), { dueGroup } = await import('/panel/widgets/trello.js');
    const now = m.clockNow(), min = 60_000;
    return { ago: m.ago(now - 5 * min), own: m.ago(Date.now(), Date.now()), reset: m.fmtReset(now + 65 * min), today: dueGroup({ due: now + 5 * min }), soon: dueGroup({ due: now + 15 * min }) };
  });
  expect(seen.ago).toMatch(/\b5\s?m/);
  expect(seen.own).toMatch(/just now/i); // noted on the phone itself
  expect(seen.reset).toMatch(/00:5[45].*1 ?h/);
  expect([seen.today, seen.soon]).toEqual(['today', 'soon']);
});

test('World clock names the day as the computer has it', async ({ page }) => {
  await open(page, { zone: true, at: '2026-12-25T07:30:00Z' }); // the 24th on the phone, the 25th on the computer
  await run(page);
  await page.evaluate(async () => {
    const { cfg, buildLayout } = await import('/panel/main.js');
    cfg.pages = [{ id: 'p', title: 'P', enabled: true, widgets: [{ id: 'z', type: 'worldclock', x: 0, y: 0, w: 6, h: 3, options: { zones: ['Denver=America/Denver'] } }] }];
    buildLayout();
  });
  await expect(page.locator('.wc-t')).toHaveText('00:30');
  await expect(page.locator('.wc-s')).toHaveText(/^today$/i);
});
