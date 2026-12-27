// The ways the Synced lyrics widget can draw the sung line (Lyric style). Each style gets the same facts (the lines, which one
// is being sung, how many of its words have landed, the cover's colours) and draws them its own way; the word being sung fills
// with light by a CSS animation the widget starts part-way in (--dur, --el), so no frame loop is needed.
//
// The looks and the way of drawing them are adapted from backlit (https://github.com/VedSoni-dev/backlit), MIT licence,
// Copyright (c) 2026 VedSoni-dev. Rebuilt for this panel: plain DOM instead of React, container units instead of the
// viewport's, colours as r, g, b triplets (so no colour-mix()) and system fonts only.

export const LOOKS = ['thread', 'sing', 'neon', 'scroll'];

const hexRgb = (hex) => { const n = parseInt(String(hex).slice(1), 16); return [(n >> 16) & 255, (n >> 8) & 255, n & 255]; };
const lum = (hex) => { const [r, g, b] = hexRgb(hex); return (0.299 * r + 0.587 * g + 0.114 * b) / 255; };
const mix = (a, b, k) => { const x = hexRgb(a), y = hexRgb(b); return x.map((v, i) => Math.round(v * k + y[i] * (1 - k))).join(', '); };

/** The colours the styles use, as custom properties on the box: --c0..--c3 and, for translucent uses, --c0-rgb.. */
export function paintColours(box, colours) {
  const c = colours && colours.length ? colours : ['#ff2fb3', '#8f3dff', '#ff5a7a'];
  const at = (i) => c[i] || c[Math.min(i, c.length - 1)] || c[0];
  const st = box.style;
  for (let i = 0; i < 4; i++) {
    st.setProperty('--c' + i, at(i));
    st.setProperty('--c' + i + '-rgb', hexRgb(at(i)).join(', '));
  }
  st.setProperty('--on-c0', lum(at(0)) > 0.55 ? '#141414' : '#fff');
  st.setProperty('--sung', 'rgb(' + mix('#ffffff', at(0), 0.86) + ')'); // a sung word: white, a little warmed by the cover
  st.setProperty('--c0-lit', 'rgb(' + mix(at(0), '#ffffff', 0.22) + ')');
}

/**
 * One style's stage. env: { h, lines, wordsOf(i) -> [{ t, text, glue }], colours(), art(), title(), artist(), seek(i) | null,
 * scriptOf(i) -> { rtl, complex }, center }. Returns { el, build(index, sung, fill), setSung(sung, fill), resize(), destroy() }:
 * build() draws the sung line (a new line animates in), setSung() only moves the words' past / now / next marks (again = true: the word being sung fills from a new place).
 */
