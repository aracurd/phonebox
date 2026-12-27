const { test, expect } = require('@playwright/test');

const HOUR = 3_600_000;
const DAY = 24 * HOUR;
const WEEK = 7 * DAY;
const monday = Date.parse('2026-12-21T00:00:00Z');
const schedule = { enabled: true, days: ['mon', 'tue', 'wed', 'thu', 'fri'], start: '09:00', end: '18:00' };

test.use({ timezoneId: 'America/Los_Angeles' });

test('intersects actual reset windows and finds the next active time without iterating whole weeks', async ({ page }) => {
  await page.goto('/panel/style.css');
  const actual = await page.evaluate(async ({ HOUR, DAY, WEEK, monday, schedule }) => {
    const { activeQuotaWindow } = await import('/panel/quota-active-hours.js');
    const current = monday + 18 * HOUR;
    const reset = monday + 3 * DAY + 15 * HOUR;
    const measure = (from, to, now, spec = schedule, zone = { min: 0 }, observed = []) => {
      const w = activeQuotaWindow(from, to, now, spec, zone, observed);
      return [w.elapsed / HOUR, w.remaining / HOUR, w.at(21 * HOUR)];
    };
    const multiYear = measure(monday, monday + 100_000 * WEEK, current);
    return {
      midDay: measure(reset - WEEK, reset, current),
      multiYear,
      before: measure(monday, monday + WEEK, monday - DAY),
      after: measure(monday, monday + WEEK, monday + 2 * WEEK),
      empty: measure(monday, monday + DAY, current, { ...schedule, days: ['sat'] }),
    };
  }, { HOUR, DAY, WEEK, monday, schedule });
  expect(actual).toEqual({
    midDay: [21, 24, monday + 3 * DAY + 12 * HOUR],
    multiYear: [9, 4_499_991, monday + 3 * DAY + 12 * HOUR],
    before: [0, 45, monday + 2 * DAY + 12 * HOUR],
    after: [45, 0, null],
    empty: [0, 0, null],
  });
});

test('overnight schedules belong to their start day across week, month and year boundaries', async ({ page }) => {
  await page.goto('/panel/style.css');
  const actual = await page.evaluate(async ({ HOUR, DAY, monday }) => {
    const { activeQuotaWindow } = await import('/panel/quota-active-hours.js');
    const friday = monday + 4 * DAY;
    const newYear = Date.parse('2027-01-01T00:00:00Z');
    const measure = (from, to, now, days, start = '22:00', end = '02:00') => {
      const w = activeQuotaWindow(from, to, now, { days, start, end }, { min: 0 }, []);
      return [w.elapsed / HOUR, w.remaining / HOUR];
    };
    return {
      friday: [23, 24, 25, 26].map(hour => measure(friday, friday + 2 * DAY, friday + hour * HOUR, ['fri'])),
      startClip: measure(friday + 25 * HOUR, friday + 2 * DAY, friday + 26 * HOUR, ['fri']),
      endClip: measure(friday, friday + 25 * HOUR, friday + 26 * HOUR, ['fri']),
      year: measure(newYear - HOUR, newYear + 3 * HOUR, newYear, ['thu']),
      week: measure(monday - DAY, monday + DAY, monday, ['sun']),
      consecutive: measure(friday, friday + 3 * DAY, friday + 3 * DAY, ['fri', 'sat']),
      midnight: measure(friday, friday + DAY, friday + DAY, ['fri'], '23:59', '00:00'),
    };
  }, { HOUR, DAY, monday });
  expect(actual).toEqual({ friday: [[1, 3], [2, 2], [3, 1], [4, 0]], startClip: [1, 0], endClip: [3, 0],
    year: [1, 2], week: [2, 2], consecutive: [8, 0], midnight: [1 / 60, 0] });
});

