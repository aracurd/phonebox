const { test, expect } = require('@playwright/test');

// Processes › Group by app (#1659): off by default, so a program is one row per name; on, every process of one app
// (Chrome and its helpers) is a single row with the summed process count, the app's name and, in its sheet, each
// process by its own name. Ending stays per process: the sheet has no "End all" for an app.
// The demo's list: Chrome 14 + 11 renderer and 1 GPU helper = 26, Visual Studio Code 9 + 6 + 2 = 17, Slack 5 + 3 = 8.

async function show(page, options = {}) {
  await page.setViewportSize({ width: 900, height: 1300 });
  await page.goto('/panel/style.css');
  await page.evaluate((options) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, shortcuts: [], display: { language: 'en', idleReturnSec: 0 },
      pages: [{ id: 'procs', title: 'Processes', enabled: true, widgets: [{ id: 'p', type: 'processes', x: 0, y: 0, w: 12, h: 6, options }] }],
    }));
  }, options);
  await page.goto('/panel/');
  await expect(page.locator('.proc').first()).toBeVisible();
}

const row = (page, title) => page.locator('.proc', { has: page.locator('.p-t', { hasText: new RegExp(`^${title}$`) }) });

test('without the option a program is one row per name, as before', async ({ page }) => {
  await show(page);
  await expect(row(page, 'Google Chrome').locator('.p-count')).toHaveText('×14');
  await expect(row(page, 'Visual Studio Code').locator('.p-count')).toHaveText('×9');
  await expect(page.locator('.p-t', { hasText: 'Helper' })).toHaveCount(0);
  await row(page, 'Google Chrome').click();
  await expect(page.locator('#pSheet')).toBeVisible();
  await expect(page.locator('#psAll')).toBeVisible();
});

test('with Group by app the helpers of an app are one row with their summed count', async ({ page }) => {
  await show(page, { groupByApp: true });
  await expect(row(page, 'Google Chrome').locator('.p-count')).toHaveText('×26');
  await expect(row(page, 'Visual Studio Code').locator('.p-count')).toHaveText('×17');
  await expect(row(page, 'Slack').locator('.p-count')).toHaveText('×8');
  // each app is on screen once, and a helper is never a row of its own
  await expect(page.locator('.p-t', { hasText: 'Google Chrome' })).toHaveCount(1);
  await expect(page.locator('.p-t', { hasText: 'Helper' })).toHaveCount(0);
  // a program that belongs to no app stays as it was
  await expect(row(page, 'Node.js').locator('.p-count')).toHaveText('×6');
});

test('an app row opens its processes by name and ends them one at a time', async ({ page }) => {
  await show(page, { groupByApp: true });
  await row(page, 'Google Chrome').click();
  await expect(page.locator('#pSheet')).toBeVisible();
  await expect(page.locator('#psTitle')).toHaveText('Google Chrome');
  await expect(page.locator('#psList .pi')).toHaveCount(26);
  await expect(page.locator('#psList .pi', { hasText: 'Google Chrome Helper (Renderer)' })).toHaveCount(11);
  await expect(page.locator('#psList .pi', { hasText: 'Google Chrome Helper (GPU)' })).toHaveCount(1);
  await expect(page.locator('#psAll')).toBeHidden();
  const end = page.locator('#psList .pi .ps-btn').first();
  await expect(end).toBeEnabled();
  await page.locator('#psClose').click();
  await expect(page.locator('#pSheet')).toBeHidden();
});

test('with Group by app a program that belongs to no app keeps End all', async ({ page }) => {
  await show(page, { groupByApp: true });
  await row(page, 'Node.js').click();
  await expect(page.locator('#pSheet')).toBeVisible();
  await expect(page.locator('#psAll')).toBeVisible();
});

test('Group by app keeps ending processes off when the widget does not allow it', async ({ page }) => {
  await show(page, { groupByApp: true, allowKill: false });
  await row(page, 'Slack').click();
  await expect(page.locator('#psList .pi')).toHaveCount(8);
  await expect(page.locator('#psList .pi .ps-btn:enabled')).toHaveCount(0);
});

