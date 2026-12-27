// Shortcut folders (#2319): a key that holds other keys. A tap opens them in a window over the page; they are the same keys
// as on the page (keyButton), so each keeps its state, picture and long press, and the phone sends only the id of the one tapped.
// It is a .session-backdrop like the other details windows, so Back, Escape and the idle return close it (closeSessionDetails).
import { D, cfg, h, icon, keyButton, keyGlyph, loadPanelPicture, shortcutIconUrl, t } from './main.js';
import { applyToggles } from './widgets/basic.js';

export const isFolder = (s) => Array.isArray(s.folder);
const keysIn = (s) => s.folder.map((id) => (cfg.shortcuts || []).find((k) => k.id === id)).filter((k) => k && !isFolder(k));

/** The icon of a folder that has none: small icons of its first four keys. */
export function folderGlyph(s) {
  const keys = keysIn(s).slice(0, 4);
  if (!keys.length) return icon('folder');
  return h('span', 'k-folder', ...keys.map((k) => {
    const mini = h('span', 'k-mini', h('span', null, keyGlyph(k)));
    if (k.iconRev != null) loadPanelPicture(mini, shortcutIconUrl(k.id, k.iconRev), (img) => { img.alt = ''; mini.replaceChildren(img); });
    return mini;
  }));
}

let open = null; // { back, from, onState }

/** Closes the folder, if one is open. `focus`: back to its key, when it closes where it was opened (not on a page change). */
export function closeFolder(focus = false) {
  if (!open) return;
  const { back, from, onState } = open;
  open = null;
  window.removeEventListener('phonebox-state', onState);
  back.remove();
  if (focus && from.isConnected) from.focus({ preventScroll: true });
}

export function openFolder(s, from) {
  closeFolder();
  const keys = keysIn(s), name = String(s.label || '').trim() || s.id;
  const back = h('div', 'session-backdrop'), panel = h('div', 'session-panel folder-panel');
  panel.setAttribute('role', 'dialog');
  panel.setAttribute('aria-modal', 'true');
  panel.setAttribute('aria-label', name);
  const close = h('button', 'session-close', icon('x'));
  close.setAttribute('aria-label', t('panel.close'));
  close.addEventListener('click', () => closeFolder(true));
  // the folder's own key shows how a run went when the window closes on the tap
  const grid = h('div', 'deck-grid', ...keys.map((k) => keyButton(k, { mark: s.folderKeepOpen ? null : from })));
  panel.append(h('div', 'session-panel-head', h('h2', null, name), close), keys.length ? grid : h('div', 'empty', t('panel.folderEmpty')));
  // the key's own listener ran first; one that opened a page has closed the window already
  grid.addEventListener('click', (e) => { if (!s.folderKeepOpen && e.target.closest('.key')) closeFolder(true); });
  back.addEventListener('click', (e) => { if (e.target === back) closeFolder(true); });
  back.addEventListener('keydown', (e) => onKey(e, panel, grid));
  back.append(panel);
  document.body.append(back);
  const onState = () => applyToggles(grid);
  open = { back, from, onState };
  window.addEventListener('phonebox-state', onState);
  if (D.state) onState();
  (grid.querySelector('.key') || close).focus({ preventScroll: true });
}

/** Tab stays in the window, and the arrows (a TV remote) go from key to key instead of turning the page. */
function onKey(e, panel, grid) {
  if (e.key === 'Enter' && e.repeat) { e.preventDefault(); return; } // the press that opened the folder must not run a key in it
  const at = document.activeElement;
  if (e.key === 'Tab') {
    const all = [...panel.querySelectorAll('button')], end = e.shiftKey ? all[0] : all[all.length - 1];
    if (at === end) { e.preventDefault(); all[e.shiftKey ? all.length - 1 : 0].focus(); }
    return;
  }
  const cols = getComputedStyle(grid).gridTemplateColumns.split(' ').length;
  const step = { ArrowRight: 1, ArrowLeft: -1, ArrowDown: cols, ArrowUp: -cols }[e.key];
  if (!step) return;
  e.preventDefault();
  e.stopPropagation();
  const keys = [...grid.children], i = keys.indexOf(at);
  const sideways = Math.abs(step) === 1 && getComputedStyle(grid).direction === 'rtl' ? -step : step;
  const to = i < 0 ? keys[0] : keys[i + sideways];
  if (to) to.focus();
  else if (e.key === 'ArrowUp') panel.querySelector('.session-close').focus();
}