test('counts skipped and repeated local time on the actual timeline', async ({ page }) => {
  await page.goto('/panel/style.css');
  const actual = await page.evaluate(async ({ HOUR, DAY }) => {
    const { activeQuotaWindow } = await import('/panel/quota-active-hours.js');
    const spring = Date.parse('2026-03-08T10:00:00Z');
    const fall = Date.parse('2026-11-01T09:00:00Z');
    const count = (at, min, next, days = ['sun'], start = '00:00', end = '04:00', observed = []) => {
      const w = activeQuotaWindow(at - HOUR * 5, at + HOUR * 6, at, { days, start, end }, { min, next }, observed);
      return [w.elapsed / HOUR, w.remaining / HOUR];
    };
    return {
      spring: count(spring, -480, { at: spring, min: -420 }),
      fall: count(fall, -420, { at: fall, min: -480 }),
      overnight: count(spring, -480, { at: spring, min: -420 }, ['sat'], '22:00', '04:00'),
      repeated: count(fall, -480, null, ['sun'], '01:15', '01:45', [{ at: fall, before: -420, min: -480 }]),
      newConnection: count(fall, -480, null),
      fractions: [330, 345].map((min) => {
        const start = Date.parse('2026-12-21T00:00:00Z');
        const w = activeQuotaWindow(start, start + DAY, start + 4 * HOUR, { days: ['mon'], start: '09:00', end: '18:00' }, { min }, []);
        return w.elapsed / HOUR;
      }),
    };
  }, { HOUR, DAY });
  expect(actual).toEqual({ spring: [2, 1], fall: [2, 3], overnight: [4, 1], repeated: [0.5, 0.5],
    newConnection: [1, 3], fractions: [0.5, 0.75] });
});

test('activity totals and forecasts agree with an independent minute-by-minute calendar', async ({ page }) => {
  await page.goto('/panel/style.css');
  const failures = await page.evaluate(async () => {
    const { activeQuotaWindow } = await import('/panel/quota-active-hours.js');
    const minute = 60_000, day = 1440 * minute, switchAt = Date.parse('2026-03-08T10:00:00Z');
    const weekdays = ['sun', 'mon', 'tue', 'wed', 'thu', 'fri', 'sat'];
    let seed = 1081;
    const draw = max => { seed = (seed * 48271) % 2147483647; return seed % max; };
    const hhmm = n => [Math.floor(n / 60), n % 60].map(part => String(part).padStart(2, '0')).join(':');
    const failures = [];
    for (let i = 0; i < 36; i++) {
      const from = switchAt - draw(10000) * minute, to = from + 10 * day + draw(1500) * minute;
      const now = from + (100 + draw(10000)) * minute;
      const days = weekdays.filter(() => draw(3) !== 0);
      if (!days.length) days.push('sun');
      const start = draw(1440), end = (start + 1 + draw(1439)) % 1440;
      const spec = { start: hhmm(start), end: hhmm(end), days };
      const zone = { min: -480, next: { at: switchAt, min: -420 } };
      const got = activeQuotaWindow(from, to, now, spec, zone, []);
      let elapsed = 0;
      const future = [];
      for (let at = from; at < to; at += minute) {
        const local = new Date(at + (at >= switchAt ? -420 : -480) * minute);
        const time = 60 * local.getUTCHours() + local.getUTCMinutes(), dow = local.getUTCDay();
        const active = end > start ? time >= start && time < end && days.includes(weekdays[dow])
          : (time >= start && days.includes(weekdays[dow])) || (time < end && days.includes(weekdays[(dow + 6) % 7]));
        if (!active) continue;
        if (at < now) elapsed += minute; else future.push(at + minute);
      }
      const remaining = future.length * minute;
      const pivot = from + 4 * day;
      const first = activeQuotaWindow(from, pivot, now, spec, zone, []);
      const second = activeQuotaWindow(pivot, to, now, spec, zone, []);
      const again = activeQuotaWindow(from, to, now + minute, spec, zone, []);
      if (got.elapsed !== elapsed || got.remaining !== remaining || got.elapsed > again.elapsed
        || first.elapsed + second.elapsed !== got.elapsed || first.remaining + second.remaining !== got.remaining)
        failures.push([i, 'time', got.elapsed, got.remaining, elapsed, remaining]);
      if (remaining) {
        const needed = Math.floor(future.length / 2);
        if (got.at((needed + 1) * minute) !== future[needed] || got.at(remaining + minute) !== null)
          failures.push([i, 'forecast', got.at((needed + 1) * minute), future[needed]]);
      }
    }
    return failures;
  });
  expect(failures).toEqual([]);
});

