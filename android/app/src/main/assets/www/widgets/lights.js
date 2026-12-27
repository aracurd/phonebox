import { LOCALE, api, curPage, h, haptic, pages, t, toast, tp } from '../main.js';
import { W } from '../registry.js';
import { every } from './helpers.js';

// ---------------------------------------------------------------- lights (Elgato)
// The agent asks the lights in Settings › Connections › Lights only while a Lights widget shows them. This reads /api/lights:
// ids, names and how each light is set, never an address. With the widget's control option on (off by default) a change goes
// back as the light's id and one value, and the agent checks the asking widget again.

const RANGES = { brightness: [1, 100, 1], temperature: [2900, 7000, 50] };
const show = { brightness: (v) => (v / 100).toLocaleString(LOCALE, { style: 'percent' }), temperature: (v) => v.toLocaleString(LOCALE, { useGrouping: false }) + ' K' };
const ERR = (kind) => 'w.lights.err.' + (['network', 'notLocal', 'notLight'].includes(kind) ? kind : 'network');

W.lights = {
  needs: ['tick'],
  create(box, { o, page, w }) {
    const control = o.control === true, want = String(o.light || '').trim().toLowerCase();
    const body = h('div', 'lt-body', h('div', 'empty', t('w.loading')));
    box.append(body);
    const rows = new Map(); // light id → its row, updated in place so a poll never ends a drag
    const sent = new Map(); // light id → its changes without an answer yet: they hold that light only
    const busy = (id) => sent.get(id) > 0;
    let shown = '';

    const send = async (light, field, value) => {
      haptic();
      sent.set(light, (sent.get(light) || 0) + 1);
      try {
        const q = new URLSearchParams({ widget: `${page.id}/${w.id}`, [field]: String(value) });
        await api(`/lights/set/${encodeURIComponent(light)}?${q}`, 'POST', 10000); // a light that is off the network takes the agent a few seconds
      } catch (e) {
        toast(e.status === 429 ? tp('Too many taps. Try again in a moment.') : t(e.status ? 'w.lights.refused' : 'panel.pcNoAnswer'), 'err');
      } finally { sent.set(light, sent.get(light) - 1); }
      await load(); // what the light made of it, or its old state after a refusal
    };

    const slider = (light, field) => {
      const input = h('input', 'lt-range ' + field), value = h('span', 'lt-value'), [min, max, step] = RANGES[field];
      Object.assign(input, { type: 'range', min, max, step });
      input.setAttribute('aria-label', t('w.lights.' + field));
      const s = { el: h('div', 'lt-slider', input, value), held: false };
      const label = () => { value.textContent = show[field](+input.value); input.setAttribute('aria-valuetext', value.textContent); };
      input.addEventListener('pointerdown', () => { s.held = true; });
      for (const end of ['pointerup', 'pointercancel']) input.addEventListener(end, () => { s.held = false; });
      input.addEventListener('input', label);
      input.addEventListener('change', () => { s.held = false; send(light, field, +input.value); });
      s.set = (v) => { s.el.hidden = v == null; if (v != null && !s.held) { input.value = v; label(); } };
      return s;
    };
    const build = (id) => {
      const name = h('b', 'lt-name'), state = h('span', 'lt-state');
      const head = h(control ? 'button' : 'div', 'lt-head', control ? null : h('span', 'lt-bulb'), h('span', 'lt-text', name, state), control ? h('span', 'lt-switch') : null);
      const r = { el: h('div', 'lt-row', head), head, name, state, on: null, sliders: control ? { brightness: slider(id, 'brightness'), temperature: slider(id, 'temperature') } : {} };
      r.el.append(...Object.values(r.sliders).map((s) => s.el));
      if (control) head.addEventListener('click', () => { if (r.on != null && !busy(id)) send(id, 'on', !r.on); });
      return r;
    };
    const draw = (l) => {
      const r = rows.get(l.id), ok = l.state === 'connected';
      r.on = ok ? l.on : null;
      r.name.textContent = l.name;
      r.state.textContent = l.state === 'error' ? t(ERR(l.errorKind)) : !ok ? t('panel.connecting')
        : [t(l.on ? 'w.lights.on' : 'w.lights.off'), ...(control ? [] : ['brightness', 'temperature'].map((f) => (l[f] == null ? null : show[f](l[f]))))].filter(Boolean).join(' · ');
      r.el.classList.toggle('on', r.on === true);
      r.el.classList.toggle('error', l.state === 'error');
      if (control) { r.head.disabled = !ok; r.head.setAttribute('aria-pressed', String(r.on === true)); }
      for (const [field, s] of Object.entries(r.sliders)) s.set(ok ? l[field] : null);
    };
    const say = (key) => { shown = ''; rows.clear(); body.replaceChildren(h('div', 'empty', t(key))); };
    const render = (a) => {
      if (!a) return say('w.unavailable');
      if (!a.enabled) return say('w.lights.turnOn');
      if (!a.lights.length) return say('w.lights.none');
      const list = a.lights.filter((l) => !want || l.name.toLowerCase() === want), key = JSON.stringify(list.map((l) => l.id));
      if (!list.length) return say('w.lights.notFound');
      const fresh = key !== shown;
      if (fresh) {
        shown = key;
        rows.clear();
        for (const l of list) rows.set(l.id, build(l.id));
        body.replaceChildren(...[...rows.values()].map((r) => r.el));
      }
      for (const l of list) if (fresh || !busy(l.id)) draw(l);
    };

    let asked = 0;
    const load = async () => {
      const mine = ++asked, a = await api('/lights').catch(() => null);
      if (mine === asked) render(a); // an answer from before a newer one is not shown
    };
    // ticks also reach the neighbouring pages and the Smart Stack cards that aren't showing
    const visible = () => box.isConnected && !document.hidden && pages[curPage] === page && !box.closest('.stack-item:not(.active)');
    const tick = every(3000, load);
    return { update: () => { if (visible()) tick(); } };
  },
};