export function createStage(look, env) {
  const { h, lines } = env;
  const root = h('div', `st st-${look} ${env.center ? 'center' : 'left'}`);
  root.setAttribute('aria-live', 'polite');
  let spans = [], index = -2, sung = 0, fill = null, extra = null, seekable = false;
  const shell = {}; // what a style keeps from one line to the next, so its list keeps gliding

  const dots = () => h('span', 'ly-dots', h('i'), h('i'), h('i'));
  const textLine = (from, dir) => { for (let i = from; i >= 0 && i < lines.length; i += dir) if (lines[i].text) return lines[i]; return null; };
  const groupsOf = (i) => (i >= 0 && lines[i] && lines[i].text ? env.wordsOf(i).map((w, k) => ({ text: w.text, first: k, last: k, glue: !!w.glue })) : []);
  const stOf = (g) => (sung - 1 > g.last ? 'past' : sung - 1 >= g.first ? 'now' : 'next');
  /** The word being sung fills with light over the time it is sung: a CSS animation started part-way in. */
  const markNow = (el) => { if (fill) { el.style.setProperty('--dur', fill.dur + 'ms'); el.style.setProperty('--el', fill.el + 'ms'); } };
  /** The words of a line as spans with their state: sung, being sung, still to come. */
  const words = (gs, cls) => {
    const frag = document.createDocumentFragment();
    gs.forEach((g, i) => {
      const st = stOf(g);
      const el = h('span', `${cls} ${st}`, g.text);
      if (st === 'now') markNow(el);
      spans.push({ el, g, cls });
      frag.append(el, i < gs.length - 1 && !g.glue ? ' ' : '');
    });
    return frag;
  };

  /** A line is a button while the player can be moved (the widget says when), as the list's lines are. */
  const markSeekable = () => {
    const S = shell.scroll;
    if (!S) return;
    S.lis.forEach((li, i) => {
      if (seekable && env.seek && lines[i].text) { li.tabIndex = 0; li.setAttribute('role', 'button'); } else { li.removeAttribute('tabindex'); li.removeAttribute('role'); }
    });
  };

  const BUILD = {
    // ---- Thread: a conversation, one bubble a line, the words typing themselves in
    thread() {
      const side = (i) => (Math.floor(i / 2) % 2 ? 'r' : 'l');
      if (!shell.thread) {
        const art = env.art();
        const av = h('span', 'th-av');
        if (art) av.style.backgroundImage = `url("${art}")`;
        const list = h('div', 'th-list');
        shell.thread = { rows: new Map(), list, typing: null, root: h('div', 'th', h('header', 'th-head', av, h('span', '', h('b', '', env.title()), h('small', '', env.artist()))), list) };
      }
      const T = shell.thread;
      const shown = [];
      for (let i = index; i >= 0 && shown.length < 7; i--) if (lines[i].text || i === index) shown.unshift(i);
      for (const [i, row] of T.rows) if (!shown.includes(i)) { row.remove(); T.rows.delete(i); }
      if (index < 0 && !T.typing) { T.typing = h('div', 'th-row', h('div', 'th-in', h('div', 'th-b l tail typing', dots()))); T.list.append(T.typing); }
      if (index >= 0 && T.typing) { T.typing.remove(); T.typing = null; }
      shown.forEach((i, k) => {
        const l = lines[i], age = shown.length - 1 - k, s2 = side(i);
        const nx = shown[k + 1];
        const tail = nx === undefined || side(nx) !== s2;
        let row = T.rows.get(i);
        if (!row) { row = h('div', 'th-row', h('div', 'th-in', h('div', 'th-b'))); T.rows.set(i, row); }
        row.className = 'th-row' + (s2 === 'r' ? ' r' : '');
        row.dataset.age = String(Math.min(age, 6));
        const b = row.firstChild.firstChild;
        b.className = `th-b ${s2}${tail ? ' tail' : ''}${age === 0 ? ' now' : ''}`;
        const live = age === 0 && !!l.text;
        if (live && !b.dataset.live) { b.replaceChildren(words(groupsOf(i), 'tw')); b.dataset.live = '1'; }
        else if (!live && (b.dataset.live || !b.firstChild)) { delete b.dataset.live; b.replaceChildren(...(l.text ? [l.text] : [dots()])); }
      });
      // in lyric order: a row still there stays where it is (moving one would play its entrance again), a new one goes before the
      // row that follows it, so after a seek back the sung line is still the last bubble
      let after = null;
      for (let k = shown.length - 1; k >= 0; k--) {
        const row = T.rows.get(shown[k]);
        if (row.parentNode !== T.list || row.nextSibling !== after) T.list.insertBefore(row, after);
        after = row;
      }
      return T.root;
    },
    // ---- Sing: one big line, each word filling with light as it is sung
    sing() {
      if (index < 0) return h('div', 'sg', h('p', 'sg-cur intro', env.title()), h('p', 'sg-next', env.artist()));
      const prev = textLine(index - 1, -1), next = textLine(index + 1, 1);
      const cur = h('p', 'sg-cur');
      if (lines[index].text) cur.append(words(groupsOf(index), 'sw')); else cur.append(dots());
      return h('div', 'sg', h('p', 'sg-prev', prev ? prev.text : ''), cur, h('p', 'sg-next', next ? next.text : ''));
    },
    // ---- Neon: the line as glass tubes that buzz on word by word
    neon() {
      const c = env.colours();
      const nc = c[Math.max(0, index) % Math.max(1, c.length)] || '#ff3fae';
      const next = textLine(index + 1, 1);
      const line = h('p', 'ne-line');
      if (index < 0) line.append(h('span', 'nw past', env.title()));
      else if (lines[index].text) line.append(words(groupsOf(index), 'nw'));
      else line.append(dots());
      const box = h('div', 'ne', line, h('p', 'ne-next', index < 0 ? env.artist() : next ? next.text : ''));
      box.style.setProperty('--nc', nc);
      box.style.setProperty('--nc-rgb', hexRgb(nc).join(', '));
      box.style.setProperty('--nc-lit', 'rgb(' + mix(nc, '#ffffff', 0.22) + ')');
      return box;
    },
    // ---- Scroll: the whole song, gliding so the line being sung sits in focus
    scroll() {
      if (!shell.scroll) {
        const ol = h('ol', 'sc-list');
        const head = h('li', 'sc-l head', h('b', '', env.title()), h('small', '', env.artist()));
        ol.append(head);
        const lis = lines.map((l, i) => {
          const li = h('li', 'sc-l' + (l.text ? '' : ' gap'));
          if (!l.text) li.append(dots()); else li.append(l.text);
          if (env.seek && l.text) {
            li.addEventListener('click', () => env.seek(i));
            li.addEventListener('keydown', (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); env.seek(i); } });
          }
          ol.append(li);
          return li;
        });
        shell.scroll = { ol, head, lis, live: -1, root: h('div', 'sc', ol) };
        markSeekable();
      }
      const S = shell.scroll;
      S.head.className = 'sc-l head' + (index < 0 ? ' on' : '');
      S.head.style.setProperty('--d', String(Math.min(6, index + 1)));
      S.lis.forEach((li, i) => {
        const on = i === index;
        li.className = 'sc-l' + (on ? ' on' : '') + (lines[i].text ? '' : ' gap') + (Math.abs(i - index) > 3 ? ' far' : '');
        li.style.setProperty('--d', String(Math.min(6, Math.abs(i - index))));
        // the sung line is made again whenever the stage is built again (a tap on it, say): build() has cleared the word records
        if (lines[i].text && (on || S.live === i)) {
          if (on) li.replaceChildren(words(groupsOf(i), 'cw')); else li.replaceChildren(lines[i].text);
        }
      });
      S.live = index >= 0 && lines[index] && lines[index].text ? index : -1;
      extra = () => {
        const li = S.ol.children[index + 1];
        const y = li ? li.offsetTop + li.offsetHeight / 2 : 0;
        S.ol.style.transform = `translateY(${Math.round(S.root.clientHeight * 0.42 - y)}px)`;
      };
      return S.root;
    },
  };

  return {
    el: root,
    build(i, n, f) {
      index = i; sung = n; fill = f || null; spans = []; extra = null;
      // a line in Arabic, Hebrew, Persian or Urdu reads and fills from the right; one in a script that joins or stacks its letters
      // (those and the Indic scripts, Thai, Khmer, Myanmar) gets looser type: no tight spacing or line height, no capitals
      const sc = (i >= 0 && env.scriptOf && env.scriptOf(i)) || {};
      root.classList.toggle('cx', !!sc.complex);
      // set both ways: an English line in a right-to-left interface must not inherit the interface's direction (the title card, with no line, does)
      if (i < 0) root.removeAttribute('dir'); else root.setAttribute('dir', sc.rtl ? 'rtl' : 'ltr');
      const el = BUILD[look]();
      if (root.firstChild !== el) root.replaceChildren(el); // the same element is not taken out and put back: its animations would start again
      // sizes that need the layout are worked out once it is attached
      if (extra) requestAnimationFrame(() => { if (root.isConnected && extra) extra(); });
    },
    setSung(n, f, again) {
      if (n === sung && !again) return;
      sung = n; fill = f || null;
      for (const s of spans) {
        const st = stOf(s.g);
        if (st === 'now') markNow(s.el); // the vars first, then the class that starts the animation
        if (again && st === 'now') { s.el.className = s.cls; void s.el.offsetWidth; } // the same word again: its fill starts over from where it should be
        s.el.className = `${s.cls} ${st}`;
      }
    },
    /** The player can be moved, or cannot (any more): Scroll's lines are buttons, or not. */
    setSeekable(on) {
      if (on === seekable) return;
      seekable = on;
      markSeekable();
    },
    /** The box changed size: Scroll finds its line again. */
    resize() { if (extra) extra(); },
  };
}