test('seven-day eligibility, forecasts, and the unchanged calculation with active hours off', async ({ page }) => {
  const now = monday + 18 * HOUR;
  await page.clock.install({ time: new Date(now - 60_000) });
  await page.clock.pauseAt(new Date(now));
  await page.goto('/panel/');
  const result = await page.evaluate(async ({ now, WEEK, HOUR, monday, schedule }) => {
    const panel = await import('/panel/main.js');
    const { cfg, paceInfo, applyState } = panel;
    const state = offset => applyState({ ...panel.D.state, ts: now, utcOffset: offset, utcOffsetNext: null, events: [] });
    state(0);
    cfg.display.computerTimeZone = false;
    cfg.codexBar = { ...cfg.codexBar, activeHours: schedule };
    const limit = { resetsAt: monday + WEEK, windowSec: WEEK / 1000, percent: 30 };
    const percent = [0, 0.5, 10, 20, 25, 30, 40, 50, 60, 75, 90, 100, 101];
    const forecasts = percent.map(p => paceInfo({ ...limit, percent: p }));
    const short = { ...limit, windowSec: limit.windowSec - 1 };
    const shortOn = paceInfo(short);
    const longer = [7, 14, 28, 30, 31, 365].map(days => paceInfo({ resetsAt: monday + days * 24 * HOUR, windowSec: days * 86400, percent: 30 }));
    const noInfo = [paceInfo({ ...limit, resetsAt: null }), paceInfo({ ...limit, windowSec: null })];
    const noElapsed = paceInfo({ ...limit, resetsAt: now + WEEK });
    state(null);
    const noOffset = paceInfo(limit);
    state(0);
    cfg.codexBar.activeHours = { ...schedule, enabled: false };
    const disabled = paceInfo(limit), shortOff = paceInfo(short);
    delete cfg.codexBar.activeHours;
    const absent = paceInfo(limit);
    return { forecasts, shortOn, shortOff, noInfo, noElapsed, noOffset, disabled, absent, longer };
  }, { now, WEEK, HOUR, monday, schedule });
  expect(result.forecasts.map(p => p.elapsed)).toEqual(Array(13).fill(0.2));
  expect(result.forecasts.map(p => p.cls)).toEqual(['calm', 'calm', '', '', 'over', 'over', 'over', 'over', 'over', 'over', 'over', 'over', 'over']);
  expect(result.forecasts.slice(4, 11).map(p => p.text)).toEqual([
    'At this pace: full in 3 d 0 h', 'At this pace: full in 2 d 18 h', 'At this pace: full in 1 d 19 h',
    'At this pace: full in 1 d 0 h', 'At this pace: full in 21 h 0 min', 'At this pace: full in 18 h 0 min', 'At this pace: full in 16 h 0 min',
  ]);
  expect(result.forecasts[11].text).toBe(result.forecasts[12].text);
  expect(result.shortOn).toEqual(result.shortOff);
  expect(result.disabled).toEqual(result.absent);
  expect(result.noOffset).toEqual(result.disabled);
  expect(result.disabled.elapsed).toBeCloseTo(18 / 168);
  expect(result.noInfo).toEqual([null, null]);
  expect(result.noElapsed.elapsed).toBe(0);
  expect(result.longer[0].elapsed).toBe(0.2);
  expect(result.longer.slice(1).every(p => p.elapsed > 0 && p.elapsed < 0.2)).toBe(true);
});

