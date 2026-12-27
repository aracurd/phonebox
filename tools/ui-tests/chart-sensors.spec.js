const { test, expect } = require('@playwright/test');

test('every chart area is painted before the first metric line', async ({ page }) => {
  await page.goto('/panel/');
  const painted = await page.evaluate(async () => {
    const { chart } = await import('/panel/main.js');
    const order = [];
    const context = {
      clearRect() {}, beginPath() {}, moveTo() {}, lineTo() {}, closePath() {},
      createLinearGradient: () => ({ addColorStop() {} }),
      fill: () => order.push('area'),
      stroke: () => order.push(context.strokeStyle),
    };
    const canvas = { clientWidth: 200, clientHeight: 100, getContext: () => context };
    chart(canvas, [
      { data: [78, 79, 78], color: '#ffcc00', max: 100 },
      { data: [80, 77, 80], color: '#00cc00', max: 100 },
    ]);
    return order;
  });
  expect(painted).toEqual(['area', 'area', '#ffcc00', '#00cc00']);
});

test('chart hideTitle option hides the header row only when strictly true', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'charts', title: 'Charts', widgets: [
        { id: 'default-multi', type: 'chart', x: 0, y: 0, w: 3, h: 3, options: { metrics: ['ram', 'cpu'] } },
        { id: 'non-bool', type: 'chart', x: 3, y: 0, w: 3, h: 3, options: { metrics: ['ram', 'cpu'], hideTitle: 'yes' } },
        { id: 'hidden-multi', type: 'chart', x: 6, y: 0, w: 3, h: 3, options: { metrics: ['ram', 'cpu'], hideTitle: true } },
        { id: 'hidden-single', type: 'chart', x: 9, y: 0, w: 3, h: 3, options: { metrics: ['ram'], hideTitle: true } },
      ] }]
    }));
  });
  await page.goto('/panel/');
  const cards = page.locator('.w-chart');
  await expect(cards).toHaveCount(4);

  // Default and non-boolean values keep the header row and title
  await expect(cards.nth(0).locator('.s-head')).toHaveCount(1);
  await expect(cards.nth(0).locator('.s-label')).toHaveText('Memory · Processor');
  await expect(cards.nth(1).locator('.s-head')).toHaveCount(1);

  // hideTitle: true removes the header row for both multi- and single-metric charts
  await expect(cards.nth(2).locator('.s-head')).toHaveCount(0);
  await expect(cards.nth(2).locator('.s-main .multi')).toHaveCount(2);
  await expect(cards.nth(3).locator('.s-head')).toHaveCount(0);
  await expect(cards.nth(3).locator('.s-main b')).toBeVisible();
});

test('Pages shows Windows sensor setup and the state reported by the agent', async ({ page }) => {
  await page.goto('/settings/');
  // the page asks for the same report by itself: the first answer is waited for, and every later one is the test's
  await expect(page.locator('#ver')).toHaveText(/^v\d/);
  await page.evaluate(() => {
    const read = window.fetch;
    window.fetch = (input, ...rest) => input === '/api/info' && window.__report
      ? Promise.resolve(Response.json(window.__report)) : read(input, ...rest);
  });
  const report = (os, lhm, source = null) => page.evaluate(async (r) => {
    window.__report = r;
    await loadInfo();
  }, { os, sensors: { lhm, source }, devices: [], version: 'test' });
  await report('windows', 'unavailable');
  const help = page.locator('#lhmHelp');
  await expect(help).toBeVisible();
  await expect(help).toContainText('Options › Remote Web Server › Run on port 8085');
  await expect(help.getByRole('link', { name: 'LibreHardwareMonitor' })).toHaveAttribute('href',
    'https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases');
  const status = help.locator('#lhmStatus');
  await expect(status).toHaveText('Sensor source unavailable');
  await report('windows', 'connected', 'lhm');
  await expect(status).toHaveText('Sensor source connected');
  // LibreHardwareMonitor down, MSI Afterburner supplying the CPU readings
  await report('windows', 'unavailable', 'afterburner');
  await expect(status).toHaveText('Sensor source connected · MSI Afterburner');
  await report('windows', 'unavailable', null);
  await expect(status).toHaveText('Sensor source unavailable');
  await report('linux', null);
  await expect(help).toBeHidden();
});

