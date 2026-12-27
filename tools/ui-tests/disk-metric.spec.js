const { test, expect } = require('@playwright/test');

// The disk metric (#1884) on the Metric tile, Gauge and Chart: used percentage and "used / total GB" from pc.disks,
// on the drive the Drive option picks (empty = the system drive). The demo reports C: 612/1000, D: 1450/2000 and
// E: 310/4000 GB.
async function show(page, widgets, display) {
  await page.goto('/panel/style.css');
  await page.evaluate(({ widgets, display }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], ...(display ? { display } : {}),
      pages: [{ id: 'disks', title: 'Disks', widgets }] }));
  }, { widgets, display });
  await page.goto('/panel/');
}

/** A state from the agent with these disks; its ts stays ahead of the demo's own states. */
const report = (page, disks) => page.evaluate(async (disks) => {
  const m = await import('/panel/main.js');
  m.applyState({ ...m.D.state, ts: Date.now() + 8000, pc: { ...m.D.state.pc, disks, seq: (m.D.state.pc.seq || 0) + 1000 } });
}, disks);

test('the disk tile shows the system drive used percentage and used / total GB', async ({ page }) => {
  await show(page, [{ id: 'disk', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disk' } }]);
  const tile = page.locator('.w-stat');
  await expect(tile.locator('.t-label')).toHaveText('DISK · C:');
  await expect(tile.locator('.t-val')).toHaveText('61%');
  await expect(tile.locator('.t-sub')).toHaveText('612 / 1000 GB');
});

test('the Drive option picks the disk, and a drive that is gone shows no data instead of another one', async ({ page }) => {
  await show(page, [
    { id: 'd', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disk', drive: 'D:' } },
    { id: 'g', type: 'gauge', x: 3, y: 0, w: 2, h: 3, options: { metric: 'disk', drive: 'E:' } },
    { id: 'c', type: 'chart', x: 5, y: 0, w: 6, h: 3, options: { metrics: ['disk'], drive: 'D:' } },
  ]);
  const tile = page.locator('.w-stat');
  await expect(tile.locator('.t-label')).toHaveText('DISK · D:');
  await expect(tile.locator('.t-val')).toHaveText('73%');
  await expect(tile.locator('.t-sub')).toHaveText('1450 / 2000 GB');
  const gauge = page.locator('.w-gauge');
  await expect(gauge.locator('.g-label')).toHaveText('DISK · E:');
  await expect(gauge.locator('.g-val')).toHaveText('8%');
  await expect(gauge.locator('.g-sub')).toHaveText('310 / 4000 GB');
  const chart = page.locator('.w-chart');
  await expect(chart.locator('.s-label')).toHaveText('Disk');
  await expect(chart.locator('.s-name')).toHaveText('D:');
  await expect(chart.locator('.s-main b')).toHaveText('73');

  await report(page, [{ name: 'C:', usedGb: 500, totalGb: 1000 }]);
  await expect(tile.locator('.t-val b')).toHaveText('—');
  await expect(tile.locator('.t-sub')).toHaveText('No disk data');
  await expect(tile.locator('.t-label')).toHaveText('DISK');
});

test('the system drive is the one the agent marks, even when it is not C:', async ({ page }) => {
  await show(page, [{ id: 'disk', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disk' } }]);
  await report(page, [{ name: 'C:', usedGb: 900, totalGb: 1000 }, { name: 'D:', usedGb: 250, totalGb: 500, isSystem: true }]);
  const tile = page.locator('.w-stat');
  await expect(tile.locator('.t-label')).toHaveText('DISK · D:');
  await expect(tile.locator('.t-val')).toHaveText('50%');
  await expect(tile.locator('.t-sub')).toHaveText('250 / 500 GB');
});

test('without the mark (an older agent), the system drive is /, and the label stays plain', async ({ page }) => {
  await show(page, [{ id: 'disk', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disk' } }]);
  await report(page, [{ name: 'home', usedGb: 90, totalGb: 100 }, { name: '/', usedGb: 120, totalGb: 480 }]);
  const tile = page.locator('.w-stat');
  await expect(tile.locator('.t-val')).toHaveText('25%');
  await expect(tile.locator('.t-sub')).toHaveText('120 / 480 GB');
  await expect(tile.locator('.t-label')).toHaveText('DISK');
});

test('two mounts with the same short label are told apart by id, in selection and in history', async ({ page }) => {
  await show(page, [
    { id: 'a', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disk', drive: '/mnt/a/data' } },
    { id: 'b', type: 'gauge', x: 3, y: 0, w: 2, h: 3, options: { metric: 'disk', drive: '/mnt/b/data' } },
    { id: 'c', type: 'stat', x: 5, y: 0, w: 3, h: 2, options: { metric: 'disk', drive: 'data' } },
  ]);
  // both mounts are labelled "data"; only their ids (the full paths) differ
  await report(page, [
    { id: '/mnt/a/data', name: 'data', usedGb: 25, totalGb: 100 },
    { id: '/mnt/b/data', name: 'data', usedGb: 75, totalGb: 100 },
  ]);
  const tile = page.locator('.w-stat').first();
  await expect(tile.locator('.t-label')).toHaveText('DISK · data');
  await expect(tile.locator('.t-val')).toHaveText('25%');
  await expect(tile.locator('.t-sub')).toHaveText('25 / 100 GB');
  const gauge = page.locator('.w-gauge');
  await expect(gauge.locator('.g-label')).toHaveText('DISK · data');
  await expect(gauge.locator('.g-val')).toHaveText('75%');
  await expect(gauge.locator('.g-sub')).toHaveText('75 / 100 GB');
  // each id has its own series: a second sample moves each one separately, never a shared "data" series
  await report(page, [
    { id: '/mnt/a/data', name: 'data', usedGb: 30, totalGb: 100 },
    { id: '/mnt/b/data', name: 'data', usedGb: 80, totalGb: 100 },
  ]);
  const series = await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    return {
      a: m.hist[m.diskHistKey({ id: '/mnt/a/data', name: 'data' })],
      b: m.hist[m.diskHistKey({ id: '/mnt/b/data', name: 'data' })],
      byName: m.hist[m.diskHistKey('data')],
    };
  });
  expect(series.a).toEqual(expect.arrayContaining([25, 30]));
  expect(series.b).toEqual(expect.arrayContaining([75, 80]));
  expect(series.byName).toBeUndefined();
  await expect(tile.locator('.t-val')).toHaveText('30%');
  await expect(gauge.locator('.g-val')).toHaveText('80%');
});

test('the disk tile is translated', async ({ page }) => {
  await show(page, [{ id: 'disk', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'disk', drive: 'Z:' } }], { language: 'pt-BR' });
  const tile = page.locator('.w-stat');
  await expect(tile.locator('.t-sub')).toHaveText('Sem dados do disco');
});

test('the widget editor offers the Drive picker with the system drive and the listed disks', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg && cfg.pages);
  await page.evaluate(() => {
    const p = curPage();
    p.widgets.push({ id: 'disk-test', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'ram' } });
    selWidget = p.widgets.length - 1;
    renderInspector();
  });
  const inspector = page.locator('#inspector');
  const field = (label) => inspector.locator('.field', { has: page.getByText(label, { exact: true }) }).locator('select');
  await expect(field('Drive')).toHaveCount(0);
  await field('Metric').selectOption('disk');
  const drive = field('Drive');
  await expect(drive.locator('option')).toHaveText(['System drive (C:)', 'C:', 'D:', 'E:']);
  await expect(drive).toHaveValue('');
  await drive.selectOption('D:');
  await expect.poll(() => page.evaluate(() => curPage().widgets[selWidget].options)).toMatchObject({ metric: 'disk', drive: 'D:' });
});

test('the Drive picker carries ids and tells two same-labelled mounts apart', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => cfg && cfg.pages);
  await page.evaluate(() => {
    const p = curPage();
    p.widgets.push({ id: 'disk-test', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'ram' } });
    selWidget = p.widgets.length - 1;
    renderInspector();
    // the demo answers /api/state itself (in-page fetch): wrap it so the picker loads two mounts labelled "data"
    const demoFetch = window.fetch;
    window.fetch = (input, init) => String(input).includes('/api/state')
      ? Promise.resolve(new Response(JSON.stringify({ pc: { disks: [
          { id: '/mnt/a/data', name: 'data', usedGb: 25, totalGb: 100 },
          { id: '/mnt/b/data', name: 'data', usedGb: 75, totalGb: 100 },
        ] } }), { headers: { 'Content-Type': 'application/json' } }))
      : demoFetch(input, init);
  });
  const inspector = page.locator('#inspector');
  const field = (label) => inspector.locator('.field', { has: page.getByText(label, { exact: true }) }).locator('select');
  await field('Metric').selectOption('disk');
  const drive = field('Drive');
  await expect(drive.locator('option')).toHaveText(['System drive', 'data (/mnt/a/data)', 'data (/mnt/b/data)']);
  await expect.poll(async () => drive.locator('option').evaluateAll((os) => os.map((o) => o.value)))
    .toEqual(['', '/mnt/a/data', '/mnt/b/data']);
  await drive.selectOption('/mnt/b/data');
  await expect.poll(() => page.evaluate(() => curPage().widgets[selWidget].options)).toMatchObject({ metric: 'disk', drive: '/mnt/b/data' });
});

test('every language has the disk metric strings', async ({ page }) => {
  await page.goto('/panel/');
  const missing = await page.evaluate(() => {
    const I = window.PhoneBoxI18n;
    return I.LANGUAGES.flatMap(({ code }) => [
      ...['Disk used', 'Disk', 'Drive'].filter((k) => !I.CATALOG[code]?.[k]).map((k) => `${code} catalog: ${k}`),
      // English panel text is its own key
      ...(code === 'en' ? [] : ['Disk', 'No disk data']).filter((k) => !I.PANEL[code]?.[k]).map((k) => `${code} panel: ${k}`),
    ]);
  });
  expect(missing).toEqual([]);
});

test('a drive that leaves the list drops its history so returning later starts fresh', async ({ page }) => {
  await show(page, [
    { id: 'c', type: 'chart', x: 0, y: 0, w: 6, h: 3, options: { metrics: ['disk'], drive: 'E:' } },
  ]);
  await report(page, [
    { name: 'C:', usedGb: 500, totalGb: 1000, isSystem: true },
    { name: 'E:', usedGb: 800, totalGb: 1000 },
  ]);
  await report(page, [
    { name: 'C:', usedGb: 500, totalGb: 1000, isSystem: true },
    { name: 'E:', usedGb: 850, totalGb: 1000 },
  ]);
  const before = await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    return { e: m.hist[m.diskHistKey('E:')], c: m.hist[m.diskHistKey('C:')] };
  });
  expect(before.e.slice(-2)).toEqual([80, 85]);
  expect(before.c.length).toBeGreaterThan(0);

  // E: is disconnected: its series must be dropped while C: stays
  await report(page, [{ name: 'C:', usedGb: 500, totalGb: 1000, isSystem: true }]);
  const whileGone = await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    return { hasE: Object.prototype.hasOwnProperty.call(m.hist, m.diskHistKey('E:')), cLen: m.hist[m.diskHistKey('C:')].length };
  });
  expect(whileGone.hasE).toBe(false);
  expect(whileGone.cLen).toBeGreaterThan(0);

  // E: comes back later at 20%: its history must only hold the fresh reading, never the old 80/85
  await report(page, [
    { name: 'C:', usedGb: 500, totalGb: 1000, isSystem: true },
    { name: 'E:', usedGb: 200, totalGb: 1000 },
  ]);
  const after = await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    return m.hist[m.diskHistKey('E:')];
  });
  expect(after).toEqual([20]);
});