test('uses the current PC offset on first connection and applies observed DST changes regardless of display zone', async ({ page }) => {
  const switchAt = Date.parse('2026-03-08T10:00:00Z');
  const now = switchAt + HOUR;
  await page.clock.install({ time: new Date(now - 60_000) });
  await page.clock.pauseAt(new Date(now));
  await page.goto('/panel/');
  const markers = await page.evaluate(async ({ now, switchAt, HOUR, WEEK }) => {
    const m = await import('/panel/main.js');
    const { cfg, paceInfo, applyState } = m;
    cfg.codexBar = { ...cfg.codexBar, activeHours: { enabled: true, days: ['sun'], start: '00:00', end: '09:00' } };
    const limit = { resetsAt: switchAt - 3 * HOUR + WEEK, windowSec: WEEK / 1000, percent: 10 };
    const state = (ts, utcOffset, utcOffsetNext = null) =>
      applyState({ ...m.D.state, ts, utcOffset, utcOffsetNext, events: [] });
    const fall = { at: Date.parse('2026-11-01T09:00:00Z'), min: -480 };
    state(now, -420, fall);
    cfg.display.computerTimeZone = false;
    const firstDisplayOff = paceInfo(limit);
    cfg.display.computerTimeZone = true;
    const firstDisplayOn = paceInfo(limit);
    state(switchAt - HOUR, -480, { at: switchAt, min: -420 });
    state(now, -420, fall);
    cfg.display.computerTimeZone = false;
    const displayOff = paceInfo(limit).elapsed;
    cfg.display.computerTimeZone = true;
    const displayOn = paceInfo(limit).elapsed;
    state(now - 1000, 330);
    const stale = paceInfo(limit).elapsed;
    state(now, 330);
    const changed = paceInfo(limit).elapsed;
    return { firstDisplayOff, firstDisplayOn, displayOff, displayOn, stale, changed };
  }, { now, switchAt, HOUR, WEEK });
  expect(markers.firstDisplayOff.elapsed).toBe(4 / 9);
  expect(markers.firstDisplayOn).toEqual(markers.firstDisplayOff);
  expect(markers).toMatchObject({ displayOff: 3 / 8, displayOn: 3 / 8, stale: 3 / 8, changed: 0 });
});

test('does not carry observed or pending offset changes between computers', async ({ page }) => {
  const switchAt = Date.parse('2026-03-08T10:00:00Z');
  const now = switchAt + HOUR;
  await page.clock.install({ time: new Date(now - 60_000) });
  await page.clock.pauseAt(new Date(now));
  await page.goto('/panel/');
  const markers = await page.evaluate(async ({ now, switchAt, HOUR, WEEK }) => {
    const { cfg, paceInfo, applyState, D } = await import('/panel/main.js');
    cfg.codexBar = { ...cfg.codexBar, activeHours: { enabled: true, days: ['sun'], start: '00:00', end: '09:00' } };
    const limit = { resetsAt: switchAt - 3 * HOUR + WEEK, windowSec: WEEK / 1000, percent: 10 };
    const state = (runId, ts, utcOffset, utcOffsetNext = null, host = 'DESKTOP') =>
      applyState({ ...D.state, host, pc: { ...D.state?.pc, runId }, ts, utcOffset, utcOffsetNext, events: [] });
    const spring = { at: switchAt, min: -420 };
    state('A', switchAt - HOUR, -480, spring);
    state('A', now, -420);
    const observed = paceInfo(limit).elapsed;
    state('B', now, -420);
    const sameOffset = paceInfo(limit).elapsed;
    state('A', switchAt - HOUR, -480, spring);
    state('B', now, -420);
    const pending = paceInfo(limit).elapsed;
    state(null, switchAt - HOUR, -480, spring);
    state(null, now, -420);
    const withoutRunId = paceInfo(limit).elapsed;
    state(null, now, -420, null, 'LAPTOP');
    return { observed, sameOffset, pending, withoutRunId, newHost: paceInfo(limit).elapsed };
  }, { now, switchAt, HOUR, WEEK });
  expect(markers).toEqual({ observed: 3 / 8, sameOffset: 4 / 9, pending: 4 / 9, withoutRunId: 3 / 8, newHost: 4 / 9 });
});

