// The Synced lyrics widget's Lyric styles (Thread, Sing, Neon, Scroll) against the web demo's made-up song. A style needs a graphics
// chip and is never drawn with reduced motion, the e-ink theme or Graphics: Safe: those get the list, whatever the option says.
const { test, expect } = require('@playwright/test');
const fs = require('fs');
const path = require('path');

async function showLyrics(page, options, { display = {}, hw = '1', safe = false } = {}) {
  await page.addInitScript(({ hw, safe }) => {
    try { localStorage.setItem('pb.hw', hw); } catch (_) { /* no storage */ }
    if (safe) document.addEventListener('DOMContentLoaded', () => document.documentElement.classList.add('safe-gfx'));
  }, { hw, safe });
  await page.goto('/panel/');
  await page.evaluate(({ options, display }) => {
    const cfg = JSON.parse(localStorage.getItem('pb-demo-config') || 'null') || {};
    localStorage.setItem('pb-demo-config', JSON.stringify({ ...cfg, night: { enabled: false }, display: { ...(cfg.display || {}), ...display },
      pages: [{ id: 'test', title: 'Test', icon: '', enabled: true, widgets: [{ id: 'l', type: 'lyrics', x: 0, y: 0, w: 12, h: 6, options: { lookup: true, ...options } }] }] }));
  }, { options, display });
  await page.reload();
  await expect(page.locator('.w-lyrics')).toHaveClass(/timed/);
}

const errorsOf = (page) => { const e = []; page.on('pageerror', (x) => e.push(String(x))); return e; };

for (const look of ['thread', 'sing', 'neon', 'scroll']) {
  test(`${look}: the sung line is drawn by the style, its words light one by one and LRCLIB stays credited`, async ({ page }) => {
    const errors = errorsOf(page);
    await showLyrics(page, { style: look });
    const box = page.locator('.w-lyrics');
    await expect(box).toHaveClass(new RegExp(`staged.*lk-${look}|lk-${look}.*staged`));
    await expect(box.locator('.st')).toHaveCount(1);
    await expect(box.locator('.ly-line')).toHaveCount(0); // not the list
    // the demo song is part-way through a line: some words are sung, one is being sung
    await expect(box.locator('.st .past, .st .now').first()).toBeVisible();
    // the heading goes (the look draws the whole widget); the source line stays, in its corner
    await expect(box.locator('.w-title')).toBeHidden();
    await expect(box.locator('.ly-credit')).toBeVisible();
    await page.waitForTimeout(1500); // the clock moves on: the timer draws more words without errors
    expect(errors).toEqual([]);
  });
}

test('the list is the default, and a style the panel does not know stays the list', async ({ page }) => {
  await showLyrics(page, {});
  await expect(page.locator('.w-lyrics')).not.toHaveClass(/staged/);
  await expect(page.locator('.w-lyrics .ly-line')).toHaveCount(20);
  await showLyrics(page, { style: 'poster' });
  await expect(page.locator('.w-lyrics')).not.toHaveClass(/staged/);
});

test('without a graphics chip the widget stays the list', async ({ page }) => {
  await showLyrics(page, { style: 'sing' }, { hw: '0' });
  await expect(page.locator('.w-lyrics')).not.toHaveClass(/staged/);
  await expect(page.locator('.w-lyrics .ly-line')).toHaveCount(20);
});

test('with Graphics: Safe the widget stays the list', async ({ page }) => {
  await showLyrics(page, { style: 'sing' }, { safe: true });
  await expect(page.locator('.w-lyrics')).not.toHaveClass(/staged/);
});

test('with the e-ink theme the widget stays the list', async ({ page }) => {
  await showLyrics(page, { style: 'sing' }, { display: { eInk: true } });
  await expect(page.locator('.w-lyrics')).not.toHaveClass(/staged/);
});

test('with reduced motion the widget stays the list', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await showLyrics(page, { style: 'sing' });
  await expect(page.locator('.w-lyrics')).not.toHaveClass(/staged/);
});