test('the Windows sensor port rejects invalid values and stays set after Save', async ({ page }) => {
  await page.goto('/settings/');
  const port = page.locator('#lhmPort');
  const hint = page.locator('#lhmSetup');
  const save = page.locator('#save');
  const savedPort = () => page.evaluate(async () => (await (await fetch('/api/settings')).json()).libreHardwareMonitorPort);
  await expect(port).toBeVisible();
  await expect(port).toHaveValue('8085');
  const originalPort = await savedPort();

  await port.fill('65536');
  await save.click();
  expect(await port.evaluate(input => input.validity.rangeOverflow)).toBe(true);
  await expect(save).toBeEnabled();
  expect(await savedPort()).toBe(originalPort);

  await port.fill('18085');
  await expect(hint).toContainText('port 18085');
  await save.click();
  await expect(save).toBeDisabled();
  expect(await savedPort()).toBe(18085);
  await page.reload();
  await expect(port).toHaveValue('18085');
  await expect(hint).toContainText('port 18085');
});

test('Linux RAPL permission hint appears only on Linux with permission status and CPU power selected', async ({ page }) => {
  await page.goto('/settings/#pages');
  await expect(page.locator('#ver')).toHaveText(/^v\d/);
  await page.evaluate(() => {
    const read = window.fetch;
    window.fetch = (input, ...rest) => input === '/api/info' && window.__report
      ? Promise.resolve(Response.json(window.__report)) : read(input, ...rest);
    const p = curPage();
    p.widgets.push({ id: 'rapl-test', type: 'stat', x: 0, y: 0, w: 3, h: 2, options: { metric: 'cpupower' } });
    selWidget = p.widgets.length - 1;
    renderInspector();
  });
  const report = (os, rapl, raplRule = false) => page.evaluate(async (r) => {
    window.__report = r;
    await loadInfo();
  }, { os, sensors: { lhm: null, source: null, rapl, raplRule }, devices: [], version: 'test' });

  const notice = page.locator('#linuxRaplHint');
  await report('linux', 'permission');
  await expect(notice).toBeVisible();
  await expect(notice).toContainText('CVE-2020-8694');
  await expect(notice).toContainText('/etc/tmpfiles.d/phonebox-rapl.conf');

  // Switching to another metric hides the notice
  await page.locator('#inspector .field', { has: page.getByText('Metric', { exact: true }) }).locator('select').selectOption('cpu');
  await expect(notice).toHaveCount(0);

  // Switching back to CPU power shows it again, then granting permission hides it
  await page.locator('#inspector .field', { has: page.getByText('Metric', { exact: true }) }).locator('select').selectOption('cpupower');
  await expect(notice).toBeVisible();
  await report('linux', 'available', true);
  await expect(notice).toHaveCount(0);

  // Unselecting the last CPU power widget while rapl.conf exists shows the inline undo card
  await page.locator('#inspector .field', { has: page.getByText('Metric', { exact: true }) }).locator('select').selectOption('cpu');
  const undoNotice = page.locator('#linuxRaplUndoHint');
  await expect(undoNotice).toBeVisible();
  await expect(undoNotice).toContainText('sudo rm -f /etc/tmpfiles.d/phonebox-rapl.conf && sudo chmod 0400 /sys/class/powercap/intel-rapl:0/energy_uj');
  await expect(undoNotice).toContainText('CVE-2020-8694');

  // Never shown on Windows
  await page.locator('#inspector .field', { has: page.getByText('Metric', { exact: true }) }).locator('select').selectOption('cpupower');
  await report('windows', 'permission');
  await expect(notice).toHaveCount(0);
  await expect(undoNotice).toHaveCount(0);
});
