// index.html's boot watchdog reported "the panel did not finish booting in 8s" on slow phones that finished a little
// later (#1652: 8.7 MB of script, 70 locale scripts, no code cache). A page that is still loading has not failed yet:
// the check waits (every 2 s, 40 s at most) and reports at once only when the page is complete and the panel is not up.
const { test, expect } = require('@playwright/test');

test('all packaged panel scripts are deferred and ordered', async ({ page }) => {
  const file = require('path').join(__dirname, '../../android/app/src/main/assets/www/index.html');
  const blocking = await page.evaluate(html => {
    const doc = new DOMParser().parseFromString(html, 'text/html');
    // The main module is deferred by definition. Every classic script needs an explicit defer.
    return [...doc.querySelectorAll('script[src]')]
      .filter(s => s.async || !(s.defer || (s.type === 'module' && s.getAttribute('src') === 'main.js')))
      .map(s => s.getAttribute('src'));
  }, require('fs').readFileSync(file, 'utf8'));
  expect(blocking).toEqual([]);
});

for (const stalledFile of ['compat.js', 'cq-units.js', 'grid.js']) {
  test(`Android recovers a stalled ${stalledFile} using only packaged assets (#1919)`, async ({ page }) => {
    const origin = 'http://appassets.androidplatform.net';
    const root = origin + '/assets/www/';
    const reads = [];
    const scripts = new Set();
    await page.addInitScript(() => {
      window.Android = {};
      window.executions = [];
      performance.setResourceTimingBufferSize(1000);
      const fetch = window.fetch;
      window.fetch = (url, opts) => {
        if (String(url).startsWith('/agent/api/')) {
          if (opts.method === 'GET') window.lastPanelRead = opts.keepalive;
          return Promise.resolve(new Response('{}', { headers: { 'Content-Type': 'application/json' } }));
        }
        if (!opts.keepalive) throw new Error('ordinary fetch stalled');
        return fetch(url, opts);
      };
    });
    let release;
    await page.route('**/*', async route => {
      const req = route.request();
      if (!req.url().startsWith(root)) return route.abort();
      const file = req.url().slice(root.length);
      const path = require('path').join(__dirname, '../../android/app/src/main/assets/www', file);
      if (!file.endsWith('.js')) return route.fulfill({ path });
      scripts.add(file);
      if (req.resourceType() === 'fetch') reads.push(file);
      // Instrument both the original response and the replacement, including the module graph.
      const body = `window.executions.push(${JSON.stringify(file)});\n` + require('fs').readFileSync(path, 'utf8');
      const respond = () => route.fulfill({ contentType: 'text/javascript', body });
      if (req.resourceType() === 'script' && file === stalledFile) release = respond;
      else await respond();
    });
    try {
      await page.goto(root + 'index.html', { waitUntil: 'commit' });
      if (stalledFile === 'cq-units.js') {
        // Later scripts have arrived but must still be waiting behind cq-units.js.
        await page.waitForFunction(() => window.executions.includes('compat.js') && ['icons.js', 'main.js'].every(name =>
          performance.getEntriesByName(new URL(name, location.href).href).some(e => e.initiatorType === 'script')));
        expect(await page.evaluate(() => window.executions)).toEqual(['compat.js']);
      }
      await page.waitForFunction(() => window.__pbUp && window.lastPanelRead, null, { timeout: 20000 });
      await release();
      release = null;
      await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
      expect(await page.evaluate(() => window.executions.slice().sort())).toEqual([...scripts].sort());
      expect(reads.filter(name => name === 'main.js')).toHaveLength(1);
      expect(reads.filter(name => name === 'compat.js')).toHaveLength(stalledFile === 'compat.js' ? 1 : 0);
      expect(reads.filter(name => name === 'icons.js')).toHaveLength(stalledFile === 'grid.js' ? 0 : 1);
      await expect(page.locator('#jsfail')).toBeHidden();
    } finally { if (release) await release(); }
  });
}

test('recovery reads packaged scripts at most one folder below widgets/ (#2261)', async ({ page }) => {
  const root = 'http://appassets.androidplatform.net/assets/www/';
  await page.addInitScript(() => { window.Android = {}; });
  let main = '';
  const reads = [];
  await page.route('**/*', (route) => {
    const req = route.request(), file = req.url().slice(root.length);
    if (file === 'index.html') return route.fulfill({ path: require('path').join(__dirname, '../../android/app/src/main/assets/www/index.html') });
    if (req.resourceType() === 'fetch') {
      reads.push(req.url());
      return route.fulfill({ contentType: 'text/javascript', body: file === 'main.js' ? main : '' });
    }
    return route.fulfill({ body: '' });
  });
  await page.goto(root + 'index.html');
  const recover = (spec) => {
    main = `import '${spec}';\n`;
    return page.evaluate(() => window.__pbRecover().then(() => 'read', (e) => e.message));
  };
  for (const spec of ['./grid.js', './widgets/basic.js', './widgets/numpad/widget.js']) {
    expect(await recover(spec), spec).toBe('read');
    expect(reads).toContain(new URL(spec, root).href);
  }
  reads.length = 0;
  for (const spec of ['./widgets/numpad/more/widget.js', './other/widget.js', './widgets/a.b/widget.js']) {
    expect(await recover(spec), spec).toBe('Bad panel asset');
  }
  // a script tag's path reaches the check as written, an import's is resolved first
  for (const src of ['widgets/../grid.js', 'widgets/numpad/../basic.js', '../grid.js']) {
    await page.evaluate((src) => {
      const el = document.createElement('script');
      el.id = 'bad'; el.defer = true; el.setAttribute('src', src);
      document.head.append(el);
    }, src);
    expect(await recover('./main.js'), src).toBe('Bad panel asset');
    await page.evaluate(() => document.getElementById('bad').remove());
  }
  expect([...new Set(reads)]).toEqual([root + 'main.js']);
});

