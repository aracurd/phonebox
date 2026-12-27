import { API, D, api, cfg, coverGlowColours, eInk, h, haptic, icon, idle, media, mediaPosMs, mediaRate, nightOn, pulseShown, scrollBehavior, seekMedia, t } from '../main.js';
import { W } from '../registry.js';
import { emptyHider } from './helpers.js';
import { LOOKS, createStage, paintColours } from './lyric-styles.js';

// ---------------------------------------------------------------- lyrics (LRCLIB, asked by the agent)

// a look is drawn this far ahead of the clock: the frame that shows a word comes a moment after the one that decides on it
const STAGE_LEAD_MS = 120;
const FILL_DRIFT_MS = 350; // the word that is filling is started again when the song's place is this far from where its fill has got to
const FALLBACK_COLOURS = ['#ff2fb3', '#8f3dff', '#ff5a7a']; // a song with no cover, or one that cannot be read

let gpu = null;
/**
 * Whether the page is drawn by a graphics chip. The Lyric styles move too much for software drawing (a web view without a GPU, a
 * browser with it switched off): there the widget stays the list. localStorage "pb.hw" = 1 or 0 decides it by hand (the UI tests, a
 * driver the check mistakes).
 */
export function hasGpu() {
  if (gpu !== null) return gpu;
  let forced = null;
  try { forced = localStorage.getItem('pb.hw'); } catch (_) { /* no storage */ }
  if (forced === '1' || forced === '0') return (gpu = forced === '1');
  gpu = false;
  try {
    const gl = document.createElement('canvas').getContext('webgl') || document.createElement('canvas').getContext('experimental-webgl');
    if (gl) {
      const info = gl.getExtension('WEBGL_debug_renderer_info');
      const name = info ? String(gl.getParameter(info.UNMASKED_RENDERER_WEBGL)) : '';
      gpu = !/swiftshader|llvmpipe|softpipe|software|basic render/i.test(name);
      const lose = gl.getExtension('WEBGL_lose_context');
      if (lose) lose.loseContext();
    }
  } catch (_) { /* no WebGL: no graphics chip to rely on */ }
  return gpu;
}

/**
 * Whether a Lyric style may be drawn at all: only with a graphics chip, and never with Graphics: Safe, the e-ink theme or reduced
 * motion (the looks are all movement). Otherwise the widget stays the list, whatever the option says.
 */
export function stylesAllowed() {
  // the cheap checks first, so a page that will not draw a look never tests for the graphics chip. E-ink is read from the settings
  // too: the page's own switch is thrown after the widgets are built
  if (eInk || cfg?.display?.eInk === true || document.documentElement.classList.contains('safe-gfx')) return false;
  try { if (matchMedia('(prefers-reduced-motion: reduce)').matches) return false; } catch (_) { /* no matchMedia: nothing to respect */ }
  return hasGpu();
}

/** Timed lyrics in LRC form ("[01:02.50] words") as [{ ms, text }] in time order; lines without a time are left out. */
export function parseLrc(text) {
  const lines = [];
  for (const raw of String(text || '').split(/\r?\n/)) {
    const lead = raw.match(/^\s*(?:\[\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?\]\s*)+/);
    if (!lead) continue;
    const stamps = [...lead[0].matchAll(/\[(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)\]/g)];
    const words = raw.slice(lead[0].length).trim();
    // a line sung twice carries two times: "[00:10.00][01:20.00] chorus"
    for (const m of stamps) lines.push({ ms: Math.round((+m[1] * 60 + parseFloat(m[2].replace(':', '.'))) * 1000), text: words });
  }
  return lines.sort((a, b) => a.ms - b.ms);
}

/** The index of the line being sung at `ms` (the last one that has started), or -1 before the first. */
export function lyricAt(lines, ms) {
  let lo = 0, hi = lines.length - 1, at = -1;
  while (lo <= hi) {
    const mid = (lo + hi) >> 1;
    if (lines[mid].ms <= ms) { at = mid; lo = mid + 1; } else hi = mid - 1;
  }
  return at;
}

