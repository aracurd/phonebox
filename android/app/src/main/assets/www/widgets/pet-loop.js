// What the two drawn looks of the Pet share (pet.js, pet-screen.js): their drawing loop, and a setAttribute that writes
// only what changed.

/** put(element, name, value): writes the attribute only when it differs from the last one: every write makes the browser
 * work the drawing out again. */
export function writer() {
  const written = new Map();
  return (el, name, value) => {
    let had = written.get(el);
    if (!had) written.set(el, had = {});
    if (had[name] !== value) el.setAttribute(name, had[name] = value);
  };
}

/** Whether the face shown (numbers eased towards the mood's own) still has to change in a way that can be seen. scale: how
 * large a number's whole step is where it is not about 1. */
export const easing = (shown, target, scale = {}) => Object.keys(target).some((k) => Math.abs(target[k] - shown[k]) > 0.02 * (scale[k] || 1));

/**
 * The loop: it draws only while the widget is really visible (shows()), once when nothing may move (still()), at the
 * screen's own rate while something quick goes on (lively()), and otherwise about 30 times a second, which looks the same
 * for breathing and glances at half the work. It sleeps between those frames: asking for a frame and not drawing costs too.
 * Returns kick(changed): starts the loop, or draws the one still picture anew.
 */
export function petLoop({ box, shows, still, lively, draw }) {
  let raf = 0, nap = 0, last = 0, lastDrawn = 0, avg = 16;
  const next = () => { nap = 0; raf = requestAnimationFrame(step); };
  function step(now) {
    raf = 0;
    if (!shows() || still()) { last = 0; box.dataset.running = '0'; return; }
    if (last) avg = avg * 0.9 + Math.min(50, now - last) * 0.1; // frames that followed each other
    // a slow phone (frames over ~25 ms) draws at 30 fps rather than falling behind every frame
    const quick = avg <= 25 && lively();
    // well between one and two frames of a 60 Hz screen, whose times waver
    if (quick || now - lastDrawn >= 27) {
      draw(now / 1000, lastDrawn ? Math.min(0.05, (now - lastDrawn) / 1000) : 0);
      lastDrawn = now;
    }
    box.dataset.running = '1';
    if (quick || lively()) { last = now; next(); return; }
    last = 0;
    nap = setTimeout(next, Math.max(4, 28 - (now - lastDrawn))); // the frame after that is the one to draw
  }
  return (changed = false) => {
    box.dataset.still = still() ? '1' : '0';
    if (!box.isConnected) return;
    if (still()) { if (changed || box.dataset.running !== 'still') { draw(0, 0); box.dataset.running = 'still'; } return; }
    if (nap && changed) { clearTimeout(nap); next(); return; } // a tap or a new face doesn't wait
    if (!raf && !nap && shows()) { last = lastDrawn = 0; next(); }
  };
}
