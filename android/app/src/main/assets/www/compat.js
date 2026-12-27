// Compatibility shims for old Android System WebViews.
//
// The panel needs a few DOM and ES APIs that shipped after Chromium 83, which is what older phones such as a Redmi
// Note 7 are stuck on (the system WebView cannot always be updated there). Without these the module throws on the
// first call and the whole panel stays black. Loaded as a classic script before i18n.js and main.js.
(function () {
  // Element.replaceChildren — Chromium 86. Used all over the panel's render paths.
  var proto = window.Element && window.Element.prototype;
  if (proto && typeof proto.replaceChildren !== 'function') {
    var replaceChildren = function () {
      while (this.firstChild) this.removeChild(this.firstChild);
      if (arguments.length) this.append.apply(this, arguments);
    };
    [window.Element, window.Document, window.DocumentFragment].forEach(function (ctor) {
      if (ctor && ctor.prototype && typeof ctor.prototype.replaceChildren !== 'function') {
        ctor.prototype.replaceChildren = replaceChildren;
      }
    });
  }

  // Array.prototype.at — Chromium 92.
  if (!Array.prototype.at) {
    Array.prototype.at = function (index) {
      var length = this.length >>> 0;
      var k = Math.trunc(index) || 0;
      if (k < 0) k += length;
      return k < 0 || k >= length ? undefined : this[k];
    };
  }

  // String.prototype.replaceAll — Chromium 85.
  if (!String.prototype.replaceAll) {
    String.prototype.replaceAll = function (search, replacement) {
      if (search instanceof RegExp) {
        if (!search.global) throw new TypeError('replaceAll must be called with a global RegExp');
        return this.replace(search, replacement);
      }
      return this.split(String(search)).join(replacement);
    };
  }

  // :focus-visible — Chromium 86. An older engine drops every rule that names it, and the panel's buttons that turn
  // the browser's own outline off then show no focus at all from a keyboard. Each such rule has a twin for
  // .pb-focus-visible (old-engine-css.spec.js keeps them paired), and this puts that class on what the keyboard focused.
  var focusVisible = true;
  try { document.querySelector(':focus-visible'); } catch (_) { focusVisible = false; }
  if (!focusVisible) {
    var keyboard = false, marked = null;
    var mark = function (el) {
      if (marked && marked !== el) marked.classList.remove('pb-focus-visible');
      marked = el && el !== document.body && el !== document.documentElement && el.classList ? el : null;
      if (marked) marked.classList.add('pb-focus-visible');
    };
    // a key also marks what already has the focus: a button that was tapped and then gets a key shows its ring
    document.addEventListener('keydown', function (e) {
      if (e.metaKey || e.altKey || e.ctrlKey) return;
      keyboard = true;
      mark(document.activeElement);
    }, true);
    // a tap takes the mark off, also from what keeps the focus (a slider scrubbed after the keyboard reached it)
    ['mousedown', 'pointerdown', 'touchstart'].forEach(function (type) {
      document.addEventListener(type, function () { keyboard = false; mark(null); }, true);
    });
    document.addEventListener('focusin', function (e) { if (keyboard) mark(e.target); }, true);
    document.addEventListener('focusout', function (e) { if (e.target === marked) mark(null); }, true);
  }
})();
