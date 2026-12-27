import { API, LOCALE, PANEL_HEADERS, api, curPage, h, haptic, icon, monogramColor, pages, t, toast } from '../main.js';
import { W } from '../registry.js';
import { every } from './helpers.js';
import { gameInitials } from './steam-library.js';

// ---------------------------------------------------------------- GameManager: continue playing, latest added
// The agent reads the GameManager API set in Settings › General › GameManager and keeps the answer for the widget's
// refresh time; the widget asks it once a minute while it is on screen. A tap asks the agent to start or open the game
// on the computer, and the agent checks this widget's tap option for the game's row again.

const ERRORS = { auth: 'auth', timeout: 'network', tls: 'network', dns: 'network', refused: 'network', server: 'network' };
const gmError = (kind) => t('w.gamemanager.err.' + (ERRORS[kind] || 'other'));
// the agent's refusal codes, said in the panel language
const REFUSED = { off: 'w.gamemanager.turnOn', unknown: 'w.gamemanager.code.unknown', notAllowed: 'w.gamemanager.code.notAllowed',
  unsupported: 'w.gamemanager.code.unsupported', failed: 'w.gamemanager.code.failed' };
const ROWS = ['continue', 'latest'];

const sameDay = (a, b) => a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate();
/** "Today", "Yesterday" or a short date in the panel language; '' for no date. */
function addedLabel(iso) {
  const d = iso ? new Date(iso) : null;
  if (!d || isNaN(d)) return '';
  const now = new Date(), yesterday = new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1);
  if (sameDay(d, now)) return t('time.today');
  if (sameDay(d, yesterday)) return t('time.yesterday');
  return d.toLocaleDateString(LOCALE, d.getFullYear() === now.getFullYear() ? { day: 'numeric', month: 'short' } : { day: 'numeric', month: 'short', year: 'numeric' });
}

