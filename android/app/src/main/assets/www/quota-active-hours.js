const MINUTE = 60_000;
const DAY = 24 * 60 * MINUTE;
const WEEK = 7 * DAY;
const MONDAY = 4 * DAY; // First Monday after the Unix epoch.
const DAYS = ['mon', 'tue', 'wed', 'thu', 'fri', 'sat', 'sun'];
const mod = (value, unit) => ((value % unit) + unit) % unit;
const clamp = (value, max) => Math.max(0, Math.min(value, max));

function timeOfDay(value) {
  if (typeof value !== 'string' || value.length !== 5 || !/^(?:[01]\d|2[0-3]):[0-5]\d$/.test(value)) return NaN;
  return (Number(value.slice(0, 2)) * 60 + Number(value.slice(3))) * MINUTE;
}

/** Count in a repeating PC calendar, with the actual timeline split at each known UTC offset change. */
export function activeQuotaWindow(from, to, now, schedule, zone, observed) {
  const { days } = schedule;
  const start = timeOfDay(schedule.start), end = timeOfDay(schedule.end);
  if (!Array.isArray(days) || !days.length || days.some(day => !DAYS.includes(day))
    || !Number.isFinite(start) || !Number.isFinite(end) || start === end) return null;

  const weekdays = DAYS.map(day => days.includes(day));
  const length = mod(end - start, DAY);
  const starts = weekdays.flatMap((active, day) => active ? [MONDAY + day * DAY + start] : []);
  const perWeek = length * starts.length;
  const count = (begin, until, offset) => {
    let total = 0;
    for (const anchor of starts) {
      const a = begin + offset - anchor, b = until + offset - anchor;
      total += (Math.floor(b / WEEK) - Math.floor(a / WEEK)) * length
        + clamp(mod(b, WEEK), length) - clamp(mod(a, WEEK), length);
    }
    return total;
  };

  const changes = zone.next ? [...observed, { at: zone.next.at, before: zone.min, min: zone.next.min }] : observed;
  let begin = from, offset = changes[0]?.before ?? zone.min;
  let elapsed = 0, remaining = 0;
  const future = [];
  for (let i = 0; i <= changes.length; i++) {
    const change = changes[i];
    const until = change ? Math.min(to, change.at) : to;
    if (begin < until) {
      const shift = offset * MINUTE;
      const split = Math.max(begin, Math.min(until, now));
      if (begin < split) elapsed += count(begin, split, shift);
      if (split < until) {
        const available = count(split, until, shift);
        remaining += available;
        if (available > 0) future.push({ from: split, to: until, shift, available });
      }
      begin = until;
    }
    if (begin >= to || !change) break;
    offset = change.min;
  }
  return { elapsed, remaining, at: (needed) => {
    for (const part of future) {
      if (needed > part.available) { needed -= part.available; continue; }
      // From any local time, a full week with the same offset has the same number of active hours.
      const weeks = Math.max(0, Math.ceil(needed / perWeek) - 1);
      needed -= weeks * perWeek;
      const localFrom = part.from + part.shift + weeks * WEEK, localTo = part.to + part.shift;
      // Yesterday's shift may still be running at the start of the range.
      for (let day = Math.floor(localFrom / DAY) - 1; day * DAY < localTo; day++) {
        if (!weekdays[mod(day - 4, 7)]) continue;
        const shiftStart = day * DAY + start;
        const a = Math.max(localFrom, shiftStart), b = Math.min(localTo, shiftStart + length);
        if (a >= b) continue;
        if (needed <= b - a) return a - part.shift + needed;
        needed -= b - a;
      }
    }
    return null;
  } };
}
