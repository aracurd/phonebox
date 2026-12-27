import { API, PANEL_HEADERS, h, haptic, t, toast } from '../../main.js';
import { W } from '../../registry.js';

// ---------------------------------------------------------------- numpad (#909)
// The 17 keys of a PC keypad. The phone sends a fixed key id and the widget it comes from; the agent maps the id to the
// keypad key and presses it once, only if this widget is on an enabled page with its own "control" option on.
// [id, label, grid area class]: laid out as on a real keypad, + and Enter two rows tall and 0 two columns wide
const KEYS = [
  ['numlock', 'Num', ''], ['divide', '/', ''], ['multiply', '*', ''], ['subtract', '−', ''],
  ['7', '7', ''], ['8', '8', ''], ['9', '9', ''], ['add', '+', 'np-tall'],
  ['4', '4', ''], ['5', '5', ''], ['6', '6', ''],
  ['1', '1', ''], ['2', '2', ''], ['3', '3', ''], ['enter', '↵', 'np-tall'],
  ['0', '0', 'np-wide'], ['decimal', '.', ''],
];
// taps waiting for the agent: a slow link must not replay a long burst later, so past this many the rest are dropped
const MAX_QUEUED = 8;

async function post(path) {
  const ctl = new AbortController();
  const timer = setTimeout(() => ctl.abort(), 5000);
  try {
    const r = await fetch(API + path, { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS, signal: ctl.signal });
    if (r.ok) return;
    let error = 'HTTP ' + r.status;
    try { error = (await r.json()).error || error; } catch (_) {}
    throw new Error(error);
  } finally { clearTimeout(timer); }
}

W.numpad = {
  icon: '🔢',
  needs: [],
  create(box, { o, page, w }) {
    box.classList.add('np');
    // which widget is asking: the agent checks this one's option, not another Numpad's
    const wq = 'widget=' + encodeURIComponent(`${page.id}/${w.id}`);
    const usable = o.control === true;
    let alive = true, queue = Promise.resolve(), queued = 0;
    const fail = (e) => toast(e?.message || t('w.offline'), 'err');
    // one request at a time, so the keys reach the computer in the order they were tapped
    const send = (id) => {
      if (queued >= MAX_QUEUED) return;
      queued++;
      queue = queue.then(() => alive ? post(`/numpad/${encodeURIComponent(id)}?${wq}`) : null).catch(fail).finally(() => { queued--; });
    };
    const grid = h('div', 'np-grid', KEYS.map(([id, label, cls]) => {
      const b = h('button', 'np-key' + (cls ? ' ' + cls : '') + (/^\d$/.test(id) ? ' np-digit' : ''), label);
      b.type = 'button';
      b.dataset.key = id;
      b.disabled = !usable;
      b.onclick = () => { haptic(); send(id); };
      return b;
    }));
    box.append(grid);
    if (!usable) box.append(h('div', 'empty np-note', t('w.numpad.controlOff')));
    return { destroy() { alive = false; } };
  },
};
