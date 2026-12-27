// The banner for prompts waiting on the other paired computers (#2169): Settings › General › Display › "Show prompts waiting on my
// other computers", off by default. While it is on, the panel is on screen and the night screen is off, the app asks the
// other paired computers (one at a time, at most every 15 s) for the count of their waiting cards and the banner's fields
// only, never a card's text. The banner names one, "Ubuntu PC is asking: Run a command in app", and offers Switch, which
// goes through the same path as the overview's computer list. There is no Allow or Deny here: the card is answered on the
// computer it belongs to once the phone has switched to it. Text is set with textContent only: every field comes from
// another computer.
import { bridge, cfg, idle, nightOn, pairedPcs, switchPc, t } from './main.js';

const waiting = new Map(); // pc id → { name, items, hidden, unlisted }
let banner = null;
let watching = null;
let expiryTimer = 0;

const enabled = () => cfg.display?.otherPcsAsking === true;

/** Turns the app's polling on or off to match the switch, the night screen and whether the panel is on screen. Runs once
 * the current task is done: the panel calls it while it is still loading, and a few changes at once ask the app once. */
let queued = false;
export function watchOtherPcs() {
  if (queued) return;
  queued = true;
  queueMicrotask(() => { queued = false; sync(); });
}

function sync() {
  const on = enabled() && !nightOn && !idle();
  if (on !== watching) {
    watching = on;
    try { bridge?.watchOtherPcs?.(on); } catch (_) {}
  }
  if (!enabled()) waiting.clear();
  render();
}

/** The app's answer for one computer: { pc, name, count, items: [{ id, source, project, tool, kind, machine, expiresAt }],
 * hidden: [expiresAt] } — hidden is the expiry of each card past the 50 it names.
 * The app has already moved each expiresAt onto this phone's clock with that computer's own clock. */
window.onOtherPcsWaiting = (raw) => {
  let w;
  try { w = typeof raw === 'string' ? JSON.parse(raw) : raw; } catch (_) { return; }
  if (!w || typeof w.pc !== 'string' || !Array.isArray(w.items)) return;
  const items = w.items.filter((i) => i && typeof i.id === 'string' && i.id);
  if (!enabled() || items.length === 0) waiting.delete(w.pc);
  else {
    // the app names 50 cards at most: the rest count in "+N more" until each runs out
    const hidden = Array.isArray(w.hidden) ? w.hidden.map((e) => Number(e) || 0) : [];
    const unlisted = Math.max(0, (Number(w.count) || 0) - w.items.length - hidden.length);
    waiting.set(w.pc, { name: String(w.name || ''), items, hidden, unlisted });
  }
  render();
};

const str = (v) => (typeof v === 'string' ? v : '');

function build() {
  banner = document.getElementById('otherPcAsk'); // in index.html, right before #approval, which moves down for it
  banner.querySelector('.op-switch').onclick = (e) => {
    e.stopPropagation();
    const pc = pairedPcs().find((p) => p.id === banner.dataset.pc);
    if (pc) switchPc(pc);
    else { waiting.delete(banner.dataset.pc); render(); } // forgotten on this phone meanwhile
  };
  banner.addEventListener('click', (e) => e.stopPropagation());
  return banner;
}

function render() {
  clearTimeout(expiryTimer);
  const now = Date.now();
  const pcs = pairedPcs();
  const active = pcs.find((p) => p.active)?.id;
  let first = null;
  let total = 0;
  let soonest = Infinity;
  for (const [id, w] of waiting) {
    if (id === active) continue; // the cards of the computer on screen are on screen already
    const live = (e) => !(e > 0) || e > now;
    const open = w.items.filter((i) => live(i.expiresAt));
    const hidden = open.length ? w.hidden.filter(live) : [];
    total += open.length + (open.length ? hidden.length + w.unlisted : 0);
    for (const e of [...open.map((i) => i.expiresAt), ...hidden]) if (e > 0) soonest = Math.min(soonest, e);
    if (!first && open.length) first = { id, name: pcs.find((p) => p.id === id)?.name || w.name, item: open[0] };
  }
  if (!enabled() || nightOn || !first) {
    if (banner) banner.hidden = true; // hidden in index.html until the first one
    return;
  }
  const b = banner || build();
  const a = first.item;
  const computer = first.name || t('panel.otherComputer');
  const who = str(a.machine) ? `${computer} · ${str(a.machine)}` : computer;
  const tool = str(a.tool) || str(a.source) || t('panel.otherPcPrompt');
  b.dataset.pc = first.id;
  b.querySelector('.op-text').textContent = str(a.project)
    ? t('panel.otherPcAsking', { computer: who, tool, project: str(a.project) })
    : t('panel.otherPcAskingNoProject', { computer: who, tool });
  b.querySelector('.op-more').textContent = total > 1 ? t('panel.otherPcAskingMore', { n: total - 1 }) : '';
  b.querySelector('.op-switch').textContent = t('panel.otherPcSwitch');
  b.hidden = false;
  // a card that runs out leaves the banner at once, not at that computer's next answer
  if (soonest < Infinity) expiryTimer = setTimeout(render, Math.max(1000, Math.min(soonest - now + 50, 60_000)));
}
