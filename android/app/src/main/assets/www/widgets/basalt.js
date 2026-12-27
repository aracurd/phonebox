import { D, h, t, tp } from '../main.js';
import { W } from '../registry.js';

// Basalt: the local inference engine behind basalt-hub. A status card over what the engine reports about
// itself: the agent polls its /health, /v1/models and /metrics (the last one only with a key set) and this
// widget shows the connection state, the live decode speed with a sparkline of the recent window, the MoE
// experts as a heat map (where each one lives, where the last request's lookups went), the slot and cache
// pressure, the request totals and the model list. No chat content ever passes through here. The engine's
// own web interface is not embedded - it is reached through the Web page widget with the engine's
// frame-ancestors allowing the panel.
W['basalt'] = {
  needs: ['basalt'],
  create(box) {
    box.style.setProperty('--c', '#8a7f72');
    const dot = h('span', 'bs-dot');
    const sum = h('span', 'w-sum', dot);
    const head = h('div', 'w-head', h('span', 's-label', tp('Basalt')), sum);
    const list = h('div', 'bs-list');
    // hero: the live decode speed, like the engine's own screen, with the recent window as a sparkline
    const heroV = h('b', 'bs-hero-v', '—');
    const sparkWrap = h('span', 'bs-spark-w');
    const hero = h('div', 'bs-hero', h('span', 't-label', tp('Decode')), h('span', 'bs-hero-n', heroV, h('span', 'bs-hero-u', 'tok/s')), sparkWrap);
    // the experts: a hex cell per slice of the model's (layer, expert) pairs, coloured by where the expert
    // lives and lit by where the last request's lookups went - the engine's own map, in miniature
    const expHeld = h('span', 'bs-exp-held');
    const expHead = h('div', 'bs-exp-head', h('span', 't-label', tp('Experts')), expHeld);
    const expMap = h('div', 'bs-exp-map');
    const expLeg = h('div', 'bs-exp-leg');
    const experts = h('div', 'bs-exp', expHead, expMap, expLeg);
    const stat = (k) => { const v = h('span', 'bs-v', '—'); return [h('div', 'bs-stat', h('span', 'bs-k', k), v), v]; };
    const [slotsRow, slotsV] = stat(tp('In flight'));
    const [kvRow, kvV] = stat(tp('KV cache'));
    const [hitRow, hitV] = stat(tp('Cache hit'));
    const [reqRow, reqV] = stat(tp('Requests'));
    const [tokRow, tokV] = stat(tp('Prompt tokens'));
    const stats = h('div', 'bs-stats', slotsRow, kvRow, hitRow, reqRow, tokRow);
    const models = h('div', 'bs-models');
    list.append(hero, experts, stats, models);
    box.append(head, list);

    // compact numbers: 7626 requests reads as "7.6k", 648M prompt tokens stays "648M"; no trailing .0 above 100k
    const fmtN = (n) => n == null ? '—'
      : n >= 1e9 ? (n / 1e9).toFixed(1) + 'B'
      : n >= 1e6 ? Math.round(n / 1e6) + 'M'
      : n >= 1e5 ? Math.round(n / 1e3) + 'k'
      : n >= 1e3 ? (n / 1e3).toFixed(1) + 'k'
      : String(n);
    const show = (el, on) => { el.style.display = on ? '' : 'none'; };
    const SVG = 'http://www.w3.org/2000/svg';
    // the recent decode-speed window as a sparkline: one point per sample, scaled to the window's own max;
    // x spans the viewBox whatever the count, so a short window fills the card instead of hugging the left
    // edge. The lone sample an empty window reads as draws as a flat line, which a point alone cannot.
    const spark = (vals) => {
      const svg = document.createElementNS(SVG, 'svg');
      svg.setAttribute('class', 'bs-spark');
      svg.setAttribute('viewBox', '0 0 60 20');
      svg.setAttribute('preserveAspectRatio', 'none');
      const max = Math.max(1, ...vals);
      const y = (v) => (19 - (v / max) * 18).toFixed(1);
      const n = vals.length;
      const points = n === 1 ? `0,${y(vals[0])} 59,${y(vals[0])}`
        : vals.map((v, i) => `${(i * 59 / (n - 1)).toFixed(1)},${y(v)}`).join(' ');
      const pl = document.createElementNS(SVG, 'polyline');
      pl.setAttribute('points', points);
      svg.append(pl);
      return svg;
    };
    // where an expert lives, as the engine paints it: VRAM light, peer card purple, CPU slate, SSD amber
    const TIER = ['#c2cad0', '#9a86e0', '#5e6a75', '#f59e0b'];
    // the heat of the last request's lookups on the ember scale the engine uses: dark red through orange to gold
    const ember = (x) => {
      const s = x < .5 ? [[127, 29, 29], [249, 115, 22], x / .5] : [[249, 115, 22], [253, 224, 71], (x - .5) / .5];
      const [a, b, k] = s;
      return `rgb(${a.map((c, i) => Math.round(c + (b[i] - c) * k)).join(',')})`;
    };
    // the hex map: 576 pointy-top cells in 36 columns, odd rows shifted half a cell, like the engine's
    const hexMap = (tier, routed) => {
      const cols = 36, w = 10, g = 2, ch = w * 1.1547, sx = w + g, sy = ch * .75 + g * .87;
      const max = Math.max(1e-9, ...routed);
      const pts = [];
      for (let i = 0; i < tier.length; i++) {
        const row = Math.floor(i / cols), col = i % cols;
        const cx = 1 + w / 2 + col * sx + (row % 2 ? sx / 2 : 0), cy = 1 + ch / 2 + row * sy;
        // squared so the quiet majority stays at its tier colour and only the cells the last request
        // really routed through light up, the way the engine's map does
        const hv = (routed[i] / max) ** 2;
        const hex = [0, 1, 2, 3, 4, 5].map((k) => {
          const a = Math.PI / 3 * k - Math.PI / 2;
          return `${(cx + Math.cos(a) * ch / 2).toFixed(1)},${(cy + Math.sin(a) * ch / 2).toFixed(1)}`;
        }).join(' ');
        // the base opacity keeps the tiers apart on the dark card: VRAM lighter, the rest dimmer
        const base = (tier[i] || 0) === 0 ? .45 : .3;
        pts.push(`<polygon points="${hex}" fill="${hv > .05 ? ember(Math.min(1, hv)) : TIER[tier[i] || 0]}" fill-opacity="${hv > .05 ? (.3 + .7 * hv).toFixed(2) : base}"/>`);
      }
      const svg = document.createElementNS(SVG, 'svg');
      svg.setAttribute('viewBox', `0 0 ${cols * sx + sx / 2} ${Math.ceil(tier.length / cols) * sy + ch * .25}`);
      svg.innerHTML = pts.join('');
      return svg;
    };

    return {
      needs: W['basalt'].needs,
      update() {
        const d = D.basalt;
        if (!d) { dot.className = 'bs-dot'; sum.replaceChildren(dot, ''); list.replaceChildren(h('div', 'empty', t('w.loading'))); return; }
        if (d.configured === false) {
          dot.className = 'bs-dot'; sum.replaceChildren(dot, '');
          list.replaceChildren(h('div', 'empty', tp('Set the server address in Settings › General › Basalt.')));
          return;
        }
        if (!d.connected) {
          // an address whose first refresh has not finished yet says loading; a failure says offline
          dot.className = 'bs-dot' + (d.error ? ' off' : '');
          sum.replaceChildren(dot, '');
          list.replaceChildren(h('div', 'empty', d.error ? tp('Basalt is offline.') : t('w.loading')));
          return;
        }
        // connected: the headline is the live speed, then the experts, the numbers, the models
        const busy = d.state === 'decoding' || d.state === 'prefill' || d.state === 'reading';
        dot.className = 'bs-dot' + (busy ? ' on' : '');
        // the state line, with the engine's version beside it the way llama-swap shows its own
        const stateText = d.loading ? tp('Loading…') : d.loaded ? (busy ? tp('Active') : tp('Loaded')) : tp('No model loaded');
        sum.replaceChildren(dot, stateText + (d.version ? ' · ' + d.version : ''));
        list.replaceChildren(hero, experts, stats, models);
        heroV.textContent = d.tokS != null ? String(Math.round(d.tokS)) : '—';
        sparkWrap.replaceChildren(spark(d.history && d.history.length ? d.history : [0]));
        const em = d.experts;
        show(experts, !!(em && em.tier && em.tier.length && em.routed));
        if (em && em.tier && em.routed) {
          expHeld.textContent = em.slots != null && em.total
            ? `${fmtN(em.slots)} / ${fmtN(em.total)} ${tp('in VRAM')}` : '';
          expMap.replaceChildren(hexMap(em.tier, em.routed));
          // the legend: where the last request's lookups were served, the shares the engine's big number shows
          const sums = [0, 0, 0, 0];
          for (let i = 0; i < em.routed.length; i++) sums[em.tier[i] || 0] += em.routed[i];
          const tot = sums.reduce((a, b) => a + b, 0);
          const names = [tp('VRAM'), tp('Peer card'), tp('CPU'), tp('SSD')];
          expLeg.replaceChildren(...sums
            .map((v, i) => [v, i])
            .filter(([v]) => tot && v / tot >= .01)
            .map(([v, i]) => {
              const sw = h('span', 'bs-sw');
              sw.style.background = TIER[i];
              return h('span', 'bs-leg-item', sw, `${names[i]} ${Math.round(v / tot * 100)}%`);
            }));
        }
        const s = d.slots || {};
        slotsV.textContent = s.total != null ? `${s.active ?? 0} / ${s.total}${s.queueDepth ? ' · ' + tp('queue') + ' ' + s.queueDepth : ''}` : '—';
        const kv = d.kv || {};
        kvV.textContent = kv.capacity ? `${fmtN(kv.used)} / ${fmtN(kv.capacity)}` : '—';
        const tt = d.totals || {};
        hitV.textContent = tt.prompt ? Math.round(((tt.reused || 0) / tt.prompt) * 100) + '%' : '—';
        reqV.textContent = fmtN(tt.requests);
        tokV.textContent = fmtN(tt.prompt);
        const ms = d.models || [];
        show(models, ms.length > 0);
        models.replaceChildren(...ms.map((m) => h('div', 'bs-model-row',
          h('span', 'bs-mdot' + (m.loaded ? ' loaded' : m.asleep ? ' asleep' : '')),
          h('span', 'bs-mid', m.id),
          h('span', 'bs-mstate', m.loaded ? tp('loaded') : m.asleep ? tp('asleep') : tp('unloaded')))));
      },
      destroy() { },
    };
  },
};