test('an Arabic line reads and fills from the right, with the looser type of a joining script', async ({ page }) => {
  await page.route('**/demo.js*', async (route) => {
    const res = await route.fetch();
    const lines = ['أحبك كثيرا يا قمر الليل', 'تحت سماء المدينة نغني', 'قلبي يعرف الطريق إليك', 'ما أجمل هذا المساء'];
    const arr = []; for (let i = 0; i < 20; i++) arr.push(`[${1 + i * 3}, ${JSON.stringify(lines[i % lines.length])}]`);
    await route.fulfill({ response: res, body: (await res.text()).replace(/const DEMO_LYRICS = \[[\s\S]*?\]\];/, `const DEMO_LYRICS = [${arr.join(',')}];`) });
  });
  await showLyrics(page, { style: 'sing' });
  const st = page.locator('.w-lyrics .st');
  await expect(st).toHaveAttribute('dir', 'rtl');
  await expect(st).toHaveClass(/cx/);
});

test('Scroll lists the whole song with the sung line in focus', async ({ page }) => {
  await showLyrics(page, { style: 'scroll' });
  await expect(page.locator('.w-lyrics .sc-l')).toHaveCount(21); // the title, then the 20 lines
  await expect(page.locator('.w-lyrics .sc-l.on')).toHaveCount(1);
});

test('no look takes its size from container units alone: a pixel size comes first, the container one only inside @supports', () => {
  // Chromium before 105 takes in a `cqw` size that has var() in it and drops it when it is computed, so the type would be the
  // widget's own: every such size needs a plain one before it (as the clock has).
  const css = fs.readFileSync(path.join(__dirname, '..', '..', 'android', 'app', 'src', 'main', 'assets', 'www', 'style.css'), 'utf8');
  let outside = '', depth = 0, i = 0;
  // take out the @supports (font-size: 1cqh) blocks, with their braces
  while (i < css.length) {
    const at = css.indexOf('@supports (font-size: 1cqh)', i);
    if (at < 0) { outside += css.slice(i); break; }
    outside += css.slice(i, at);
    let j = css.indexOf('{', at); depth = 1; j++;
    while (j < css.length && depth) { if (css[j] === '{') depth++; else if (css[j] === '}') depth--; j++; }
    i = j;
  }
  const bad = outside.split('\n').filter((l) => /\.w-lyrics\.staged/.test(l) && /[0-9]cq[a-z]+\b/.test(l) && /var\(/.test(l));
  expect(bad).toEqual([]);
});

test('nothing is drawn while the app is idle, and it goes on when the app is back', async ({ page }) => {
  await showLyrics(page, { style: 'sing' });
  const box = page.locator('.w-lyrics');
  await expect(box).not.toHaveClass(/\brest\b/);
  await page.evaluate(() => window.onAppPause(true));
  await expect(box).toHaveClass(/\brest\b/, { timeout: 4000 });
  // the word that is filling waits where it is, and picks up from there when the app is back
  const states = await page.evaluate(() => [...document.querySelectorAll('.w-lyrics .st .now')].map((e) => getComputedStyle(e).animationPlayState));
  expect(states.length).toBeGreaterThan(0);
  expect(states.every((x) => x === 'paused')).toBe(true);
  // the stage is left alone: no word is lit and no line is drawn while nobody can see it
  const changes = await page.evaluate(() => new Promise((resolve) => {
    let n = 0;
    const mo = new MutationObserver((list) => { n += list.length; });
    mo.observe(document.querySelector('.w-lyrics .st'), { subtree: true, childList: true, attributes: true });
    setTimeout(() => { mo.disconnect(); resolve(n); }, 1500);
  }));
  expect(changes).toBe(0);
  await page.evaluate(() => window.onAppPause(false));
  await expect(box).not.toHaveClass(/\brest\b/, { timeout: 6000 });
});

test('a paused song stops the word that is filling, and it goes on from there when the song plays again', async ({ page }) => {
  await showLyrics(page, { style: 'sing' });
  const box = page.locator('.w-lyrics');
  const state = () => page.evaluate(() => [...document.querySelectorAll('.w-lyrics .st .sw.now')].map((e) => getComputedStyle(e).animationPlayState));
  await expect(box).not.toHaveClass(/\brest\b/);
  await page.evaluate(() => fetch('/agent/api/media/pause', { method: 'POST' }));
  await expect(box).toHaveClass(/\brest\b/, { timeout: 5000 });
  // the position stands still too, so the same word is still the one that is filling
  const word = await page.evaluate(() => document.querySelector('.w-lyrics .st .sw.now')?.textContent || '');
  expect(word).not.toBe(''); // a word is being sung, so the checks below look at something
  const paused = await state();
  expect(paused.length).toBeGreaterThan(0);
  expect(paused.every((x) => x === 'paused')).toBe(true);
  await page.waitForTimeout(1200);
  expect(await page.evaluate(() => document.querySelector('.w-lyrics .st .sw.now')?.textContent || '')).toBe(word);
  await page.evaluate(() => fetch('/agent/api/media/play', { method: 'POST' }));
  await expect(box).not.toHaveClass(/\brest\b/, { timeout: 6000 });
  await expect.poll(async () => { const s = await state(); return s.length > 0 && s.every((x) => x === 'running'); }, { timeout: 4000 }).toBe(true);
});

test('a lyrics widget on a sub page rests while the page is closed, and plays when it is open', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('pb.hw', '1'));
  await page.goto('/panel/');
  await page.evaluate(() => {
    const cfg = JSON.parse(localStorage.getItem('pb-demo-config') || 'null') || {};
    localStorage.setItem('pb-demo-config', JSON.stringify({ ...cfg, night: { enabled: false }, shortcuts: [], rules: [], pages: [
      { id: 'one', title: 'One', icon: '', enabled: true, widgets: [{ id: 'n', type: 'note', x: 0, y: 0, w: 12, h: 6, options: { text: 'Page one' } }] },
      { id: 'lyr-sub', title: 'Lyrics', icon: '', enabled: true, subPage: true, widgets: [{ id: 'l', type: 'lyrics', x: 0, y: 0, w: 12, h: 6, options: { lookup: true, style: 'sing' } }] },
    ] }));
  });
  await page.reload();
  const box = page.locator('.w-lyrics');
  // the closed page keeps its place at the pager's edge, only hidden: it is not on screen all the same
  await expect(box).toHaveClass(/\bstaged\b/);
  await expect(box).toHaveClass(/\brest\b/, { timeout: 4000 });
  await page.evaluate(async () => (await import('/panel/main.js')).openSubPage('lyr-sub'));
  await expect(box).not.toHaveClass(/\brest\b/, { timeout: 4000 });
  await page.evaluate(async () => (await import('/panel/main.js')).leaveSubPage());
  await expect(box).toHaveClass(/\brest\b/, { timeout: 4000 });
});

