import { LOCALE, ago, api, fmtHM, h, t, tp, wallTime, wallShift } from '../main.js';
import { W } from '../registry.js';
import { every } from './helpers.js';

// ---------------------------------------------------------------- Mail: unread counts of IMAP accounts
// The agent counts the unread messages of each account set in Settings › General › Mail with IMAP STATUS (every two
// minutes by default, only while a widget or a rule uses the account), so the widget reads /api/mail: each account's
// name, state, total and per-folder counts. Never the server, the user name or the password; the latest unread senders
// and subjects only with the widget's option on (#981), which the agent checks against this widget's own settings.

const ERRORS = { auth: 'w.mail.err.auth', tls: 'w.mail.err.tls', dns: 'w.mail.err.network', refused: 'w.mail.err.network',
  timeout: 'w.mail.err.network', folder: 'w.mail.err.folder' };

/** The account names a widget lists (its "accounts" option), lower case; empty = every account. */
export function listedAccounts(text) {
  return String(text ?? '').split(',').map((s) => s.trim().toLowerCase()).filter(Boolean);
}

/** The accounts a widget shows, in the settings' order. */
export function shownAccounts(accounts, listed) {
  const all = Array.isArray(accounts) ? accounts : [];
  return listed.length ? all.filter((a) => listed.includes(String(a.name ?? '').toLowerCase())) : all;
}

const num = (n) => Number(n || 0).toLocaleString(LOCALE);

/** One of the latest unread messages: who sent it, its subject and how long ago. Each part keeps its own direction. */
function message(m) {
  const part = (cls, text) => { const el = h('span', cls, text); el.dir = 'auto'; return el; };
  return h('div', 'ml-row ml-msg', part('ml-from', String(m.sender || '')), part('ml-subj', String(m.subject || '') || tp('(no subject)')),
    h('span', 'ml-when', Number.isFinite(m.date) && m.date > 0 ? ago(m.date) : ''));
}

function row(a, o) {
  const ok = a.state === 'ok', failed = a.state === 'error';
  // ok with an error kind: some folders were counted and another could not be read; the count is of those read
  const partial = ok && !!a.errorKind;
  const warning = t(ERRORS[a.errorKind] || 'w.mail.err.other');
  const detail = failed ? warning : ok ? (partial ? `${num(a.unread)} · ${warning}` : num(a.unread)) : t(a.state === 'off' ? 'w.mail.notUsed' : 'w.loading');
  const head = h('div', 'ml-row' + (failed || partial ? ' ml-err' : ok && a.unread > 0 ? ' ml-new' : ''),
    h('span', 'ml-name', a.name), h('span', 'ml-count', detail));
  // a folder's own count only with the folders option on, and when there is more than one to tell apart or one of
  // them could not be read
  const folders = Array.isArray(a.folders) ? a.folders : [];
  const showFolders = o.folders !== false && folders.length && (folders.length > 1 || failed || partial);
  const latest = o.latest === true && ok && Array.isArray(a.latest) ? a.latest : [];
  if (!showFolders && !latest.length) return head;
  return h('div', 'ml-acct', head, ...(showFolders ? folders.map((f) => h('div', 'ml-row ml-folder' + (f.unread > 0 ? ' ml-new' : ''),
    h('span', 'ml-name', f.name), h('span', 'ml-count', num(f.unread)))) : []), ...latest.map(message));
}

W.mail = {
  needs: ['tick'],
  create(box, { o, w, page }) {
    const listed = listedAccounts(o.accounts);
    let data = null, failed = false, lastKey = '';
    const title = h('div', 'w-title', t('w.mail.title'), h('span', 'w-sub', ''));
    const body = h('div', 'ml-body');
    box.append(title, body);
    // the page and the widget, so the agent can tell whether this one shows senders and subjects, and how many
    const path = `/mail?page=${encodeURIComponent(page?.id || '')}&widget=${encodeURIComponent(w?.id || '')}`;
    const load = () => api(path, 'GET', 8000).then((r) => { data = r; failed = false; }, () => { failed = true; return false; });
    const render = () => {
      // the minute counts only while messages show how long ago they came
      const key = JSON.stringify([data, failed, wallShift(), o.latest === true ? Math.floor(Date.now() / 60_000) : 0]);
      if (key === lastKey) return;
      lastKey = key;
      const sub = title.querySelector('.w-sub');
      const empty = (text) => { sub.textContent = ''; box.classList.remove('ml-has-new'); body.replaceChildren(h('div', 'empty', text)); };
      // a failed refresh never leaves the last counts up as if they were current
      if (failed || !data) { empty(t(failed ? 'w.unavailable' : 'w.loading')); return; }
      if (!data.enabled) { empty(t('w.mail.turnOn')); return; }
      const shown = shownAccounts(data.accounts, listed);
      if (!shown.length) { empty(t(data.accounts?.length ? 'w.mail.noMatch' : 'w.mail.none')); return; }
      const total = shown.filter((a) => a.state === 'ok').reduce((n, a) => n + (a.unread || 0), 0);
      const at = Math.max(0, ...shown.map((a) => a.checked || 0));
      sub.textContent = total ? t('w.mail.unread', { n: num(total) }) : at ? fmtHM(wallTime(at)) : '';
      box.classList.toggle('ml-has-new', total > 0);
      body.replaceChildren(h('div', 'ml-list', ...shown.map((a) => row(a, o))));
    };
    const tick = every(30_000, async () => { const ok = await load(); render(); return ok; }, 10_000);
    return { update: () => { tick(); render(); } };
  },
};