test('reports full quotas even before activity and skips forecasts without elapsed or remaining active time', async ({ page }) => {
  const now = Date.parse('2026-03-08T11:00:00Z');
  await page.clock.install({ time: new Date(now - 60_000) });
  await page.clock.pauseAt(new Date(now));
  await page.goto('/panel/');
  const result = await page.evaluate(async ({ now, HOUR, WEEK }) => {
    const { cfg, paceInfo, applyState, D } = await import('/panel/main.js');
    const switchAt = now - HOUR;
    applyState({ ...D.state, ts: switchAt - 1, utcOffset: -480, utcOffsetNext: { at: switchAt, min: -420 }, events: [] });
    applyState({ ...D.state, ts: now, utcOffset: -420, utcOffsetNext: null, events: [] });
    const getPace = (days, start, end, percent) => {
      cfg.codexBar = { ...cfg.codexBar, activeHours: { enabled: true, days, start, end } };
      return paceInfo({ resetsAt: now + 13 * HOUR, windowSec: WEEK / 1000, percent });
    };
    return {
      beforeFirstShift: getPace(['sun'], '09:00', '12:00', 100),
      skippedShift: getPace(['sun'], '02:00', '03:00', 100),
      beforeFirstShiftBelowLimit: getPace(['sun'], '09:00', '12:00', 99),
      skippedShiftBelowLimit: getPace(['sun'], '02:00', '03:00', 99),
      afterLastShift: getPace(['sun'], '00:00', '01:00', 90),
      afterLastShiftAtLimit: getPace(['sun'], '00:00', '01:00', 100),
    };
  }, { now, HOUR, WEEK });
  expect(result.beforeFirstShift).toEqual({ elapsed: 0, cls: 'over', text: 'Limit reached' });
  expect(result.skippedShift).toMatchObject({ cls: 'over', text: 'Limit reached' });
  expect(Number.isFinite(result.skippedShift.elapsed)).toBe(true);
  expect(result.beforeFirstShiftBelowLimit).toEqual({ elapsed: 0, cls: 'calm', text: 'Plenty left' });
  expect(result.skippedShiftBelowLimit).toMatchObject({ cls: 'calm', text: 'Plenty left' });
  expect(result.afterLastShift).toEqual({ elapsed: 1, cls: '', text: 'On pace' });
  expect(result.afterLastShiftAtLimit).toEqual({ elapsed: 1, cls: 'over', text: 'Limit reached' });
});

test('keeps the pace status when a nearly used quota still reports its old reset time', async ({ page }) => {
  const now = monday + WEEK;
  await page.clock.install({ time: new Date(now - 60_000) });
  await page.clock.pauseAt(new Date(now));
  await page.goto('/panel/');
  const results = await page.evaluate(async ({ now, WEEK, schedule }) => {
    const { cfg, paceInfo, applyState, D } = await import('/panel/main.js');
    applyState({ ...D.state, ts: now, utcOffset: 0, utcOffsetNext: null, events: [] });
    cfg.codexBar = { ...cfg.codexBar, activeHours: schedule };
    return [now + 1000, now, now - 1000].map(resetsAt => paceInfo({ resetsAt, windowSec: WEEK / 1000, percent: 99 }));
  }, { now, WEEK, schedule });
  expect(results).toEqual(Array(3).fill({ elapsed: 1, cls: '', text: 'On pace' }));
});

test('share the active marker across quota cards and bars and leave the short limit on elapsed time', async ({ page }) => {
  const now = monday + 18 * HOUR;
  await page.clock.install({ time: new Date(now - 60_000) });
  await page.clock.pauseAt(new Date(now));
  await page.addInitScript((activeHours) => {
    window.__demoUtcOffset = 0;
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, codexBar: { activeHours, rotate: false },
      pages: [{ id: 'q', title: 'Quotas', widgets: [
        { id: 'q1', type: 'quotas', x: 0, y: 0, w: 6, h: 3, options: { providers: ['codex'] } },
        { id: 'q2', type: 'codexbar', x: 6, y: 0, w: 6, h: 3, options: { providers: ['codex'], showRemaining: true } },
        { id: 'q3', type: 'quotaring', x: 0, y: 3, w: 6, h: 3, options: { provider: 'codex', layout: 'bars', limit: '0', limit2: '1' } },
        { id: 'q4', type: 'quotaring', x: 6, y: 3, w: 6, h: 3, options: { provider: 'codex', layout: 'dual', limit: '0', limit2: '1', showRemaining: true } },
      ] }],
    }));
  }, schedule);
  await page.goto('/panel/');
  await page.locator('.w-quotas').waitFor();
  await page.evaluate(async ({ now, HOUR, WEEK, monday }) => {
    const m = await import('/panel/main.js');
    m.applyState({ ...m.D.state, ts: now, utcOffset: 0, events: [] });
    m.D.quotas = { providers: [{ id: 'codex', name: 'Codex', limits: [
      { label: '5-hour', percent: 40, resetsAt: now + 2 * HOUR, windowSec: 18000 },
      { label: 'Weekly', percent: 30, resetsAt: monday + WEEK, windowSec: WEEK / 1000 },
    ] }] };
    m.emit('quotas');
  }, { now, HOUR, WEEK, monday });
  await expect(page.locator('.w-quotas .q-pct')).toHaveText(['40%', '30%']);
  await expect(page.locator('.w-codexbar .q-pct')).toHaveText(['60%', '70%']);
  await expect(page.locator('.w-quotas .q-pace').nth(1)).toHaveText('At this pace: full in 2 d 18 h');
  await expect(page.locator('.w-codexbar .q-pace').nth(1)).toHaveText('At this pace: full in 2 d 18 h');
  expect(await page.locator('.qr-bar-pace').evaluateAll(ticks => ticks.map(tick => tick.style.left))).toEqual(['60%', '20%']);
  await expect(page.locator('.qr-dual-mode .qr-v1')).toHaveText('60%');
  await expect(page.locator('.qr-dual-mode .qr-v2')).toHaveText('70%');
  await expect(page.locator('.qr-dual-mode .qr-dual-sub').nth(1)).toHaveClass(/\bhot\b/);
});

