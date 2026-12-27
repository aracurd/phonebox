// New Year fireworks: in the first minutes of 1 January the panel plays a one-minute fireworks show over the pages, with
// the new year in large digits. It is a layer that takes no touch, so the panel under it stays usable, and it plays at
// most once a year on a phone. It stays away from the night screen (the room is dark or someone sleeps), e-ink, reduced
// motion and the settings preview, and it stops as soon as one of them starts or the panel leaves the screen. Settings ›
// Display turns it off (display.newYearShow, on by default), for a panel that can be on screen in a stream at midnight.
const ShowMs = 60_000;
const LaunchUntilMs = ShowMs - 6_000; // the last bursts fade out before the show ends
const FinaleFromMs = ShowMs - 14_000;
const FadeMs = 1_500; // the layer's fade out (style.css)
const WindowMin = 10; // a panel that was off the screen at midnight still gets the show if it comes back by 00:10
const StorageKey = 'fireworksYear';
const Gravity = 140; // px/s², scaled by the screen's size
const Hues = [0, 32, 50, 120, 175, 205, 265, 300, 330];

const rand = (a, b) => a + Math.random() * (b - a);

export function newYearFireworks({ store, canShow }) {
  let layer = null, canvas = null, ctx = null, frame = 0;
  let startedAt = 0, lastFrame = 0, nextLaunch = 0;
  let rockets = [], sparks = [];
  let w = 0, h = 0, scale = 1, light = false;

  const due = (now) => now.getMonth() === 0 && now.getDate() === 1 && now.getHours() === 0 && now.getMinutes() < WindowMin
    && store.get(StorageKey, null) !== now.getFullYear();

  function fit() {
    // safe graphics (a phone whose GPU driver misbehaves) draws at one pixel per CSS pixel and with fewer sparks
    light = document.documentElement.classList.contains('safe-gfx');
    const dpr = light ? 1 : Math.min(2, window.devicePixelRatio || 1);
    const cw = window.innerWidth, ch = window.innerHeight;
    if (cw === w && ch === h && canvas.width === Math.round(cw * dpr)) return;
    w = cw; h = ch;
    canvas.width = Math.round(w * dpr);
    canvas.height = Math.round(h * dpr);
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    scale = Math.max(0.5, Math.min(w, h) / 400);
  }

  function launch() {
    rockets.push({
      x: rand(0.12, 0.88) * w, y: h + 4,
      // fast enough to stop (and burst) between 45 % and 75 % of the screen's height
      vx: rand(-30, 30) * scale, vy: -Math.sqrt(2 * Gravity * scale * h * rand(0.45, 0.75)),
      hue: Hues[Math.floor(Math.random() * Hues.length)],
    });
  }

  function burst(r) {
    const n = light ? 28 : 64;
    const speed = rand(70, 120) * scale;
    const two = Math.random() < 0.3; // some bursts mix a second colour
    for (let i = 0; i < n; i++) {
      const a = (i / n) * Math.PI * 2 + rand(-0.05, 0.05);
      const v = speed * rand(0.55, 1);
      sparks.push({
        x: r.x, y: r.y, vx: Math.cos(a) * v + r.vx * 0.3, vy: Math.sin(a) * v + r.vy * 0.1,
        hue: two && i % 2 ? (r.hue + 180) % 360 : r.hue, life: rand(1.1, 1.8), age: 0,
      });
    }
  }

  function step(t) {
    frame = requestAnimationFrame(step);
    const dt = Math.min(0.05, Math.max(0, (t - lastFrame) / 1000));
    lastFrame = t;
    const elapsed = Date.now() - startedAt;
    if (elapsed >= ShowMs || !canShow()) { stop(); return; }
    if (elapsed >= ShowMs - FadeMs) layer.classList.remove('show');
    fit();
    if (elapsed < LaunchUntilMs && elapsed >= nextLaunch) {
      launch();
      if (elapsed >= FinaleFromMs && !light) launch();
      nextLaunch = elapsed + (elapsed >= FinaleFromMs ? rand(180, 380) : rand(450, 1100));
    }
    const g = Gravity * scale;
    rockets = rockets.filter((r) => {
      r.x += r.vx * dt; r.y += r.vy * dt; r.vy += g * dt;
      if (r.vy >= -20 * scale) { burst(r); return false; }
      return true;
    });
    sparks = sparks.filter((s) => {
      s.age += dt;
      s.vx *= 1 - 1.6 * dt; s.vy = s.vy * (1 - 1.6 * dt) + g * 0.5 * dt;
      s.x += s.vx * dt; s.y += s.vy * dt;
      return s.age < s.life;
    });
    // the previous frame fades instead of being cleared: the sparks leave short trails, and the layer stays see-through
    ctx.globalCompositeOperation = 'destination-out';
    ctx.fillStyle = 'rgba(0, 0, 0, 0.22)';
    ctx.fillRect(0, 0, w, h);
    ctx.globalCompositeOperation = 'lighter';
    for (const r of rockets) {
      ctx.fillStyle = `hsl(${r.hue}, 100%, 80%)`;
      ctx.fillRect(r.x - 1.5, r.y - 1.5, 3, 3);
    }
    const size = 2.4 * Math.min(1.5, scale);
    for (const s of sparks) {
      const left = 1 - s.age / s.life;
      ctx.fillStyle = `hsla(${s.hue}, 100%, ${55 + 30 * left}%, ${Math.min(1, left * 1.5)})`;
      ctx.fillRect(s.x - size / 2, s.y - size / 2, size, size);
    }
  }

  function start(year) {
    store.set(StorageKey, year);
    layer = document.createElement('div');
    layer.id = 'fireworks';
    layer.setAttribute('aria-hidden', 'true');
    canvas = document.createElement('canvas');
    ctx = canvas.getContext('2d');
    const digits = document.createElement('div');
    digits.className = 'fw-year';
    digits.textContent = String(year);
    layer.append(canvas, digits);
    document.body.append(layer);
    w = h = 0;
    fit();
    rockets = []; sparks = [];
    startedAt = Date.now();
    nextLaunch = 0;
    lastFrame = performance.now();
    requestAnimationFrame(() => layer && layer.classList.add('show'));
    frame = requestAnimationFrame(step);
  }

  function stop() {
    cancelAnimationFrame(frame);
    frame = 0;
    if (layer) layer.remove();
    layer = canvas = ctx = null;
    rockets = []; sparks = [];
  }

  // Called by the panel's clock every second.
  return (now) => {
    if (layer) {
      // the animation frames stop with the panel off the screen: the clock ends the show there
      if (Date.now() - startedAt >= ShowMs || !canShow()) stop();
      return;
    }
    if (due(now) && canShow()) start(now.getFullYear());
  };
}