const FAIL = /the panel did not finish booting/;

test('recent execution postpones recovery and renewed progress cancels takeover', async ({ page }) => {
  const root = 'http://appassets.androidplatform.net/assets/www/';
  await page.addInitScript(() => { window.Android = {}; });
  let release, resume, finishRead;
  const gate = new Promise(resolve => { release = resolve; });
  const second = new Promise(resolve => { resume = resolve; });
  const staging = new Promise(resolve => { finishRead = resolve; });
  const reads = [];
  await page.route('**/*', async route => {
    const req = route.request();
    const file = req.url().slice(root.length);
    if (req.resourceType() === 'fetch') {
      reads.push(file);
      if (file === 'main.js') await staging;
      return route.fulfill({ contentType: 'text/javascript', body: 'window.replaced = true;' });
    }
    if (file === 'compat.js') await gate;
    if (file === 'cq-units.js') await second;
    if (file === 'locale-existing.js') return new Promise(() => {});
    if (file === 'index.html') return route.fulfill({ path: require('path').join(__dirname, '../../android/app/src/main/assets/www', file) });
    return route.fulfill({ contentType: 'text/javascript', body: `window.ran = ${JSON.stringify(file)};` });
  });
  await frozenClock(page);
  await page.goto(root + 'index.html', { waitUntil: 'commit' });
  await started(page);
  await page.evaluate(() => {
    const recover = window.__pbRecover;
    window.__pbRecover = () => (window.attempt = recover());
  });
  await page.clock.runFor(6000);
  release();
  await expect.poll(() => page.evaluate(() => window.ran)).toBe('compat.js');
  await page.clock.runFor(7500);
  expect(reads).toEqual([]);
  await page.clock.runFor(1000);
  await expect.poll(() => reads).toEqual(['main.js']);
  resume();
  await expect.poll(() => page.evaluate(() => window.ran)).toBe('cq-units.js');
  finishRead();
  await page.evaluate(() => window.attempt);
  expect(await page.evaluate(() => document.readyState)).toBe('interactive');
  expect(await page.evaluate(() => window.__pbRecovered)).toBeFalsy();
});

test('a failed recovery read is reported only if normal startup has not succeeded', async ({ page }) => {
  const root = 'http://appassets.androidplatform.net/assets/www/';
  await page.addInitScript(() => {
    window.Android = {};
    window.fetch = () => new Promise((_, reject) => {
      window.failRead = () => reject(new Error('asset unavailable'));
    });
  });
  await page.route('**/*', route => {
    if (route.request().url() === root + 'index.html') {
      return route.fulfill({ path: require('path').join(__dirname, '../../android/app/src/main/assets/www/index.html') });
    }
    if (route.request().resourceType() === 'script') return new Promise(() => {});
    return route.fulfill({ body: '' });
  });
  await frozenClock(page);
  for (const up of [false, true]) {
    await page.goto(root + 'index.html', { waitUntil: 'commit' });
    await started(page);
    await page.clock.runFor(8500);
    await page.evaluate(ready => {
      window.__pbUp = ready;
      window.failRead();
    }, up);
    await page.clock.runFor(1);
    const warning = page.locator('#jsfail');
    if (up) await expect(warning).toBeHidden();
    else await expect(warning).toContainText('Panel recovery: asset unavailable');
  }
});

test('normal startup clears an earlier recovery failure on the same page', async ({ page }) => {
  const root = 'http://appassets.androidplatform.net/assets/www/';
  await page.addInitScript(() => { window.Android = {}; });
  let release;
  const gate = new Promise(resolve => { release = resolve; });
  await page.route('**/*', async route => {
    const req = route.request();
    if (!req.url().startsWith(root)) return route.fulfill({ json: {} });
    const file = req.url().slice(root.length);
    if (file === 'main.js') {
      if (req.resourceType() === 'fetch') return route.fulfill({ status: 503, body: '' });
      await gate;
    }
    return route.fulfill({ path: require('path').join(__dirname, '../../android/app/src/main/assets/www', file) });
  });
  await frozenClock(page);
  try {
    await page.goto(root + 'index.html', { waitUntil: 'commit' });
    await started(page);
    await page.clock.runFor(8500);
    await expect(page.locator('#jsfail')).toContainText('Panel recovery: main.js 503');
  } finally { release(); }
  await page.clock.resume();
  await page.waitForFunction(() => window.__pbUp === true);
  await expect(page.locator('#jsfail')).toBeHidden();
});