test('a line drawn while the song is paused is whole, not stopped at the start of its entrance', async ({ page }) => {
  await showLyrics(page, { style: 'sing' });
  const box = page.locator('.w-lyrics');
  await page.evaluate(() => fetch('/agent/api/media/pause', { method: 'POST' }));
  await expect(box).toHaveClass(/\brest\b/, { timeout: 5000 });
  await page.evaluate(() => { window.__oldStage = document.querySelector('.w-lyrics .st'); });
  // two songs on, and round to the first one again (the demo has three): the stage is made again while the widget rests
  for (let i = 0; i < 3; i++) { await page.evaluate(() => fetch('/agent/api/media/next', { method: 'POST' })); await page.waitForTimeout(1200); }
  await expect.poll(() => page.evaluate(() => { const s = document.querySelector('.w-lyrics .st'); return !!s && s !== window.__oldStage; }), { timeout: 8000 }).toBe(true);
  await expect.poll(() => page.evaluate(() => Number(getComputedStyle(document.querySelector('.w-lyrics .st')).opacity)), { timeout: 3000 }).toBe(1);
  await expect(box).toHaveClass(/\brest\b/);
});

test('a seek inside the word that is filling starts its fill again from the new place', async ({ page }) => {
  await showLyrics(page, { style: 'sing' });
  const box = page.locator('.w-lyrics');
  await page.evaluate(() => fetch('/agent/api/media/pause', { method: 'POST' })); // the song stands still, so the numbers do too
  await expect(box).toHaveClass(/\brest\b/, { timeout: 5000 });
  const read = () => page.evaluate(() => {
    const e = document.querySelector('.w-lyrics .st .sw.now');
    return e && { word: e.textContent, el: parseFloat(e.style.getPropertyValue('--el')), dur: parseFloat(e.style.getPropertyValue('--dur')) };
  });
  // a place we know: a little into the third word of the first line (9 s in, "beneath"), where its fill has not finished
  await page.evaluate(() => fetch('/agent/api/media/seek?ms=9000', { method: 'POST' }));
  await expect.poll(async () => { const r = await read(); return !!r && r.word === 'beneath' && r.el > 100 && r.el < r.dur / 2; }, { timeout: 8000 }).toBe(true);
  const first = await read();
  // inside the same word: towards the end of it when it has just begun, towards its start when it is nearly over
  const shift = Math.round(first.el < first.dur / 2 ? (first.dur - first.el) * 0.85 : -first.el * 0.85);
  expect(Math.abs(shift)).toBeGreaterThan(360); // more than the widget lets a fill drift from the song
  await page.evaluate(async (shift) => {
    const m = await (await fetch('/agent/api/media')).json();
    await fetch('/agent/api/media/seek?ms=' + Math.round((m.posMs ?? m.media?.posMs) + shift), { method: 'POST' });
  }, shift);
  await expect.poll(async () => { const r = await read(); return r && r.word === first.word ? Math.abs(r.el - (first.el + shift)) < 200 : false; }, { timeout: 8000 }).toBe(true);
});