// Scripts that join, stack or carry marks above and below their letters (Arabic, Hebrew, the Indic scripts, Thai, Lao, Khmer,
// Myanmar, Tibetan): tight spacing and line height, capitals and outlines spoil them, so the styles ease off for a line in one
const COMPLEX = /[\u0590-\u109f\u1700-\u17ff\u1b00-\u1bff\ua800-\ua8ff\ua900-\ua97f\uaa00-\uaadf\ufb1d-\ufdff\ufe70-\ufeff]/;
const RTL = /[\u0590-\u08ff\ufb1d-\ufdff\ufe70-\ufeff]/;
const LETTER = /[A-Za-z\u00c0-\u024f\u0370-\u058f\u0590-\u08ff\u0900-\u1fff\u3040-\u9fff\uac00-\ud7af\ufb1d-\ufdff\ufe70-\ufeff]/;
// no spaces between words: each letter (Chinese, Japanese) or a few syllables (Thai, Lao, Myanmar, Khmer) are the "words"
const KANJI = /[\u3040-\u30ff\u3400-\u9fff\uf900-\ufaff]/;
const SPACELESS = /[\u3040-\u30ff\u3400-\u9fff\uf900-\ufaff\u0e00-\u0eff\u1000-\u109f\u1780-\u17ff]/;
const MARK = /^[\p{M}\u200c\ufe0f\u{1f3fb}-\u{1f3ff}]$/u;
const VIRAMA = /^[\u094d\u09cd\u0a4d\u0acd\u0b4d\u0bcd\u0c4d\u0ccd\u0d4d\u0dca\u1039\u17d2\u0e3a]$/;
const LEADING = /^[\u0e40-\u0e44\u0ec0-\u0ec4]$/;

/** { rtl, complex } for a line: whether it reads from the right (by its first letter) and whether it needs the gentler type. */
export function scriptOf(text) {
  const s = String(text || '');
  const first = s.match(LETTER);
  return { rtl: !!first && RTL.test(first[0]), complex: COMPLEX.test(s) };
}

/** What a reader sees as one letter: a base with its marks, a conjunct joined by a virama, an emoji with its modifiers. Never cut apart. */
export function clusters(text) {
  const chars = Array.from(String(text || '')), out = [];
  for (let i = 0; i < chars.length; i++) {
    let c = chars[i];
    if (LEADING.test(c) && chars[i + 1]) c += chars[++i];
    for (;;) {
      const next = chars[i + 1];
      if (next === undefined) break;
      if (MARK.test(next)) {
        c += next; i++;
        if (VIRAMA.test(next) && chars[i + 1] && !/\s/.test(chars[i + 1])) c += chars[++i];
        continue;
      }
      if (next === '\u200d' && chars[i + 2]) { c += next + chars[i + 2]; i += 2; continue; }
      break;
    }
    out.push(c);
  }
  return out;
}

// the words of a run with no spaces, by the browser's own dictionary (or null where it has none)
function wordsOf(run) {
  try {
    if (typeof Intl === 'undefined' || typeof Intl.Segmenter !== 'function') return null;
    const parts = Array.from(new Intl.Segmenter(undefined, { granularity: 'word' }).segment(run), (x) => x.segment);
    return parts.length > 1 ? parts : null;
  } catch (_) { return null; }
}

/**
 * The words of a line as [{ text, glue }]: split at spaces, and a run with none (Chinese, Japanese, Thai, Lao, Myanmar, Khmer)
 * into letters or syllables. `glue` is true where no space belongs between a word and the next (inside such a run).
 */
export function splitWords(text) {
  const out = [];
  const flush = (parts) => parts.forEach((p, i) => out.push({ text: p, glue: i < parts.length - 1 }));
  for (const part of String(text || '').trim().split(/\s+/)) {
    if (!part) continue;
    const mine = [];
    const add = (w) => mine.push(w);
    if (!SPACELESS.test(part)) { out.push({ text: part, glue: false }); continue; }
    for (const run of part.match(new RegExp(`(?:${SPACELESS.source})+|(?:(?!${SPACELESS.source})[\\s\\S])+`, 'gu')) || [part]) {
      if (!SPACELESS.test(run)) {
        // marks and stops (、。 ! ?) belong to the word before them
        if (mine.length && /^[\p{P}\p{S}]+$/u.test(run)) mine[mine.length - 1] += run; else add(run);
        continue;
      }
      const size = KANJI.test(run) ? 1 : 3, cs = clusters(run);
      // Thai, Lao, Khmer, Myanmar: where the browser knows the words (Intl.Segmenter has a dictionary for them), cut at word
      // ends, joining the short ones to three syllables or more; elsewhere every three syllables
      const known = size > 1 && wordsOf(run);
      if (known) {
        let buf = '';
        for (const w of known) { buf += w; if (clusters(buf).length >= 3) { add(buf); buf = ''; } }
        if (buf) { if (mine.length) mine[mine.length - 1] += buf; else add(buf); }
        continue;
      }
      for (let i = 0; i < cs.length; i += size) {
        const chunk = cs.slice(i, i + size).join('');
        // a lone last syllable goes with the one before it
        if (size > 1 && i > 0 && cs.length - i === 1 && mine.length) mine[mine.length - 1] += chunk; else add(chunk);
      }
    }
    flush(mine);
  }
  return out;
}

