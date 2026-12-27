// The full-screen card for a session's messages (#2076): Settings › Display › Finished message › Full-screen card. It takes
// the place of the finished, needs-input and failed toasts with the same timing: it rises over the panel, stays as long as
// that toast would (or until tapped), and a tap closes it. A message while it is up replaces it and counts "+1". It sits
// under the night screen as the toast does, and its line is said once through #finishCardStatus rather than read out
// part by part as the card changes.

let card = null;
let closeTimer = 0;
let hideTimer = 0;
let more = 0;
let tapped = null; // what a tap does besides closing the card

function build() {
  card = document.createElement('div');
  card.id = 'finishCard';
  card.className = 'fcard';
  card.hidden = true;
  card.innerHTML = '<div class="fc-box"><div class="fc-icon"></div><div class="fc-text">'
    + '<div class="fc-top"><span class="fc-meta"></span><span class="fc-more"></span></div>'
    + '<div class="fc-name"></div><div class="fc-state"></div><div class="fc-detail"></div></div>'
    + '<div class="fc-bar"><i></i></div></div>';
  const tap = () => { const act = tapped; if (closeFinishCard()) act?.(); };
  card.onclick = (e) => { e.stopPropagation(); tap(); };
  card.onkeydown = (e) => {
    if (covered()) return; // the keys belong to what is drawn over the card, even while the card keeps the focus
    // the panel's own Escape would open the overview or close what the card covers
    if (e.key === 'Enter' || e.key === ' ' || e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); if (e.key === 'Escape') closeFinishCard(); else tap(); }
  };
  document.body.append(card);
  return card;
}

const isOpen = () => !!card && !card.hidden && !card.classList.contains('closing');
// what is drawn over the card: a permission prompt, the night screen, the idle dimmer, the note editor
function covered() {
  const approval = document.getElementById('approval'), body = document.body.classList;
  return (!!approval && !approval.hidden) || body.contains('night') || body.contains('dimmed')
    || !!document.querySelector('.note-edit');
}

/** Escape or Back: closes the card when it is up and nothing is drawn over it. True when it closed. */
export function closeTopFinishCard() {
  return isOpen() && !covered() && closeFinishCard();
}

/** Closes the card, if it is up: it sinks and fades, then leaves the page reachable again. True when it was up. */
export function closeFinishCard() {
  if (!isOpen()) return false;
  clearTimeout(closeTimer);
  card.classList.add('closing');
  card.classList.remove('on');
  card.removeAttribute('role');
  card.removeAttribute('tabindex');
  if (document.activeElement === card) card.blur();
  const status = document.getElementById('finishCardStatus');
  if (status) status.textContent = '';
  clearTimeout(hideTimer);
  hideTimer = setTimeout(() => {
    card.hidden = true;
    card.classList.remove('closing');
    more = 0;
  }, 400);
  return true;
}

/**
 * Shows the card. `kind` is ok (finished, green), wait (needs your input, amber) or err (failed, red); `pic` is the
 * state's icon; `meta` the tool and the time above the name; `say` the one line a screen reader hears. `seconds` is
 * how long it stays (Infinity: until tapped); `onTap` runs when a tap closes it.
 */
export function showFinishCard({ kind = 'ok', pic = null, meta = '', name = '', state = '', detail = '', say = '', seconds = 3, onTap = null }) {
  tapped = onTap;
  const c = card || build();
  more = isOpen() ? more + 1 : 0;
  clearTimeout(hideTimer);
  clearTimeout(closeTimer);
  c.dataset.kind = kind;
  c.querySelector('.fc-icon').replaceChildren(...(pic ? [pic] : []));
  c.querySelector('.fc-meta').textContent = meta;
  c.querySelector('.fc-more').textContent = more ? '+' + more : '';
  c.querySelector('.fc-name').textContent = name;
  c.querySelector('.fc-state').textContent = state;
  c.querySelector('.fc-detail').textContent = detail;
  const finite = Number.isFinite(seconds);
  const ms = Math.max(1, finite ? seconds : 1) * 1000;
  const bar = c.querySelector('.fc-bar');
  bar.hidden = !finite;
  bar.firstElementChild.style.animationDuration = ms + 'ms';
  // restart the time bar for the new message
  bar.classList.remove('run');
  c.classList.remove('closing');
  c.hidden = false;
  c.setAttribute('role', 'button');
  c.tabIndex = 0;
  void c.offsetWidth; // draw the card's start before it rises
  bar.classList.add('run');
  c.classList.add('on');
  const status = document.getElementById('finishCardStatus');
  if (status) status.textContent = say;
  if (finite) closeTimer = setTimeout(closeFinishCard, ms);
}