test('a kill switch written by hand that is not true or false keeps ending processes off', async ({ page }) => {
  // like the agent: only true, or no value at all, allows it
  await show(page, { allowKill: 'false' });
  await row(page, 'Slack').click();
  await expect(page.locator('#psList .pi .ps-btn:enabled')).toHaveCount(0);
  await expect(page.locator('#psAll')).toBeDisabled();
});

test('Group by app also works for a Processes card inside a Smart Stack', async ({ page }) => {
  await page.setViewportSize({ width: 900, height: 1300 });
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, shortcuts: [], display: { language: 'en', idleReturnSec: 0 },
      pages: [{ id: 'procs', title: 'Processes', enabled: true, widgets: [{ id: 's', type: 'stack', x: 0, y: 0, w: 12, h: 6,
        options: { widgets: [{ id: 'c', type: 'processes', options: { groupByApp: true } }] } }] }],
    }));
  });
  await page.goto('/panel/');
  await expect(row(page, 'Google Chrome').locator('.p-count')).toHaveText('×26');
});

test('Group by app is a catalog option of the Processes widget, off by default', async ({ page }) => {
  await page.goto('/panel/');
  const option = await page.evaluate(async () => {
    const cat = await (await fetch('/widgets.json', { cache: 'no-store' })).json();
    const widgets = Array.isArray(cat) ? cat : cat.widgets;
    return widgets.find((w) => w.type === 'processes').options.find((o) => o.key === 'groupByApp');
  });
  expect(option).toMatchObject({ type: 'bool', default: false });
});

test('a Smart Stack card that allows ending processes still allows it next to a widget with a hand-written value', async ({ page }) => {
  // like the agent: an enabled stack card counts, and a value that isn't true or false does not allow it
  await page.setViewportSize({ width: 900, height: 1300 });
  await page.goto('/panel/style.css');
  const config = (card) => ({
    night: { enabled: false }, shortcuts: [], display: { language: 'en', idleReturnSec: 0 },
    pages: [{ id: 'procs', title: 'Processes', enabled: true, widgets: [
      { id: 'top', type: 'topprocs', x: 0, y: 0, w: 6, h: 3, options: {} },
      { id: 'p', type: 'processes', x: 6, y: 0, w: 6, h: 3, options: { allowKill: 'false' } },
      { id: 'stk', type: 'stack', x: 0, y: 3, w: 12, h: 3, options: { interval: 0, widgets: [{ id: 'c1', type: 'processes', ...card }] } },
    ] }],
  });
  for (const [card, allowed] of [[{ enabled: true, options: { allowKill: true } }, true], [{ enabled: false, options: { allowKill: true } }, false]]) {
    await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, config(card));
    await page.goto('/panel/');
    await page.locator('.tp-i').first().click();
    await expect(page.locator('#pSheet')).toBeVisible();
    await expect(page.locator('#psList .pi').first()).toBeVisible(); // processes to end, so the buttons are checked at all
    const rows = await page.locator('#psList .pi').count();
    expect(rows).toBeGreaterThan(0);
    await expect(page.locator('#psList .pi .ps-btn:enabled')).toHaveCount(allowed ? rows : 0);
  }
});

test('the settings box shows a hand-written kill value that is not true or false as off', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 860 });
  for (const [options, checked] of [[{}, true], [{ allowKill: 'false' }, false], [{ allowKill: true }, true]]) {
    await page.goto('/settings/#pages');
    await page.evaluate((o) => {
      localStorage.clear();
      localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
        pages: [{ id: 'procs', title: 'Processes', enabled: true, widgets: [{ id: 'p', type: 'processes', x: 0, y: 0, w: 12, h: 6, options: o }] }] }));
    }, options);
    await page.reload();
    await page.locator('#canvas .wb').first().click();
    const box = page.getByLabel('Allow ending processes');
    if (checked) await expect(box).toBeChecked(); else await expect(box).not.toBeChecked();
  }
});
