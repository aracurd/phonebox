// The Pet widget's screen face (the "look" option set to "screen"): the whole box is a small screen with a face on it,
// for a panel that is the face of a robot or a desk toy. It fills its box edge to edge, so on a full page (or with "Fill
// the screen") the device itself becomes the face. The mood comes from pet-mood.js like the slime's, the voice from
// pet-voice.js; only the drawing is its own. Drawn as one SVG whose attributes change every frame, and only while the
// widget is really on screen.
import { D, I18n, curPage, eInk, haptic, idle, pages, playSound } from '../main.js';
import { babbles, petMood, readSignals } from './pet-mood.js';
import { babblePlan, playPlan, touchPlan } from './pet-voice.js';
import { fullScreen } from './pet-full.js';
import { easing, petLoop, writer } from './pet-loop.js';
import { watchSpectrum } from './spectrum.js';

const HEX = /^#[0-9a-f]{6}$/i;
export const SCREEN_COLOR = '#f3e5b1';
export const FACE_COLOR = '#2b2a33';
const WARM = '#ff8a5c';   // what the screen leans towards when the computer is uncomfortable
const BLUSH = '#ff8fa3';
const DROP = '#4a90c8';
const reducedMotion = typeof matchMedia === 'function' ? matchMedia('(prefers-reduced-motion: reduce)') : { matches: false };

// Each face as numbers the drawing eases towards, so one face melts into the next. arc: 0 open capsule eyes, +1 happy
// arcs, -1 closed (asleep). browTilt: + = cross (inner ends down), - = worried. The fades (sweat, tear, zzz, blush) are 0–1.
const BASE = { eyeH: 1, arc: 0, mouthW: 1, open: 0.12, smile: 0.6, brow: 0, browTilt: 0, browLift: 0,
  sweat: 0, tear: 0, zzz: 0, blush: 0, jitter: 0, bob: 0, warm: 0, sing: 0, lookY: 0 };
export const SCREEN_FACES = {
  idle: {},
  happy: { arc: 1, smile: 1, open: 0.5, mouthW: 1.25, blush: 0.6 },
  love: { arc: 1, smile: 0.9, open: 0.3, blush: 1 },
  surprised: { eyeH: 1.25, open: 1, mouthW: 0.55, smile: 0, brow: 1, browLift: 1 },
  sad: { eyeH: 0.85, smile: -0.7, brow: 1, browTilt: -1, tear: 1, lookY: 0.4 },
  angry: { eyeH: 0.7, smile: -0.5, open: 0.2, brow: 1, browTilt: 1, jitter: 0.6 },
  sleepy: { arc: -1, open: 0.15, mouthW: 0.4, smile: 0, zzz: 1, lookY: 0.3 },
  focused: { eyeH: 0.55, smile: 0, mouthW: 0.6, brow: 1, browTilt: 0.4, lookY: 0.4 },
  hot: { eyeH: 0.85, smile: -0.35, open: 0.3, brow: 1, browTilt: -0.8, sweat: 1, jitter: 0.35, warm: 1 },
  // something plays: happy eyes, a little bob, and the mouth sings along
  headphones: { arc: 1, smile: 0.3, open: 0.25, mouthW: 0.7, bob: 1, sing: 1 },
};
const face = (mood) => ({ ...BASE, ...(SCREEN_FACES[mood] || {}) });

// Short expressions it pulls now and then while nothing is going on, over its face: each blends in, holds and blends out
// over ms. face: what the face's numbers go to; eyes: per eye (left, right), arc for that eye and lift for its brow;
// look: where it looks meanwhile; shake: a little giggle.
export const SCREEN_QUIRKS = {
  wink: { ms: 1100, face: { smile: 1, open: 0.3 }, eyes: [{}, { arc: 1 }] },
  curious: { ms: 2800, face: { open: 0.35, mouthW: 0.45, smile: 0 }, eyes: [{ lift: 1 }, {}], look: [0.7, -0.3] },
  yawn: { ms: 2600, face: { open: 1.5, mouthW: 0.6, smile: -0.2, eyeH: 0.35, brow: 0.6, browLift: 0.6 } },
  whistle: { ms: 3200, face: { open: 0.55, mouthW: 0.32, smile: 0, brow: 0.5, browLift: 0.4 }, look: [0, -0.8] },
  giggle: { ms: 1700, face: { arc: 1, smile: 1, open: 0.6, mouthW: 1.2, blush: 0.7 }, shake: 1 },
  sideEye: { ms: 2800, face: { eyeH: 0.5, smile: -0.3, mouthW: 0.6, open: 0.1, brow: 1, browTilt: 0.4 }, look: [1, 0.1] },
  starstruck: { ms: 2200, face: { eyeH: 1.3, open: 0.8, mouthW: 0.8, smile: 0.8, brow: 1, browLift: 1, blush: 0.4 } },
  pout: { ms: 2400, face: { mouthW: 0.45, open: 0.2, smile: -0.6, brow: 1, browTilt: -0.5, eyeH: 0.85 }, look: [-0.6, 0.3] },
};
const QUIRK_NAMES = Object.keys(SCREEN_QUIRKS);