// the page's clock stands still until the test moves it, so the 8 s and 40 s do not depend on how fast the page loads
async function frozenClock(page) {
  await page.clock.install({ time: 0 });
  await page.clock.pauseAt(1000);
}
// the watchdog script sits right after the failure box: once the box is there the check has been scheduled
const started = (page) => page.waitForSelector('#jsfail', { state: 'attached' });

test('a panel still loading at 8 s shows no failure and starts normally once it arrives', async ({ page }) => {
  test.setTimeout(60_000);
  let release;
  const gate = new Promise((resolve) => { release = resolve; });
  // main.js is the panel's module: until it arrives the document is still loading and __pbUp is false
  await page.route('**/panel/main.js*', async (route) => { await gate; await route.continue(); });
  await frozenClock(page);
  const loading = page.goto('/panel/', { waitUntil: 'commit' });
  await started(page);
  await page.clock.runFor(8_500);
  expect(await page.evaluate(() => document.readyState)).not.toBe('complete');
  await expect(page.locator('#jsfail')).toBeHidden();
  // it keeps waiting while the page is still loading
  await page.clock.runFor(10_000);
  await expect(page.locator('#jsfail')).toBeHidden();
  await page.clock.resume();
  release();
  await loading;
  await page.waitForFunction(() => window.__pbUp === true);
  await expect(page.locator('#jsfail')).toBeHidden();
});

test('a page that stays unfinished is reported at the 40 s cap', async ({ page }) => {
  test.setTimeout(60_000);
  await page.route('**/panel/main.js*', () => new Promise(() => {})); // never answers
  await frozenClock(page);
  void page.goto('/panel/', { waitUntil: 'commit' }).catch(() => {});
  await started(page);
  await page.clock.runFor(30_000);
  await expect(page.locator('#jsfail')).toBeHidden();
  await page.clock.runFor(12_000);
  await expect(page.locator('#jsfail')).toContainText('the panel did not finish booting in 4');
});

test('a boot that failed on a finished page is reported at 8 s', async ({ page }) => {
  // main.js loads but throws before the end of its boot: the page completes, __pbUp stays false
  await page.route('**/panel/main.js*', (route) => route.fulfill({ contentType: 'text/javascript', body: 'throw new Error("boom on purpose");' }));
  await frozenClock(page);
  await page.goto('/panel/');
  await page.waitForFunction(() => document.readyState === 'complete');
  await page.clock.runFor(7_000);
  await expect(page.locator('#jsfail')).not.toContainText('did not finish booting');
  await page.clock.runFor(2_000);
  await expect(page.locator('#jsfail')).toContainText(FAIL);
  await expect(page.locator('#jsfail')).toContainText('in 8s');
  expect(await page.evaluate(() => window.__pbUp)).toBeFalsy();
});

// a page that is hidden (the screen off, another app in front) is not reported, and the time it was hidden does not
// count against the 40 s cap
const hideable = (page) => page.addInitScript(() => {
  window.__hidden = true;
  Object.defineProperty(Document.prototype, 'hidden', { configurable: true, get() { return window.__hidden; } });
});

test('a page that loads while hidden is not reported until it has been visible for 40 s', async ({ page }) => {
  test.setTimeout(60_000);
  await page.route('**/panel/main.js*', () => new Promise(() => {}));
  await hideable(page);
  await frozenClock(page);
  void page.goto('/panel/', { waitUntil: 'commit' }).catch(() => {});
  await started(page);
  await page.clock.runFor(60_000);
  await expect(page.locator('#jsfail')).toBeHidden();
  await page.evaluate(() => { window.__hidden = false; });
  await page.clock.runFor(30_000);
  await expect(page.locator('#jsfail')).toBeHidden();
  await page.clock.runFor(14_000);
  await expect(page.locator('#jsfail')).toContainText(FAIL);
});

test('a failed boot is reported when the hidden page comes back, not before', async ({ page }) => {
  await page.route('**/panel/main.js*', (route) => route.fulfill({ contentType: 'text/javascript', body: 'throw new Error("boom on purpose");' }));
  await hideable(page);
  await frozenClock(page);
  await page.goto('/panel/');
  await page.waitForFunction(() => document.readyState === 'complete');
  await page.clock.runFor(20_000);
  await expect(page.locator('#jsfail')).not.toContainText('did not finish booting');
  await page.evaluate(() => { window.__hidden = false; });
  await page.clock.runFor(2_000);
  await expect(page.locator('#jsfail')).toContainText(FAIL);
});
