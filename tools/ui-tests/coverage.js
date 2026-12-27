// JS coverage of the panel and settings page, from the UI tests themselves.
//
// Playwright records precise V8 coverage of every script a page runs; this turns truthy
// block counts into per-line hits, keeps only this repository's own scripts and adds them
// up over all specs. A file with a spec:
//     const { startCoverage, stopCoverage } = require('./coverage');
//     test.afterEach(async ({ page }) => ...)          // or call stopCoverage in afterAll
//     test('...', async ({ page }) => {
//       await startCoverage(page);
//       ...
//       await stopCoverage(page);                     // merges into the shared total
//     });
// The total is written when UI_COVERAGE_JSON is set (see coverage.ps1), as
//     { "files": { "www/main.js": { "total": 100, "covered": 80 }, ... } }
const fs = require('fs');
const path = require('path');

const ROOT = path.resolve(__dirname, '..', '..');
const WWW = path.join(ROOT, 'android', 'app', 'src', 'main', 'assets', 'www');
const SETTINGS = path.join(ROOT, 'agent', 'PhoneBox.Agent', 'settings.html');

const files = new Map(); // source path -> { executable: Set, hits: Set }

function sourceFor(url) {
  let u;
  try {
    u = new URL(url);
  } catch {
    return null;
  }
  if (u.protocol !== 'http:' && u.protocol !== 'https:') return null;
  const p = decodeURIComponent(u.pathname);
  if (p.endsWith('/settings/') || p.endsWith('/settings/index.html')) return SETTINGS;
  if (!p.endsWith('.js') && !p.endsWith('.html')) return null;
  const candidate = path.join(WWW, p.replace(/^\/panel\//, '').replace(/^\//, ''));
  if (!(candidate.startsWith(WWW) || candidate === SETTINGS)) return null;
  // the demo serves scripts built from other sources (tools/pages/demo.js): only real files are measured
  return fs.existsSync(candidate) ? candidate : null;
}

function linesOf(entry) {
  // V8 reports functions as { functionName, ranges: [{ startOffset, endOffset, count }] }, nested:
  // the outermost range is the whole script (count 1 once loaded), an uncalled function inside it is
  // a smaller range with count 0. A line takes the count of the INNERMOST range covering it, so
  // painting from the largest span to the smallest leaves the innermost count on each line.
  const text = entry.source;
  const lineAt = (offset) => text.slice(0, offset).split('\n').length;
  const ranges = [];
  for (const fn of entry.functions || []) {
    for (const range of fn.ranges || []) ranges.push(range);
  }
  ranges.sort((a, b) => (b.endOffset - b.startOffset) - (a.endOffset - a.startOffset));
  const counts = new Map(); // line -> innermost count
  for (const range of ranges) {
    const from = lineAt(range.startOffset);
    const to = lineAt(range.endOffset);
    for (let line = from; line <= to; line++) counts.set(line, range.count);
  }
  const executable = new Set(counts.keys());
  const hits = new Set([...counts].filter(([, count]) => count > 0).map(([line]) => line));
  return { executable, hits };
}

async function startCoverage(page) {
  await page.coverage.startJSCoverage({ resetOnNavigation: false, reportAnonymousScripts: false });
}

async function stopCoverage(page) {
  const entries = await page.coverage.stopJSCoverage();
  for (const entry of entries) {
    const source = sourceFor(entry.url);
    if (!source) continue;
    if (!files.has(source)) files.set(source, { executable: new Set(), hits: new Set() });
    const acc = files.get(source);
    const { executable, hits } = linesOf(entry);
    for (const line of executable) acc.executable.add(line);
    for (const line of hits) acc.hits.add(line);
  }
}

function flush() {
  const out = {};
  for (const [source, acc] of files) {
    const rel = path.relative(ROOT, source).split(path.sep).join('/');
    out[rel] = { total: acc.executable.size, covered: acc.hits.size };
  }
  const json = { files: out };
  if (process.env.UI_COVERAGE_JSON) {
    // Playwright runs specs in several workers, each with its own afterAll: one file per worker (and retry),
    // merged afterwards by tests/coverage.ps1, so a worker's total never overwrites another's.
    const base = process.env.UI_COVERAGE_JSON.replace(/\.json$/i, '');
    const id = `${process.env.TEST_WORKER_INDEX ?? 'x'}-${process.pid}-${Date.now()}`;
    fs.writeFileSync(`${base}-${id}.json`, JSON.stringify(json, null, 2));
  }
  return json;
}

module.exports = { startCoverage, stopCoverage, flush, sourceFor };
