// The Pet's "Fill the screen" tap (the "tap" option): the pet's drawing moves into one layer over the whole panel, and a
// second tap puts it back in its box. Used by every look (the slime, the screen face, a PNG character). The layer hangs
// on <body>, not in the page: pages slide with transforms, and a transformed ancestor would trap a fixed element. It sits
// over the pages but under the page overview, notices, the night screen and approval cards (#petFull in style.css).
// Which pet is full screen is remembered on this device, so a panel that is a robot's face comes back as one after a
// restart.
const KEY = 'pb-pet-full';
let holder = null;   // the pet in the layer now: { key, back(forget) }

function layer() {
  let el = document.getElementById('petFull');
  if (!el) {
    el = document.createElement('div');
    el.id = 'petFull';
    document.body.appendChild(el);
  }
  return el;
}
const stored = () => { try { return localStorage.getItem(KEY); } catch (_) { return null; } };
const store = (v) => { try { if (v) localStorage.setItem(KEY, v); else localStorage.removeItem(KEY); } catch (_) {} };
// the look measures itself on resize: a moved drawing has a new size
const resized = () => window.dispatchEvent(new Event('resize'));

/**
 * Fill the screen for the drawing [el] of the pet in [box]; [key] names that pet among the pages (page id and widget id).
 * Returns { on(), toggle(), restore(), release() }: on() is whether it fills the screen now; restore() moves it back in
 * when it was full screen before the panel (re)started; release() lets go of the layer when the widget is gone.
 */
export function fullScreen(box, el, key) {
  const me = { key };
  // moving an element drops its focus: give it back, so the same key shrinks or grows it again
  const keepFocus = (move) => { const had = document.activeElement === el; move(); if (had && el.isConnected) el.focus({ preventScroll: true }); };
  me.back = (forget) => {
    keepFocus(() => { if (box.isConnected) box.appendChild(el); else el.remove(); });
    if (holder === me) holder = null;
    if (!holder) layer().classList.remove('on');
    if (forget) store(null);
    resized();
  };
  const moveIn = () => {
    if (holder && holder !== me) holder.back(false);   // one pet at a time: the other goes home
    const l = layer();
    l.classList.add('on');   // shown first: an element in a hidden layer cannot take the focus
    keepFocus(() => l.appendChild(el));
    holder = me;
    resized();
  };
  return {
    on: () => holder === me,
    toggle() {
      if (holder === me) me.back(true);
      else { moveIn(); store(key); }
    },
    restore() { if (stored() === key && holder !== me) moveIn(); },
    release() { if (holder === me) me.back(false); },
  };
}