/** How strongly a quirk shows (0–1) [elapsed] ms into its [ms]: a quarter second in, held, a third of a second out. */
export function quirkLevel(ms, elapsed) {
  if (!(elapsed >= 0) || elapsed >= ms) return 0;
  return Math.max(0, Math.min(1, elapsed / 250, (ms - elapsed) / 350));
}

// a fixed template: nothing from settings, the agent or the network is put in as markup, only through setAttribute
const TEMPLATE = `<svg class="pet-screen" role="button" tabindex="0" preserveAspectRatio="none">
<rect class="ps-bg" x="0" y="0"/>
<ellipse class="ps-blush" opacity="0"/><ellipse class="ps-blush" opacity="0"/>
<g class="ps-eye"><ellipse class="ps-eyeball"/><circle class="ps-glint" fill="#fff"/><path class="ps-arc" fill="none" stroke-linecap="round"/></g>
<g class="ps-eye"><ellipse class="ps-eyeball"/><circle class="ps-glint" fill="#fff"/><path class="ps-arc" fill="none" stroke-linecap="round"/></g>
<path class="ps-brow" stroke-linecap="round" fill="none"/><path class="ps-brow" stroke-linecap="round" fill="none"/>
<path class="ps-mouth" stroke-linejoin="round"/>
<path class="ps-tear" opacity="0"/><path class="ps-sweat" opacity="0"/>
<text class="ps-zzz" opacity="0">z</text></svg>`;

/** '#rrggbb' mixed towards '#rrggbb' by f (0–1), as 'rgb(…)'. */
function mix(a, b, f) {
  const x = parseInt(a.slice(1), 16), y = parseInt(b.slice(1), 16);
  const c = (s) => Math.round(((x >> s) & 255) + ((((y >> s) & 255) - ((x >> s) & 255)) * f));
  return `rgb(${c(16)},${c(8)},${c(0)})`;
}

const f1 = (v) => v.toFixed(1);

/**
 * How loud a spectrum frame is (0–1), for the mouth: the agent's 48 bands of 0–100 (spectrum.js), the lower half (voice
 * and beat) counting twice the upper. Real music rarely fills every band, hence the gain.
 */
export function loudness(bands) {
  if (!Array.isArray(bands) || !bands.length) return 0;
  const mean = (from, to) => {
    let sum = 0, n = 0;
    for (let i = from; i < Math.min(to, bands.length); i++) { const v = Number(bands[i]); sum += Number.isFinite(v) ? v : 0; n++; }
    return n ? sum / n : 0;
  };
  const v = ((2 * mean(0, 24) + mean(24, 48)) / 3 / 100) * 1.5;
  return Math.max(0, Math.min(1, v));
}

const HEARD_MS = 1000;   // without a spectrum frame for this long, it sings on its own

/**
 * The screen face in [box]. [opts] are petOptions(o); [rawSignals] reads what the panel knows (pet.js). Returns what the
 * panel needs from a widget: { needs, update }.
 */