test('Settings validates, preserves and saves the schedule with keyboard support and overnight guidance', async ({ page }) => {
  await page.goto('/settings/#s/ai/quotas');
  const enabled = page.locator('#quotaActiveEnabled'), details = page.locator('#quotaActiveSchedule');
  const start = page.locator('#quotaActiveStart'), end = page.locator('#quotaActiveEnd');
  const days = page.locator('#quotaActiveDays button'), error = page.locator('#quotaActiveError');
  await expect(days).toHaveCount(7);
  await expect(enabled).toBeVisible();
  await expect(enabled).not.toBeChecked();
  await expect(details).toBeHidden();
  await enabled.check();
  await expect(details).toBeVisible();
  await expect(page.locator('#quotaActiveDays [aria-pressed="true"]')).toHaveCount(5);
  for (let day = 0; day < 5; day++) await days.nth(day).click();
  await expect(error).toHaveText('Choose at least one active day.');
  await days.nth(4).press('Space');
  await expect(days.nth(4)).toHaveAttribute('aria-pressed', 'true');
  await start.fill('22:00');
  await end.fill('22:00');
  await expect(error).toHaveText('Choose different start and end times.');
  await page.locator('#save').click();
  await expect(page.locator('#toast')).toHaveText('Choose different start and end times.');
  await end.fill('02:00');
  await expect(error).toBeEmpty();
  await expect(page.locator('#quotaActiveOvernight')).toBeVisible();
  await enabled.uncheck();
  await expect(details).toBeHidden();
  await enabled.check();
  await expect(end).toHaveValue('02:00');
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  expect(await page.evaluate(() => JSON.parse(localStorage.getItem('pb-demo-config')).codexBar.activeHours))
    .toEqual({ enabled: true, days: ['fri'], start: '22:00', end: '02:00' });
  await page.reload();
  await expect(end).toHaveValue('02:00');
  await expect(days.nth(4)).toHaveAttribute('aria-pressed', 'true');
  await end.fill('03:00');
  await page.locator('#revert').click();
  await expect(end).toHaveValue('02:00');
});

test('keeps the last valid unsaved time pair when changing language during an edit', async ({ page }) => {
  await page.goto('/settings/#s/ai/quotas');
  const enabled = page.locator('#quotaActiveEnabled');
  const start = page.locator('#quotaActiveStart'), end = page.locator('#quotaActiveEnd');
  await enabled.check();
  await start.fill('22:00');
  await end.fill('02:00');
  await end.fill('');
  await page.getByRole('combobox', { name: 'Language', exact: true }).first().selectOption('ko');
  await enabled.uncheck();
  await enabled.check();
  await expect(start).toHaveValue('22:00');
  await expect(end).toHaveValue('02:00');
});

test('JSON rejects broken schedules, accepts a replacement, and defaults old settings to off', async ({ page }) => {
  await page.goto('/settings/#s/ai/quotas');
  await expect(page.locator('#quotaActiveDays button')).toHaveCount(7);
  await expect(page.locator('#quotaActiveEnabled')).toBeVisible();
  const apply = (value) => page.evaluate(value => {
    const json = JSON.parse(document.getElementById('json').value);
    if (value == null) delete json.codexBar.activeHours;
    else json.codexBar.activeHours = value;
    document.getElementById('json').value = JSON.stringify(json);
    document.getElementById('applyJson').click();
  }, value);
  await apply({ ...schedule, start: '24:00' });
  await expect(page.locator('#jsonErr')).toHaveText('Enter a valid time.');
  await expect(page.locator('#quotaActiveEnabled')).not.toBeChecked();
  await apply({ ...schedule, start: '22:00', end: '02:00', days: ['sat'] });
  await expect(page.locator('#jsonErr')).toBeEmpty();
  await expect(page.locator('#quotaActiveEnabled')).toBeChecked();
  await expect(page.locator('#quotaActiveStart')).toHaveValue('22:00');
  await apply(null);
  await expect(page.locator('#quotaActiveEnabled')).not.toBeChecked();
});