test('a fill that is done is not started again while the song goes on to the next line', async ({ page }) => {
  await showLyrics(page, { style: 'thread' });
  // the last word of a line is done long before the next line comes (the demo: "glow" is done by 10.8 s, the next line is at 14 s)
  await page.evaluate(() => fetch('/agent/api/media/seek?ms=10900', { method: 'POST' }));
  const word = page.locator('.w-lyrics .st .tw.now');
  await expect(word).toHaveText('glow', { timeout: 8000 });
  await page.waitForTimeout(400); // the seek is taken in (the player's answer comes a moment after it)
  // a restart takes `now` off the word and puts it back; the line moving on (the word becomes past) is not one, whenever it comes
  await page.evaluate(() => { window.__starts = 0; new MutationObserver((rs) => { for (const r of rs) {
    if (r.target.textContent === 'glow' && / now\b/.test(' ' + r.oldValue) && /\bnow\b/.test(r.target.className)) window.__starts++;
  } }).observe(document.querySelector('.w-lyrics .st'), { attributes: true, subtree: true, attributeFilter: ['class'], attributeOldValue: true }); });
  await page.waitForTimeout(1000);
  expect(await page.evaluate(() => window.__starts)).toBe(0);
});

test('a small seek inside the filling word starts its fill again too, even while the song is paused', async ({ page }) => {
  await showLyrics(page, { style: 'sing' });
  const box = page.locator('.w-lyrics');
  await page.evaluate(() => fetch('/agent/api/media/pause', { method: 'POST' }));
  await expect(box).toHaveClass(/\brest\b/, { timeout: 5000 });
  const read = () => page.evaluate(() => {
    const e = document.querySelector('.w-lyrics .st .sw.now');
    return e && { word: e.textContent, el: parseFloat(e.style.getPropertyValue('--el')), dur: parseFloat(e.style.getPropertyValue('--dur')) };
  });
  await page.evaluate(() => fetch('/agent/api/media/seek?ms=9000', { method: 'POST' }));
  await expect.poll(async () => { const r = await read(); return !!r && r.word === 'beneath' && r.el > 100 && r.el < r.dur / 2; }, { timeout: 8000 }).toBe(true);
  const first = await read();
  // 150 ms on: less than the widget lets a fill drift, so only the seek itself says the fill has to move
  await page.evaluate(async () => { const ms = 9150; (await import('/panel/main.js')).seekMedia(ms); await fetch('/agent/api/media/seek?ms=' + ms, { method: 'POST' }); });
  await expect.poll(async () => { const r = await read(); return !!r && r.word === first.word && Math.abs(r.el - (first.el + 150)) < 60; }, { timeout: 8000 }).toBe(true);
});