export function screenPet(box, { o, page, w, opts, rawSignals }) {
  const screen = HEX.test(o.screenColor || '') ? o.screenColor : SCREEN_COLOR;
  const ink = HEX.test(o.faceColor || '') ? o.faceColor : FACE_COLOR;
  box.classList.add('pet-screen-box');
  box.insertAdjacentHTML('beforeend', TEMPLATE);
  const svg = box.querySelector('.pet-screen');
  const full = fullScreen(box, svg, `${page?.id}:${w?.id}`);
  svg.setAttribute('aria-label', I18n?.tc?.('Pet') ?? 'Pet');
  const q = (s) => svg.querySelector(s), qa = (s) => [...svg.querySelectorAll(s)];
  const bg = q('.ps-bg');
  bg.setAttribute('fill', screen);
  const eyes = qa('.ps-eye').map((g) => ({ ball: g.querySelector('.ps-eyeball'), glint: g.querySelector('.ps-glint'), arc: g.querySelector('.ps-arc') }));
  for (const e of eyes) { e.ball.setAttribute('fill', ink); e.arc.setAttribute('stroke', ink); }
  const brows = qa('.ps-brow'), blush = qa('.ps-blush');
  for (const b of brows) b.setAttribute('stroke', ink);
  for (const b of blush) b.setAttribute('fill', BLUSH);
  const mouth = q('.ps-mouth'), tear = q('.ps-tear'), sweat = q('.ps-sweat'), zzz = q('.ps-zzz');
  mouth.setAttribute('fill', ink);
  mouth.setAttribute('stroke', ink);
  tear.setAttribute('fill', DROP);
  sweat.setAttribute('fill', DROP);
  zzz.setAttribute('fill', ink);

  // ---- the box's size: the face is laid out in its own pixels, so it is never letterboxed
  // sized: until the first real measurement the 100x100 here is only a fallback for draw(), and the screen's
  // own rectangle has no size yet, so a box that measures exactly 100x100 must not be taken for "no change"
  let W = 100, H = 100, sized = false;
  const measure = () => {
    const w = Math.round(svg.clientWidth || box.clientWidth), h = Math.round(svg.clientHeight || box.clientHeight);
    if (!(w > 0 && h > 0) || (sized && w === W && h === H)) return false;
    sized = true;
    W = w; H = h;
    svg.setAttribute('viewBox', `0 0 ${W} ${H}`);
    bg.setAttribute('width', W); bg.setAttribute('height', H);
    return true;
  };

  // ---- mood (as the slime: pet.js)
  const born = Date.now();
  let memory = null, signals = {}, mood = 'idle', reason = 'free';
  let touchAt = 0, touchMood = 'happy', activeAt = born, freeMood = 'idle', freeUntil = born + 12_000;
  let babbledAt = 0, bloopedAt = 0, heard = 'free', due = null, seenAt = 0, wasOnScreen = null;
  // full screen, it is on screen whichever page is current (pet-full.js)
  const shows = () => !idle() && !document.body.classList.contains('night') && box.isConnected
    && (full.on() || (pages[curPage] === page && !box.closest('.stack-item:not(.active)')));
  const voice = (plan) => {
    if (opts.sound && box.isConnected) playSound((ctx, lead) => (box.isConnected && shows() ? playPlan(ctx, plan, opts.soundVolume, lead) : 0));
  };
  const decide = () => {
    const now = Date.now();
    if (now >= freeUntil) {
      const pool = ['idle', 'idle', 'idle', 'happy', 'love'];
      freeMood = pool[Math.floor(Math.random() * pool.length)];
      freeUntil = now + 10_000 + Math.random() * 20_000;
    }
    const r = petMood({ ...signals, touchAt, touchMood, activeAt, freeMood }, opts, now);
    if (r.reason !== 'free' && r.reason !== 'sleep' && r.reason !== 'touch') activeAt = now;
    const changed = r.mood !== mood || r.reason !== reason;
    const under = r.reason === 'touch' ? petMood({ ...signals, touchAt: 0, activeAt, freeMood }, opts, now).reason : r.reason;
    const onScreen = shows();
    if (onScreen && wasOnScreen === false) seenAt = now;
    wasOnScreen = onScreen;
    const followed = onScreen && now - seenAt < 2500;
    if (onScreen) seenAt = now;
    if (under !== heard) {
      due = now - born > 3000 && followed && babbles(heard, under, opts, babbledAt, now) ? under : null;
      heard = under;
    }
    if (due && r.reason !== 'touch') {
      if (due === r.reason && shows()) { babbledAt = now; voice(babblePlan(r.mood, now)); }
      due = null;
    }
    if (r.mood === 'sleepy' && mood !== 'sleepy' && !still()) startQuirk('yawn', now);
    mood = r.mood;
    reason = r.reason;
    box.dataset.mood = mood;
    box.dataset.reason = reason;
    if (changed) kick(true);
  };
  const read = () => {
    const r = readSignals(rawSignals(opts), memory);
    memory = r.memory;
    signals = r.signals;
    decide();
  };

  // ---- motion: blinks, slow glances when nothing else holds the eyes, a bounce on a tap
  let blink = 0, nextBlink = 1.5, lookX = 0, lookY = 0, gazeX = 0, gazeY = 0, gazeUntil = 0, glanceAt = 0, bounce = 0;
  const cur = face('idle');
  let warmShown = -1;
  // the quirk on now ({ name, at }) and when the next one may come: the first soon, then every 8–25 s
  let quirk = null, nextQuirkAt = born + 3000 + Math.random() * 5000;
  const startQuirk = (name, now) => { quirk = { name, at: now }; box.dataset.quirk = name; };
  const still = () => eInk || reducedMotion.matches;
  box.dataset.still = still() ? '1' : '0';

  const put = writer();
  // something quick goes on: a blink, a bounce, a finger on it, a quirk, a face that trembles, or one face turning into another. Not singing:
  // the loudness it follows comes no more often than the calm rate draws
  const lively = () => blink > 0 || nextBlink < 0.05 || bounce > 0 || quirk !== null || cur.jitter > 0.02 || Date.now() < gazeUntil
    || easing(cur, face(mood));

  const draw = (t, dt) => {
    const moving = !still();
    const target = face(mood);
    const k = moving ? Math.min(1, dt * 7) : 1;
    for (const key in cur) cur[key] += (target[key] - cur[key]) * k;
    const now = Date.now();

    if (moving) {
      nextBlink -= dt;
      if (nextBlink < 0) { blink = 1; nextBlink = 2 + Math.random() * 3; }
      blink = Math.max(0, blink - dt * 7);
      bounce = Math.max(0, bounce - dt * 3);
      // idle glances: a new spot every 6–20 s, eased slowly so it reads as a look, not a twitch
      if (now >= glanceAt) {
        const resting = Math.random() < 0.35;
        gazeX = resting ? 0 : (Math.random() * 2 - 1) * 0.9;
        gazeY = resting ? 0 : (Math.random() * 2 - 1) * 0.5;
        glanceAt = now + 6000 + Math.random() * 14_000;
      }
    } else { blink = 0; bounce = 0; }

    // quirks only while it is idle and on its own: anything the computer does, or a tap, wins at once
    const calm = reason === 'free' && (mood === 'idle' || mood === 'happy' || mood === 'love');
    // the yawn it starts as it falls asleep may finish while it is already asleep
    const keep = calm || (quirk?.name === 'yawn' && mood === 'sleepy');
    if (quirk && (!moving || !keep || now - quirk.at >= SCREEN_QUIRKS[quirk.name].ms)) { quirk = null; box.dataset.quirk = ''; }
    if (!quirk && moving && calm && now >= nextQuirkAt) {
      // long quiet makes a yawn likelier, as sleep comes nearer
      const sleepy = now - activeAt > opts.sleepAfterMs / 2 && Math.random() < 0.5;
      startQuirk(sleepy ? 'yawn' : QUIRK_NAMES[Math.floor(Math.random() * QUIRK_NAMES.length)], now);
      nextQuirkAt = now + 8000 + Math.random() * 17_000;
    }
    const qd = quirk ? SCREEN_QUIRKS[quirk.name] : null, ql = qd ? quirkLevel(qd.ms, now - quirk.at) : 0;
    const c = { ...cur };
    if (qd) for (const key in qd.face) c[key] = cur[key] + (qd.face[key] - cur[key]) * ql;

    const free = reason === 'free' || reason === 'touch';
    let gx = now < gazeUntil || free ? gazeX : 0, gy = now < gazeUntil || free ? gazeY : c.lookY;
    if (qd?.look && now >= gazeUntil) { gx = qd.look[0]; gy = qd.look[1]; }
    const lk = moving ? Math.min(1, dt * (now < gazeUntil ? 6 : 1.6)) : 1;
    lookX += (gx - lookX) * lk; lookY += (gy - lookY) * lk;

    // the face scales with the shorter side, so it fits the square and stays centred on a wide screen
    const u = Math.min(W, H) / 100;
    const jit = moving ? Math.sin(t * 40) * 0.7 * u * c.jitter : 0;
    const bob = moving ? Math.sin(t * 5.2) * 2 * u * c.bob : 0;
    const shake = moving && qd?.shake ? Math.sin(t * 20) * 1.5 * u * ql : 0;
    const cx = W / 2 + jit, cy = H / 2 + bob + shake - bounce * 4 * u;

    if (Math.abs(c.warm - warmShown) > 0.01) { warmShown = c.warm; put(bg, 'fill', c.warm > 0.01 ? mix(screen, WARM, 0.12 * c.warm) : screen); }

    const shut = 1 - Math.sin(blink * Math.PI);
    eyes.forEach((e, i) => {
      const side = i ? 1 : -1, ex = cx + side * 26 * u + lookX * 6 * u, ey = cy - 8 * u + lookY * 4 * u;
      const own = qd?.eyes?.[i] || {};
      const arc = own.arc === undefined ? c.arc : c.arc + (own.arc - c.arc) * ql;
      const open = 1 - Math.min(1, Math.abs(arc));
      const ry = Math.max(0.3, 11.5 * u * c.eyeH * shut * open);
      put(e.ball, 'cx', f1(ex)); put(e.ball, 'cy', f1(ey));
      put(e.ball, 'rx', f1(7.5 * u)); put(e.ball, 'ry', f1(ry));
      // the eye fades out as it becomes an arc: a flattened eyeball would show as a line under the arc
      put(e.ball, 'opacity', open.toFixed(2));
      put(e.glint, 'cx', f1(ex + 2.6 * u)); put(e.glint, 'cy', f1(ey - ry * 0.45));
      put(e.glint, 'r', ry > 4 * u ? f1(2.4 * u) : '0');
      const up = Math.max(0, arc), down = Math.max(0, -arc);
      const y0 = ey + 3 * u * up, cyArc = ey - 12 * u * up + 8 * u * down;
      if (Math.abs(arc) >= 0.005) put(e.arc, 'd', `M${f1(ex - 8 * u)},${f1(y0)} Q${f1(ex)},${f1(cyArc)} ${f1(ex + 8 * u)},${f1(y0)}`);
      put(e.arc, 'stroke-width', f1(3.4 * u));
      put(e.arc, 'opacity', Math.min(1, Math.abs(arc) * 1.4).toFixed(2));
      const lift = (own.lift || 0) * ql;
      const by = ey - 17 * u - (c.browLift + lift) * 5 * u, tilt = c.browTilt * 4 * u * -side;
      if (Math.max(c.brow, lift) >= 0.005) put(brows[i], 'd', `M${f1(ex - 7 * u)},${f1(by - tilt / 2)} L${f1(ex + 7 * u)},${f1(by + tilt / 2)}`);
      put(brows[i], 'stroke-width', f1(3 * u));
      put(brows[i], 'opacity', Math.max(c.brow, lift).toFixed(2));
      if (c.blush >= 0.005) { put(blush[i], 'cx', f1(ex + side * 4 * u)); put(blush[i], 'cy', f1(ey + 13 * u)); }
      put(blush[i], 'rx', f1(6 * u)); put(blush[i], 'ry', f1(3 * u));
      put(blush[i], 'opacity', (c.blush * 0.55).toFixed(2));
    });

    const mx = cx + lookX * 3 * u, my = cy + 20 * u, w = 10 * u * c.mouthW, s = c.smile * 5 * u;
    const o = mouthOpen(c, t, moving, dt) * 9 * u;
    put(mouth, 'stroke-width', f1(3 * u));
    put(mouth, 'd', `M${f1(mx - w)},${f1(my - s * 0.4)} Q${f1(mx)},${f1(my + s * 0.6)} ${f1(mx + w)},${f1(my - s * 0.4)} Q${f1(mx)},${f1(my + s * 0.6 + o * 1.6)} ${f1(mx - w)},${f1(my - s * 0.4)}Z`);

    const drop = (el, x, y, fade, p) => {
      put(el, 'opacity', (fade * (1 - p)).toFixed(2));
      put(el, 'd', fade < 0.05 ? '' : `M${f1(x)},${f1(y - 4 * u)} Q${f1(x + 3.5 * u)},${f1(y + 2 * u)} ${f1(x)},${f1(y + 4 * u)} Q${f1(x - 3.5 * u)},${f1(y + 2 * u)} ${f1(x)},${f1(y - 4 * u)}Z`);
    };
    const tp = moving ? (t * 0.7) % 1 : 0.3, sp = moving ? (t * 0.9) % 1 : 0.3;
    drop(tear, cx - 30 * u, cy + 2 * u + tp * 18 * u, c.tear, tp);
    drop(sweat, cx + 42 * u, cy - 30 * u + sp * 18 * u, c.sweat, sp);
    const zp = moving ? (t * 0.5) % 1 : 0.3;
    // text: moving it makes the browser lay out the page, so only while it can be seen
    if (c.zzz >= 0.005) {
      put(zzz, 'x', f1(cx + 34 * u + zp * 8 * u));
      put(zzz, 'y', f1(cy - 24 * u - zp * 14 * u));
      put(zzz, 'font-size', f1((7 + zp * 6) * u));
    }
    put(zzz, 'opacity', (c.zzz * (1 - zp)).toFixed(2));
  };

  // how far the mouth is open (0–1): the face's own opening, and while it sings, the music's loudness (eased: it opens
  // quickly on a beat and closes slowly), or a gentle sing-song where no spectrum arrives (no capture on that computer)
  // The frames come from spectrum.js, which keeps the latest in D from the live stream or its polling fallback; the
  // watcher entry keeps the agent capturing while this face is on screen, by its own rule (full screen: any page).
  let level = 0;
  const unwatch = opts.reactMusic ? watchSpectrum(box, page, () => shows()) : null;
  const mouthOpen = (c, t, moving, dt) => {
    if (c.sing < 0.01) return c.open;
    const live = Array.isArray(D.spectrum) && Date.now() - (D.spectrumAt || 0) < HEARD_MS;
    const want = live ? loudness(D.spectrum) : moving ? 0.25 + 0.55 * (0.5 + 0.5 * Math.sin(t * 2.4 * Math.PI * 2)) : 0.4;
    if (!moving) level = want;
    else level += (want - level) * (1 - Math.exp(-dt / (want > level ? 0.05 : 0.25)));
    return c.open * (1 - c.sing) + c.sing * (0.08 + 0.92 * level);
  };

  // ---- the loop (as the slime's): only while the widget is really visible
  const kick = petLoop({ box, shows, still, lively, draw });
  const resized = () => { if (measure()) { draw(0, 0); kick(true); } };
  const ro = typeof ResizeObserver === 'function' ? new ResizeObserver(resized) : null;
  if (ro) ro.observe(svg);
  window.addEventListener('resize', resized);
  const watch = setInterval(() => {
    if (box.isConnected) { kick(); return; }
    clearInterval(watch);
    full.release();
    if (ro) ro.disconnect();
    window.removeEventListener('resize', resized);
    if (unwatch) unwatch();
  }, 1000);

  // ---- touch: a bounce, a face, and the eyes look at the finger
  const gazeAt = (e) => {
    const r = svg.getBoundingClientRect();
    if (!r.width || !r.height) return;
    gazeX = Math.max(-1, Math.min(1, ((e.clientX - r.left) / r.width - 0.5) * 2));
    gazeY = Math.max(-1, Math.min(1, ((e.clientY - r.top) / r.height - 0.5) * 2));
    gazeUntil = Date.now() + 1200;
  };
  const poke = () => {
    haptic();
    bounce = 1;
    const r = Math.random();
    touchMood = mood === 'sleepy' ? 'surprised' : r < 0.5 ? 'happy' : r < 0.8 ? 'love' : 'surprised';
    touchAt = Date.now();
    decide();
    kick(true);
    if (touchAt - bloopedAt > 150) { bloopedAt = touchAt; voice(touchPlan(touchMood)); }
  };
  // A tap pulls a face at once (pointerdown); filling the screen waits for the click, so a swipe that starts on the pet
  // still turns the page and the tap that shrinks it back is not clicked again on what is underneath.
  const grow = () => { if (opts.tap === 'fullscreen') full.toggle(); };
  svg.addEventListener('pointerdown', (e) => { gazeAt(e); poke(); });
  // a screen reader's "activate" is a click with no pointer behind it (detail 0): the face and the toggle together
  svg.addEventListener('click', (e) => { if (e.detail === 0) poke(); grow(); });
  svg.addEventListener('keydown', (e) => {
    if (e.key !== 'Enter' && e.key !== ' ') return;
    e.preventDefault();
    if (!e.repeat) { poke(); grow(); }
  });

  if (opts.tap === 'fullscreen') full.restore();
  measure();
  draw(0, 0);
  read();
  kick(true);

  const needs = ['tick', 'state'];
  if (opts.reactAi || opts.reactCi) needs.push('work');
  if (opts.reactQuota) needs.push('quotas');
  // media makes the agent read the players (the mouth reads the spectrum itself, see mouthOpen)
  if (opts.reactMusic) needs.push('media');
  // full screen, the panel keeps it updated whichever page is current (main.js: pinned)
  return { needs, update: read, pinned: () => full.on() };
}