test('the settings search and the schedule are translated in all supported languages', async ({ page }) => {
  await page.goto('/settings/#s/ai/quotas');
  await expect(page.locator('#quotaActiveDays button')).toHaveCount(7);
  const missing = await page.evaluate(() => {
    const { STRINGS, LANGUAGES } = window.PhoneBoxI18n;
    const keys = Object.keys(STRINGS.en).filter(key => /^s\.quotas\.active/.test(key));
    return { languages: Object.keys(LANGUAGES).length, keys: keys.length, missing: Object.entries(STRINGS)
      .flatMap(([language, dict]) => keys.filter(key => !dict[key] || (language !== 'en' && dict[key] === STRINGS.en[key]))
        .map(key => `${language}:${key}`)) };
  });
  expect(missing).toEqual({ languages: 25, keys: 11, missing: [] });
  await page.locator('#quotaActiveEnabled').check();
  await page.locator('#quotaActiveStart').fill('22:00');
  await page.getByRole('combobox', { name: 'Language', exact: true }).first().selectOption('ko');
  await expect(page.locator('#quotaActiveHoursTitle')).toHaveText('활동 시간');
  await expect(page.locator('label[for="quotaActiveStart"]')).toHaveText('시작 시간');
  await expect(page.locator('label[for="quotaActiveEnd"]')).toHaveText('종료 시간');
  await expect(page.locator('#quotaActiveStart')).toHaveValue('22:00');
  await expect(page.locator('#quotaActiveDays button').first()).toHaveText('월');
  await page.locator('#idxFilter').fill('활동 시간');
  await expect(page.locator('#idxList a[href="#s/ai/quotas"]')).toBeVisible();
});

test('the live preview picks up the unsaved schedule and uses the same forecast as the panel', async ({ page }) => {
  const now = monday + 18 * HOUR;
  await page.clock.install({ time: new Date(now - 60_000) });
  await page.clock.pauseAt(new Date(now));
  await page.addInitScript(({ schedule }) => {
    window.__demoUtcOffset = 0;
    if (window.parent !== window) return;
    localStorage.setItem('pb-demo-config', JSON.stringify({
      codexBar: { activeHours: { ...schedule, enabled: false }, providers: ['codex'] },
      pages: [{ id: 'q', title: 'Quotas', widgets: [
        { id: 'q1', type: 'quotas', x: 0, y: 0, w: 12, h: 6, options: { providers: ['codex'] } },
      ] }],
    }));
  }, { schedule });
  await page.goto('/settings/#s/ai/quotas');
  await expect(page.locator('#quotaActiveDays button')).toHaveCount(7);
  await page.locator('#quotaActiveEnabled').check();
  await page.evaluate(() => { location.hash = '#pages'; setStage('live'); });
  await page.clock.runFor(1000);
  const iframe = page.frameLocator('#previewBox iframe');
  await expect(iframe.locator('.w-quotas')).toBeVisible();
  const preview = page.frames().find(frame => frame.url().includes('preview=1'));
  const active = await preview.evaluate(async ({ HOUR, WEEK, monday }) => {
    const m = await import('/panel/main.js');
    m.applyState({ ...m.D.state, ts: Date.now(), utcOffset: 0, events: [] });
    const limit = { label: 'Weekly', windowSec: WEEK / 1000, resetsAt: monday + WEEK, percent: 30 };
    m.D.quotas = { providers: [{ id: 'codex', name: 'Codex', limits: [limit] }] };
    m.emit('quotas');
    return m.cfg.codexBar.activeHours.enabled && m.paceInfo(limit).elapsed === 9 * HOUR / (45 * HOUR);
  }, { HOUR, WEEK, monday });
  expect(active).toBe(true);
  await expect(iframe.locator('.q-pace')).toHaveText('At this pace: full in 2 d 18 h');
});