test('a small seek whose answer comes before the widget draws again still moves the fill', async ({ page }) => {
  await showLyrics(page, { style: 'sing' });
  const box = page.locator('.w-lyrics');
  await page.evaluate(() => fetch('/agent/api/media/pause', { method: 'POST' }));
  await expect(box).toHaveClass(/\brest\b/, { timeout: 5000 });
  const read = () => page.evaluate(() => {
    const e = document.querySelector('.w-lyrics .st .sw.now');
    return e && { word: e.textContent, el: parseFloat(e.style.getPropertyValue('--el')) };
  });
  await page.evaluate(() => fetch('/agent/api/media/seek?ms=9000', { method: 'POST' }));
  await expect.poll(async () => { const r = await read(); return !!r && r.word === 'beneath' && r.el > 100; }, { timeout: 8000 }).toBe(true);
  const first = await read();
  // the seek and the player's reading of it in one go, with no redraw between them
  await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    fetch('/agent/api/media/seek?ms=9150', { method: 'POST' });
    m.seekMedia(9150);
    m.applyState({ ...m.D.state, ts: Date.now(), media: { ...m.D.state.media, posMs: 9150, ageMs: 0 } });
  });
  await expect.poll(async () => { const r = await read(); return !!r && r.word === first.word && Math.abs(r.el - (first.el + 150)) < 60; }, { timeout: 4000 }).toBe(true);
});

test('a live recording of the song is looked up again, an album that arrives late is not', async ({ page }) => {
  await showLyrics(page, { style: 'sing' });
  await page.evaluate(() => {
    window.__lookups = 0; window.__rec = null;
    const original = window.fetch;
    window.fetch = async (input, init) => {
      const url = String(input.url || input);
      if (url.includes('/api/lyrics')) window.__lookups++;
      const res = await original(input, init);
      if (!window.__rec || !/\/api\/state\b/.test(url)) return res;
      const body = await res.clone().json();
      if (body.media) Object.assign(body.media, window.__rec);
      return new Response(JSON.stringify(body), { status: res.status, headers: { 'Content-Type': 'application/json' } });
    };
  });
  const lookups = () => page.evaluate(() => window.__lookups);
  await page.waitForTimeout(1500);
  const base = await lookups();
  // the same song, its album and length not known yet (they come later): nothing is looked up again, the lyrics stay
  await page.evaluate(() => { window.__rec = { album: '', durMs: 0 }; });
  await page.waitForTimeout(2500);
  expect(await lookups()).toBe(base);
  await expect(page.locator('.w-lyrics')).toHaveClass(/\bstaged\b/);
  // an album and a length that differ from the ones the song had: another recording of it (live, say), with its own lyrics
  await page.evaluate(() => { window.__rec = { album: 'Live at the Harbour', durMs: 301000 }; });
  await expect.poll(lookups, { timeout: 8000 }).toBeGreaterThan(base);
});

test('a fill that was frozen while the widget was out of sight goes on with the song, not behind it', async ({ page }) => {
  await showLyrics(page, { style: 'sing' });
  const read = () => page.evaluate(() => {
    const e = document.querySelector('.w-lyrics .st .sw.now');
    return e && { word: e.textContent, el: parseFloat(e.style.getPropertyValue('--el')), dur: parseFloat(e.style.getPropertyValue('--dur')) };
  });
  // the song goes on from the start of the first line; a word of the line with plenty of its time left is the one to watch
  await page.evaluate(() => fetch('/agent/api/media/seek?ms=7600', { method: 'POST' }));
  await expect.poll(async () => { const r = await read(); return !!r && r.dur - r.el > 400; }, { timeout: 8000, intervals: [30] }).toBe(true); // a short window: look often
  const first = await read();
  await page.evaluate(() => window.onAppPause(true)); // out of sight: the fill is frozen
  await page.waitForTimeout(160); // (the word is 0.7 s long: the song is still inside it when the app is back)
  await page.evaluate(() => window.onAppPause(false));
  // back inside the same word: its fill starts again where the song is now, not where it was frozen
  await expect.poll(async () => { const r = await read(); return !!r && r.word === first.word && r.el > first.el + 100; }, { timeout: 4000, intervals: [30] }).toBe(true);
});