W.gamemanager = {
  needs: ['tick'],
  create(box, { o, page, w }) {
    const rowsMode = ['both', 'tabs', 'continue', 'latest'].includes(o.rows) ? o.rows : 'both';
    const order = o.order === 'latest' ? ['latest', 'continue'] : ROWS;
    const count = Math.max(3, Math.min(20, Math.round(Number(o.count)) || 8));
    const tap = { continue: o.tapContinue ?? 'play', latest: o.tapLatest ?? 'open' };
    const wq = 'widget=' + encodeURIComponent(`${page.id}/${w.id}`);
    let tab = order[0]; // kept while the widget lives, not saved
    let data = null, good = null, failed = false, lastKey = '';
    let armed = null, armTimer = 0;

    box.classList.add('gml-shape-' + (['poster', 'square'].includes(o.shape) ? o.shape : 'banner'));
    if (o.background === 'none' || o.background === 'cover') box.classList.add('gml-bg-' + o.background);
    box.style.setProperty('--gml-r', Math.max(0, Math.min(18, Number(o.radius ?? 10) || 0)) + 'px');

    const tabs = h('div', 'gml-tabs');
    const head = h('div', 'w-title gml-head', h('span', 'gml-title', o.showTitle === false ? '' : (o.title || t('w.gamemanager.title'))), tabs);
    head.hidden = o.showTitle === false && rowsMode !== 'tabs';
    const note = h('div', 'gml-note', t('w.loading'));
    const rowEl = {};
    for (const r of ROWS) rowEl[r] = h('section', 'gml-row', h('div', 'gml-cap', t('w.gamemanager.' + r)), h('div', 'gml-strip'));
    const rowsBox = h('div', 'gml-rows', ...order.map((r) => rowEl[r]));
    box.append(h('div', 'gml-body', head, note, rowsBox));

    if (rowsMode === 'tabs') {
      for (const r of order) {
        const b = h('button', 'gml-tab', t('w.gamemanager.' + r));
        b.type = 'button';
        b.dataset.tab = r;
        b.addEventListener('click', () => { haptic(); tab = r; render(true); });
        tabs.append(b);
      }
    }

    // covers: fetched with the panel's header (a Custom HTML widget can't read them), one object URL per id
    const covers = new Map();
    const coverUrl = (g) => {
      if (!covers.has(g.cover)) {
        covers.set(g.cover, fetch(`${API}/gamemanager/cover?id=${encodeURIComponent(g.cover)}`, { cache: 'no-store', headers: PANEL_HEADERS })
          .then((r) => { if (!r.ok) throw new Error('HTTP ' + r.status); return r.blob(); })
          .then((b) => URL.createObjectURL(b))
          .catch(() => { covers.delete(g.cover); return null; })); // asked again when the lists change
      }
      return covers.get(g.cover);
    };
    const dropCovers = (keep) => {
      for (const [id, p] of covers) if (!keep.has(id)) { covers.delete(id); p.then((u) => u && URL.revokeObjectURL(u)); }
    };

    const disarm = () => { clearTimeout(armTimer); if (armed) { armed.classList.remove('armed'); armed.querySelector('.gml-arm')?.remove(); armed = null; } };
    const send = async (g, action) => {
      try {
        const r = await fetch(`${API}/gamemanager/${action}?id=${encodeURIComponent(g.id)}&${wq}`, { method: 'POST', cache: 'no-store', headers: PANEL_HEADERS });
        const j = await r.json().catch(() => ({}));
        if (r.ok) toast(t(action === 'play' ? 'w.gamemanager.starting' : 'w.gamemanager.opening', { game: g.name }), 'ok');
        else toast(t(REFUSED[j.code] || REFUSED.failed), 'err');
      } catch (_) { toast(t('w.unavailable'), 'err'); }
    };

    const tile = (g, row) => {
      const action = ['play', 'open'].includes(tap[row]) ? tap[row] : null;
      const art = h('div', 'gml-art', h('span', 'gml-initials', gameInitials(g.name)));
      art.style.backgroundColor = monogramColor(g.name);
      if (g.cover) {
        coverUrl(g).then((url) => {
          if (!url) return;
          const img = h('img');
          img.alt = '';
          img.decoding = 'async';
          const f = g.focus;
          // shortcut: centre of the focus box only, not its size; scale with transform if covers look badly framed
          if (f) img.style.objectPosition = `${(f.x + f.w / 2) * 100}% ${(f.y + f.h / 2) * 100}%`;
          img.addEventListener('error', () => img.remove(), { once: true });
          img.src = url;
          art.append(img);
        });
      }
      const sub = row === 'latest' ? (o.subLatest === 'developer' ? g.developer || '' : o.subLatest === 'none' ? '' : addedLabel(g.addedAt)) : '';
      const showName = o.showName !== false;
      const b = h('button', 'gml-tile' + (action ? '' : ' gml-still'), art,
        showName || sub ? h('div', 'gml-meta', showName ? h('b', null, g.name) : null, sub ? h('i', null, sub) : null) : null);
      if (row === 'continue' && o.playIcon !== false) b.append(h('span', 'gml-play', icon('play')));
      if (row === 'latest' && o.newBadge !== false && g.addedAt && sameDay(new Date(g.addedAt), new Date())) b.append(h('span', 'gml-new', t('w.gamemanager.new')));
      b.type = 'button';
      b.dataset.id = g.id;
      b.title = g.name;
      b.setAttribute('aria-label', action ? `${g.name}, ${t(action === 'play' ? 'w.gamemanager.play' : 'w.gamemanager.open')}` : g.name);
      b.addEventListener('click', () => {
        if (!action) return;
        haptic();
        if (action === 'play' && o.confirm === true && armed !== b) {
          disarm();
          armed = b;
          b.classList.add('armed');
          b.append(h('span', 'gml-arm', t('w.steamlib.tapAgain')));
          armTimer = setTimeout(disarm, 4000);
          return;
        }
        disarm();
        send(g, action);
      });
      return b;
    };

    const render = (force = false) => {
      const key = JSON.stringify([data, good, failed, tab]);
      if (!force && key === lastKey) return;
      lastKey = key;
      disarm();
      let text = '';
      if (!data) text = t(failed ? 'w.unavailable' : 'w.loading');
      else if (data.state === 'off') text = t('w.gamemanager.turnOn');
      else if (data.state === 'setup') text = t('w.gamemanager.setup');
      else if (failed) text = t('w.unavailable');
      else if (data.state !== 'ok') text = gmError(data.errorKind);
      note.textContent = text;
      note.hidden = !text;
      // after a failed read the last good lists stay, under the note that says so
      note.classList.toggle('gml-alone', !good);
      rowsBox.hidden = !good;
      const shown = rowsMode === 'both' ? order : rowsMode === 'tabs' ? [tab] : [rowsMode];
      for (const b of tabs.children) { const on = b.dataset.tab === tab; b.classList.toggle('on', on); b.setAttribute('aria-pressed', String(on)); }
      box.classList.toggle('gml-captions', rowsMode === 'both');
      // the covers of both rows stay, so switching tabs does not fetch them again
      const keep = new Set(ROWS.flatMap((r) => (Array.isArray(good?.[r]) ? good[r].slice(0, count) : [])).map((g) => g.cover).filter(Boolean));
      for (const r of ROWS) {
        const el = rowEl[r];
        el.hidden = !good || !shown.includes(r);
        if (el.hidden) continue;
        const list = (Array.isArray(good[r]) ? good[r] : []).slice(0, count);
        el.lastChild.replaceChildren(...(list.length ? list.map((g) => tile(g, r)) : [h('div', 'empty', t('w.gamemanager.nothing'))]));
      }
      if (o.background === 'cover') {
        const first = good?.continue?.find((g) => g.cover);
        if (first) coverUrl(first).then((url) => { if (url) box.style.setProperty('--gml-bg', `url("${url}")`); });
        else box.style.removeProperty('--gml-bg');
      }
      dropCovers(keep);
    };

    const load = () => api('/gamemanager', 'GET', 15_000).then((r) => {
      data = r; failed = false;
      if (r?.state === 'ok') good = r;
      else if (r?.state !== 'error') good = null; // off or not set up: nothing of the library stays on screen
      return true;
    }, () => { failed = true; return false; });
    // ticks also reach the neighbouring pages and the Smart Stack cards that aren't showing: the agent is not asked for those
    const visible = () => box.isConnected && !document.hidden && !document.body.classList.contains('night')
      && pages[curPage] === page && !box.closest('.stack-item:not(.active)');
    let busy = false, undrawn = false;
    const draw = () => { undrawn = !visible(); if (!undrawn) render(); };
    const tick = every(60_000, async () => {
      busy = true;
      let ok;
      try { ok = await load(); } finally { busy = false; }
      draw();
      return ok;
    }, 15_000);
    return {
      update: () => { if (busy || !visible()) return; if (undrawn) draw(); tick(); },
      destroy: () => { disarm(); dropCovers(new Set()); },
    };
  },
};