/**
 * The words of a timed line, each with when it lights as a share (0 up to, not including, 1) of the time the line is
 * sung: a longer word takes longer. LRCLIB times lines, not words, so this is an even-handed estimate.
 */
export function lineWords(text) {
  const parts = splitWords(text);
  if (!parts.length) return [];
  const weights = parts.map((w) => clusters(w.text).length + 1);
  const total = weights.reduce((a, b) => a + b, 0);
  let before = 0;
  return parts.map((w, i) => { const at = before / total; before += weights[i]; return { text: w.text, glue: w.glue, at }; });
}

/**
 * How long line `i` is sung, in ms. LRCLIB gives when a line starts, not when it ends, so the length is guessed from the words
 * (about a tenth of a second a letter, a quarter for a Chinese or Japanese one) and kept inside the gap to the next line: a line
 * before an instrumental break is finished in its own time instead of being stretched over the whole break.
 */
export function lineSpanMs(lines, i) {
  const line = lines[i], next = lines[i + 1];
  const gap = next ? next.ms - line.ms : 4000;
  let est = 400;
  for (const c of clusters(line.text)) if (!/\s/.test(c)) est += KANJI.test(c) ? 240 : 95;
  return Math.min(Math.max(500, Math.min(est, 7000)), gap * 0.9);
}

/** Per-player timing offsets from lines like "Apple Music=1000" (ms) as a Map of lower-case player name → clamped ms. */
export function parsePlayerOffsets(list) {
  const map = new Map();
  for (const raw of Array.isArray(list) ? list : []) {
    const at = String(raw).lastIndexOf('=');
    const value = String(raw).slice(at + 1).trim();
    const ms = Number(value);
    // "Spotify=" (no value) is skipped, not read as 0: Number('') is 0 and would replace the general offset
    if (at < 1 || value === '' || !Number.isFinite(ms)) continue;
    map.set(String(raw).slice(0, at).trim().toLowerCase(), Math.max(-5000, Math.min(5000, Math.round(ms))));
  }
  return map;
}

/** A song's identity for lyric purposes (the agent only knows the computer's songs): app, title, artist, album, length. */
export function lyricKeyOf(m) {
  return (m?.title && !m.phone ? [m.app, m.title, m.artist, m.album, m.durMs].join('\n') : '');
}

/**
 * One widget's LRCLIB asking, shared by the Synced lyrics widget and the media widget's lyric line: the
 * track-key dedupe, the newest-request guard and the retry pause after a failure live here, once. `load(m)`
 * resolves to a snapshot { status, lines (timed), plain, instrumental, attempted }; when a newer load (or
 * invalidate()) supersedes it, the snapshot is whatever the fetcher holds then and `attempted` is false.
 */
export function createLyricFetcher(wq, lookupOn) {
  let track = '', gen = 0, loading = false, done = false, retryAt = 0, inflight = null;
  let status = 'idle', lines = [], plain = '', instrumental = false, source = null;
  const snapshot = (attempted) => ({ status, lines, plain, instrumental, source, attempted });
  const load = async (m) => {
    const key = lyricKeyOf(m);
    // the same song already being asked: await that one answer instead of returning the loading snapshot
    if (key && key === track && loading && inflight) return inflight;
    if (key === track && (done || Date.now() < retryAt)) return snapshot(false);
    track = key; lines = []; plain = ''; instrumental = false; done = false;
    if (!key) {   // no (computer) track any more: supersede a pending answer, it must not paint on the next track
      gen++; loading = false; retryAt = 0; inflight = null; status = 'idle';
      return snapshot(false);
    }
    if (!(typeof lookupOn === 'function' ? lookupOn() : lookupOn)) { status = 'off'; done = true; return snapshot(false); }
    const g = ++gen;
    loading = true; status = 'loading';
    inflight = (async () => {
      let res = null;
      try { res = await api(`/lyrics?${wq}`, 'GET', 20_000); } catch (_) { res = null; }
      if (g !== gen) return snapshot(false);   // a newer load (or invalidate) superseded this one
      loading = false; inflight = null;
      if (!res || typeof res !== 'object' || res.status === 'error') {
        status = 'error'; retryAt = Date.now() + 30_000;
        return snapshot(true);
      }
      status = res.status;
      instrumental = !!res.instrumental;
      plain = res.plain || '';
      source = res.source || null; // 'file': the user's own .lrc file (#669)
      lines = res.synced ? parseLrc(res.synced) : [];
      done = true;
      return snapshot(true);
    })();
    return inflight;
  };
  return {
    load,
    invalidate: () => { gen++; loading = false; inflight = null; },
    reset: () => {
      gen++; track = ''; loading = false; done = false; retryAt = 0; inflight = null;
      status = 'idle'; lines = []; plain = ''; instrumental = false;
    },
  };
}

