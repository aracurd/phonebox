const { test, expect } = require('@playwright/test');

async function show(page, widget) {
  await page.goto('/panel/style.css');
  await page.evaluate((widget) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'metrics', title: 'Metrics', widgets: [{ id: 'w', x: 0, y: 0, w: 6, h: 4, ...widget }] }] }));
  }, widget);
  await page.goto('/panel/');
}

for (const [type, selector] of [['stat', '.t-label'], ['gauge', '.g-label'], ['chart', '.multi']]) {
  test(type + ' identifies the selected CPU core', async ({ page }) => {
    await show(page, { type, options: { metric: 'cpuclockcore', metrics: ['cpuclock', 'cpuclockavg', 'cpuclockcore'], cpuCore: 7 } });
    await expect(page.locator(selector).last()).toContainText('CPU core clock #7');
    await expect(page.locator('.w').first()).toContainText(/\d\.\d{2}\s*GHz/);
  });
}

test('clock histories follow sensor numbers and clear on missing data', async ({ page }) => {
  await page.goto('/panel/');
  await expect(page.locator('.w').first()).toBeVisible();
  const result = await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    let ts = 9000000000000;
    const frame = (cpuCores) => {
      const s = { ts: ts++, host: 'test', evSeq: 0, pc: { ramUsedGb: 1, ramTotalGb: 2, cpuCores } };
      m.applyState(s);
      return s;
    };
    const core = (cpuCore) => m.metricOf('cpuclockcore', { cpuCore });
    const a = { number: 7, clockMhz: 4800 }, b = { number: 0, clockMhz: 3200 };
    frame([]);
    const s = frame([a, b, null, { number: 2, clockMhz: 0 }, { number: 3, clockMhz: Infinity }]);
    const values = [m.METRICS.cpuclock, m.METRICS.cpuclockavg, core(0), core(7), core(1)].map(x => m.metricText(x, s)[0]);
    for (let i = 0; i < 91; i++) frame([b, a]);
    const count = m.hist[core(7).hist].length;
    const missing = core(7).val(frame([b]));
    const cleared = !m.hist[core(7).hist]?.length;
    frame();
    return { values, count, missing, cleared, remaining: m.hist.cpuclock.length + m.hist.cpuclockavg.length };
  });
  expect(result).toEqual({ values: ['4.80', '4.00', '3.20', '4.80', '—'], count: 90, missing: null, cleared: true, remaining: 0 });
});

test('the editor only asks for a core when needed and preserves zero', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg && cfg.pages);
  await page.evaluate(() => {
    const p = curPage();
    p.widgets.push({ id: 'clock-test', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'cpuclockavg' } });
    selWidget = p.widgets.length - 1;
    renderInspector();
  });
  const field = (label) => page.locator('#inspector .field', { has: page.getByText(label, { exact: true }) });
  await expect(field('Core number')).toHaveCount(0);
  await field('Metric').locator('select').selectOption('cpuclockcore');
  const input = field('Core number').locator('input');
  await input.fill('0');
  await input.blur();
  await expect.poll(() => page.evaluate(() => curPage().widgets[selWidget].options.cpuCore)).toBe(0);
});

test('the clock choices are translated in Settings and on the panel', async ({ page }) => {
  await page.goto('/panel/');
  const missing = await page.evaluate(() => {
    const I = window.PhoneBoxI18n;
    const names = ['CPU clock (max)', 'CPU clock (avg)', 'CPU core clock'];
    return I.LANGUAGES.filter(({ code }) => !I.CATALOG[code]?.['Core number'] ||
      names.some(k => !I.CATALOG[code]?.[k] || (code !== 'en' && !I.PANEL[code]?.[k])));
  });
  expect(missing).toEqual([]);
});