/** The offset for the player named `app`: its own line when it has one, else the widget's general offset. */
export function offsetFor(perPlayer, app, general) {
  const own = perPlayer.get(String(app || '').trim().toLowerCase());
  return own === undefined ? general : own;
}

// Synced lyrics: the words of the song playing on the computer, the line being sung lit and kept in the middle. Timed
// lyrics follow the position; plain ones are shown as a page, and so are timed ones when the player reports no position
// (a note says why). The agent asks LRCLIB (free, no account) once per song, and only for a widget whose own "Look up
// lyrics on LRCLIB" is turned on (off by default): the phone names the widget, and the agent checks that widget's option.
W.lyrics = {
  needs: ['state', 'fast', 'media'],
  create(box, ctx) {
    const { o, page, w } = ctx;
    const hideWhenEmpty = emptyHider(ctx);
    const wq = 'widget=' + encodeURIComponent(`${page.id}/${w.id}`);
    const list = h('div', 'ly-list');
    const note = h('div', 'ly-note'), credit = h('div', 'ly-credit', 'LRCLIB');
    box.append(h('div', 'w-title', o.title || t('w.lyrics.title')), list, note, credit);
    const offset = Math.max(-5000, Math.min(5000, Number(o.offset) || 0)); // ms: a positive value shows the lines earlier
    const perPlayer = parsePlayerOffsets(o.playerOffsets); // a lead that depends on the player (Apple Music needs one, others don't)
    const plainToo = o.plain !== false;
    // Lyric style: the whole song as a list (as it always was), or one line at a time, or a stack of bubbles, with the sung
    // line's words landing one by one. Only timed lyrics with a position take a style; others stay a list or a page.
    let look = LOOKS.includes(o.style) && stylesAllowed() ? o.style : 'list';
    const noCover = () => ({ id: '', url: '', colours: null, state: 'none' }); // state: wait (looking for it), ok, none
    let cover = noCover();
    let stage = null, stageAt = -2, stageN = 0, stageFill = null, sizeW = 0, sizeH = 0, tickTimer = 0, haze = null;
    let destroyed = false, lastPos = -1, seekSeenAt = null, jumped = false, frozenFill = false, posLostAt = 0, coverTimer = 0, songNow = '', songAlbum = '', songDur = 0;
    let track = '', result = null, lines = [], rows = [], shown = -2, loading = false, retryAt = 0, timedShown = null, requestGen = 0;
    const trackKey = (m) => (m?.title && !m.phone ? [m.app, m.title, m.artist, m.album, m.durMs].join('\n') : ''); // the agent only knows the computer's songs
    // the same recording: an album or length that was not known yet is filled in later, one that is known and differs is another recording (live, studio)
    const sameRecording = (m) => {
      const album = m.album || '', dur = Number(m.durMs) || 0;
      return (!songAlbum || !album || songAlbum === album) && (!songDur || !dur || Math.abs(songDur - dur) < 3000);
    };
    const songKey = (m) => (m?.title && !m.phone ? [m.app, m.title, m.artist].join('\n') : ''); // the song itself: a length or album that arrives late is not a new song
    // a player that reports no timeline (no length) gives no position to follow, unless the agent says that it is right all the same
    const hasPosition = () => Number(media?.durMs) > 0 || media?.posKnown === true;
    const say = (text) => { note.textContent = text; note.hidden = !text; };
    const asPage = (texts) => texts.map((l) => h('div', 'ly-line' + (l.trim() ? '' : ' gap'), l.trim() || ' '));
    // no words to show (nothing playing, no lyrics found, instrumental, lookup off): settled answers only, so a song that is
    // still being looked up keeps the card as it was
    const settle = () => {
      if (track && (loading || !result)) return;
      const words = !!track && result?.status === 'ok' && (lines.length > 0 || (plainToo && !!result.plain));
      hideWhenEmpty(!words);
    };
    const paintWords = () => {
      rows = []; shown = -2; timedShown = null; seekable = null;
      stage = null; stageAt = -2; stageN = 0; stageFill = null; sizeW = 0; sizeH = 0; lastPos = -1;
      if (tickTimer) { clearTimeout(tickTimer); tickTimer = 0; }
      credit.hidden = o.lookup !== true || !!result?.source; // the user's own files or their own server
      box.classList.remove('timed', 'plain', 'staged', ...LOOKS.map((l) => 'lk-' + l));
      if (haze) { haze.remove(); haze = null; }
      if (!track) { list.replaceChildren(); say(t('w.lyrics.idle')); return; }
      if (loading || !result) { list.replaceChildren(); say(t('w.lyrics.loading')); return; }
      const s = result.status;
      if (s === 'off') { list.replaceChildren(); say(t('w.lyrics.off')); return; }
      // the agent found nothing to look up (a title that is all "(Official Video)", say): as with nothing playing
      if (s === 'idle') { list.replaceChildren(); say(t('w.lyrics.idle')); return; }
      // an error, or a status this version of the panel does not know
      if (s !== 'ok' && s !== 'notfound') { list.replaceChildren(); say(t('w.lyrics.error')); return; }
      if (s === 'notfound' || (s === 'ok' && !result.instrumental && !lines.length && !(plainToo && result.plain))) {
        list.replaceChildren(); say(t('w.lyrics.notFound')); return;
      }
      if (result.instrumental && !lines.length) { list.replaceChildren(); say(t('w.lyrics.instrumental')); return; }
      if (lines.length && hasPosition() && look !== 'list') {
        box.classList.add('timed', 'staged', 'lk-' + look);
        timedShown = true;
        // the cover's picture and colours are part of the first drawing: waiting a moment for them is better than drawing twice
        if (cover.state === 'wait') { list.replaceChildren(); say(t('w.lyrics.loading')); return; }
        paintColours(box, cover.colours);
        stage = createStage(look, {
          h, lines, center: look === 'sing' || look === 'neon',
          scriptOf: (i) => scriptOf(lines[i]?.text),
          wordsOf: (i) => { const l = lines[i], { ws, span } = timingOf(i); return ws.map((w) => ({ t: l.ms + w.at * span, text: w.text, glue: w.glue })); },
          colours: () => cover.colours || FALLBACK_COLOURS,
          art: () => cover.url, title: () => media?.title || '', artist: () => media?.artist || '',
          seek: (i) => seekLine(i), // does nothing while the player cannot be moved
        });
        stage.setSeekable(canSeek());
        list.replaceChildren(stage.el);
        if (look === 'scroll') {
          // behind the words: the cover itself, dimmed and drifting slowly
          haze = h('div', 'haze', h('i'));
          if (cover.url) haze.firstChild.style.backgroundImage = `url("${cover.url}")`; else haze.firstChild.style.background = `linear-gradient(120deg, ${(cover.colours || FALLBACK_COLOURS).join(', ')})`;
          box.insertBefore(haze, list);
          requestAnimationFrame(() => haze && haze.classList.add('on'));
        }
        say('');
        follow(true);
        return;
      }
      if (lines.length && hasPosition()) {
        box.classList.add('timed');
        timedShown = true;
        rows = lines.map((l) => h('div', 'ly-line' + (l.text ? '' : ' gap'), l.text || icon('music')));
        list.replaceChildren(...rows);
        say('');
        follow(true);
        return;
      }
      box.classList.add('plain');
      if (lines.length) {
        // timed lyrics, but nothing to time them with: the words as a page, and why they don't move
        timedShown = false;
        list.replaceChildren(...asPage(lines.map((l) => l.text)));
        say(t('w.lyrics.noPosition'));
      } else {
        list.replaceChildren(...asPage(String(result.plain).split(/\r?\n/)));
        say(t('w.lyrics.plain'));
      }
      list.scrollTop = 0;
    };
    // settle() first: a hidden widget has no layout, so the lines would be scrolled to the current one before it is on screen
    // and follow() would then remember that line as already shown
    const paint = () => { settle(); paintWords(); };
    // a tap on a line plays the song from that line (#744), when the computer's player lets the agent move its position
    const canSeek = () => !!(media && !media.phone && media.canSeek && Number(media.durMs) > 0 && trackKey(media) === track);
    const seekTo = (row) => seekLine(rows.indexOf(row));
    const seekLine = (i) => {
      if (i < 0 || !canSeek()) return;
      // the line is lit when the position plus the offset reaches it, so the song goes to its time minus the offset
      const ms = Math.round(Math.max(0, Math.min(Number(media.durMs), lines[i].ms - offsetFor(perPlayer, media.app, offset))));
      haptic();
      // like the media bar: the new position stays until the agent's next samples have caught up with it
      seekMedia(ms);
      api('/media/seek?ms=' + ms, 'POST').catch(() => {});
      follow(true);
    };
    list.addEventListener('click', (e) => seekTo(e.target.closest('.ly-line')));
    // a keyboard reaches the lines too: each is a button while the player can be moved
    list.addEventListener('keydown', (e) => {
      if ((e.key === 'Enter' || e.key === ' ') && e.target.classList?.contains('ly-line')) { e.preventDefault(); seekTo(e.target); }
    });
    let seekable = null;
    const markSeekable = () => {
      const on = canSeek();
      if (on === seekable) return;
      seekable = on;
      box.classList.toggle('seekable', on);
      if (stage) stage.setSeekable(on);
      // a line without words (a music gap) stays a tap target only: as a button it would have nothing to say
      for (const r of rows) {
        if (on && !r.classList.contains('gap')) { r.tabIndex = 0; r.setAttribute('role', 'button'); } else { r.removeAttribute('tabindex'); r.removeAttribute('role'); }
      }
    };
    // The cover of the computer's song, loaded here (a lyrics widget with no Now playing beside it has none on the page): read as a blob,
    // which the page may read for its colours wherever the agent is. The styles take its picture and colours.
    const settleCover = (mine) => { if (mine !== cover || mine.state !== 'wait') return; mine.state = 'none'; clearTimeout(coverTimer); paint(); };
    const resetCover = () => {
      if (cover.url) URL.revokeObjectURL(cover.url);
      clearTimeout(coverTimer);
      cover = noCover();
    };
    const loadCover = () => {
      if (look === 'list' || !media || media.phone || !trackKey(media)) return;
      const id = media.artId ? String(media.artId) : '';
      // a player that drops its picture for a moment keeps the one on screen; a new song starts over (resetCover)
      if (!id) {
        // the picture can arrive a moment after the title: wait for it, but not for long
        if (!cover.id && cover.state === 'none' && !cover.asked) { cover.asked = true; cover.state = 'wait'; const mine = cover; coverTimer = setTimeout(() => settleCover(mine), 1200); }
        return;
      }
      if (id === cover.id) return;
      if (cover.url) URL.revokeObjectURL(cover.url);
      clearTimeout(coverTimer);
      const mine = cover = { id, url: '', colours: null, state: 'wait', asked: true };
      coverTimer = setTimeout(() => settleCover(mine), 3500);
      fetch(`${API}/art?id=${encodeURIComponent(id)}`).then((r) => (r.ok ? r.blob() : null)).then((blob) => {
        if (destroyed || mine !== cover) return;
        if (!blob) { settleCover(mine); return; }
        mine.url = URL.createObjectURL(blob);
        const img = new Image();
        img.onload = () => {
          if (destroyed || mine !== cover) return;
          mine.colours = coverGlowColours(img); mine.state = 'ok';
          clearTimeout(coverTimer);
          paint();
        };
        img.onerror = () => settleCover(mine);
        img.src = mine.url;
      }).catch(() => settleCover(mine));
    };
    // ---- Lyric style: the stage draws the sung line, this timer tells it which line and which word. It wakes only when something
    // changes (the next word or line, or about eight times a second to breathe), never once a frame: the word's fill is a CSS animation.
    const timing = new WeakMap(); // per line: its words and how long it is sung, worked out once
    const timingOf = (i) => {
      const l = lines[i];
      let t = timing.get(l);
      if (!t) timing.set(l, t = { ws: lineWords(l.text), span: lineSpanMs(lines, i) });
      return t;
    };
    const wordsAtLine = (i, pos) => {
      const l = lines[i], { ws, span } = timingOf(i);
      let n = 0;
      ws.forEach((w) => { if (pos >= l.ms + w.at * span) n++; });
      return { n, ws, span };
    };
    // the player's position is an estimate that can wobble back a little: a line, once reached, is not given up for that
    const position = () => {
      let pos = mediaPosMs(media) + offsetFor(perPlayer, media.app, offset) + STAGE_LEAD_MS;
      // a seek, from here or from another widget, is a jump: the hold on the position (below) must not keep the old line
      if (media.seek && media.seek.at !== seekSeenAt) { seekSeenAt = media.seek.at; lastPos = -1; jumped = true; }
      if (media.playing && pos < lastPos && lastPos - pos < 1500) pos = lastPos;
      lastPos = pos;
      return pos;
    };
    const schedule = (ms) => { if (tickTimer) clearTimeout(tickTimer); tickTimer = setTimeout(tick, ms); };
    const tick = () => {
      tickTimer = 0;
      if (!stage || !media || !box.isConnected) return;
      // Nothing is drawn while nothing can be seen, the way the panel's other pulses rest: the screen is off or the app is behind
      // another (idle), the night screen is up, the widget is on another page (the pages sit side by side) or in a Smart Stack card that
      // is not the one on top. Its endless animations stop too (the rest class), as does the word that is filling while the song is paused.
      const seen = !idle() && !nightOn && pulseShown(box);
      box.classList.toggle('rest', !seen || !media.playing);
      if (!seen) { if (stageFill && stageFill.playing) frozenFill = true; if (media.playing && !idle() && !nightOn) schedule(1000); return; } // looked at again in a second, or at the next update
      const pos = position();
      const at = lyricAt(lines, pos);
      let n = 0, fill = null, nextAt = lines[at + 1] ? lines[at + 1].ms : Infinity;
      if (at >= 0 && lines[at].text) {
        const w = wordsAtLine(at, pos), l = lines[at];
        n = w.n;
        if (n > 0) {
          const start = l.ms + w.ws[n - 1].at * w.span;
          const end = n < w.ws.length ? l.ms + w.ws[n].at * w.span : l.ms + w.span;
          const dur = Math.max(150, Math.min(end, start + 1600) - start);
          // the fill runs on the wall clock, the lines on the song's: at twice the speed a word is sung in half the time
          const rate = mediaRate(media);
          fill = { dur: Math.round(dur / rate), el: Math.round(Math.max(0, Math.min(dur, pos - start)) / rate) };
        }
        if (n < w.ws.length) nextAt = l.ms + w.ws[n].at * w.span;
      }
      markSeekable();
      // the fill runs by itself once started: a seek or a change of speed inside the word that is filling has to start it again
      const now = performance.now();
      const moved = !!(fill && stageFill && (jumped || frozenFill || fill.dur !== stageFill.dur
        || Math.abs(fill.el - Math.min(stageFill.dur, stageFill.el + (stageFill.playing ? now - stageFill.t : 0))) > FILL_DRIFT_MS)); // a fill that is done stays done
      jumped = frozenFill = false; // (a seek is a jump, however small: the fill starts again at its new place; so is the first look after the fill was frozen off screen)
      let started = true;
      if (at !== stageAt) { stageAt = at; stageN = n; stage.build(at, n, fill); }
      else if (n !== stageN) { stageN = n; stage.setSung(n, fill); }
      else if (moved) stage.setSung(n, fill, true);
      else started = !stageFill;
      if (!fill) stageFill = null; else if (started) stageFill = { ...fill, t: now, playing: !!media.playing };
      if (media.playing && !document.hidden) schedule(Math.max(4, Math.min(120, (nextAt - pos) / mediaRate(media)))); // wakes at the word, not a tick after it
    };
    const onVisible = () => { if (!document.hidden && stage && !tickTimer) schedule(0); };
    document.addEventListener('visibilitychange', onVisible);
    const followStage = (jump) => {
      if (!media || !stage) return;
      if (jump) stageAt = -2;
      // the styles are drawn for a big screen: a smaller widget scales its type down
      const bw = box.clientWidth, bh = box.clientHeight;
      if (bw !== sizeW || bh !== sizeH) {
        sizeW = bw; sizeH = bh;
        const ls = Math.max(0.5, Math.min(1, bw / 480, bh / 260)).toFixed(2);
        box.style.setProperty('--ls', ls); box.style.setProperty('--lsb', ls);
        stage.resize();
      }
      schedule(0);
    };
    const follow = (jump = false) => {
      if (stage) { followStage(jump); return; }
      if (!rows.length || !media) return;
      markSeekable();
      const pos = mediaPosMs(media) + offsetFor(perPlayer, media.app, offset);
      const at = lyricAt(lines, pos);
      if (at === shown && !jump) return;
      shown = at;
      rows.forEach((r, i) => { r.classList.toggle('now', i === at); r.classList.toggle('past', i < at); });
      const el = rows[Math.max(0, at)];
      const top = el.offsetTop - list.clientHeight / 2 + el.offsetHeight / 2;
      if (jump) list.scrollTop = top; else list.scrollTo?.({ top, behavior: scrollBehavior() });
    };
    // LRCLIB is asked only with this widget's own option; the computer's lyrics folder (#669) needs none
    const mayAsk = () => o.lookup === true || cfg.lyrics?.files === true;
    const fetcher = createLyricFetcher(wq, mayAsk);
    const fetchFor = async (key) => {
      // only the newest request counts: after A → B → A, the first request for A must not overwrite the second's answer
      const gen = ++requestGen;
      // each widget keeps to its own option, even when another one on the page has the lookup on
      if (!mayAsk()) { loading = false; result = { status: 'off' }; lines = []; paint(); return; }
      loading = true; result = null; lines = []; paint();
      const snap = await fetcher.load(media);
      if (gen !== requestGen || key !== track) return; // a newer request (or another song) is under way
      loading = false;
      result = { status: snap.status, plain: snap.plain, instrumental: snap.instrumental, source: snap.source };
      if (snap.status === 'error' && snap.attempted) retryAt = Date.now() + 30_000;
      lines = snap.lines;
      paint();
    };
    paint(); // nothing playing yet: the idle note until the first update brings a track
    let files = cfg.lyrics?.files === true;
    return {
      update(kind) {
        // a setting that came after the widget was built (Reduced motion, the e-ink theme, Graphics: Safe) takes the look away: the list
        if (look !== 'list' && !stylesAllowed()) { look = 'list'; resetCover(); paint(); return; }
        const key = trackKey(media);
        // a lyrics folder was chosen or removed in Settings: this song is asked again
        if (files !== (cfg.lyrics?.files === true)) { files = !files; fetcher.reset(); if (key && key === track) { fetchFor(key); return; } }
        if (key !== track) {
          // the same song with a length or album that arrived late: the lyrics on screen stay (a new fetch would blank them for a moment)
          if (look !== 'list' && key && track && songKey(media) === songNow && sameRecording(media) && result?.status === 'ok') {
            track = key; songAlbum = songAlbum || media.album || ''; songDur = songDur || Number(media.durMs) || 0; loadCover();
            if (timedShown !== true && hasPosition()) paint(); else follow(); // a position that came late turns the page into the timed look at once; one that is lost keeps the look
            return;
          }
          track = key; songNow = songKey(media); songAlbum = media?.album || ''; songDur = Number(media?.durMs) || 0;
          resetCover();
          loadCover();
          // clear the previous song's lines before awaiting this song's lookup (fetchFor clears again, for its
          // retry path): while the answer is in flight nothing of the old song may be repainted at the new position
          result = null; lines = []; loading = false;
          // reset the fetcher on idle so the same track coming back later (e.g. after the miss window) is looked up again
          if (!key) { requestGen++; retryAt = 0; fetcher.reset(); }
          paint();
          if (key) fetchFor(key);
          return;
        }
        loadCover();
        if (key && result?.status === 'error' && !loading && Date.now() > retryAt) { fetchFor(key); return; }
        // the player started or stopped reporting a position: follow the lines, or show them as a page. A look that is drawn keeps
        // going through a moment without one (a player's length can flicker), so it does not flash between the two
        if (timedShown !== null && timedShown !== hasPosition()) {
          if (timedShown === true && stage) {
            if (!posLostAt) posLostAt = Date.now();
            if (Date.now() - posLostAt < 4000) { follow(); return; }
          }
          posLostAt = 0; paint(); return;
        }
        posLostAt = 0;
        if (kind === 'fast' || kind === 'state') follow();
      },
      destroy() { destroyed = true; if (tickTimer) clearTimeout(tickTimer); tickTimer = 0; document.removeEventListener('visibilitychange', onVisible); resetCover(); },
    };
  },
};
