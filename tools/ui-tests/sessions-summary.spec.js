// The AI sessions widget's Summary layout (#1580): how many run, are finished and need input, and by name only the last two.
const { test, expect } = require('@playwright/test');

async function show(page, statuses, { w = 12, h = 6, layout = 'summary' } = {}) {
  await page.setViewportSize({ width: 780, height: 360 });
  await page.goto('/panel/style.css');
  await page.evaluate(([w, h, layout]) => localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en', idleReturnSec: 0 },
    pages: [{ id: 'one', title: 'One', enabled: true, widgets: [{ id: 's', type: 'sessions', x: 0, y: 0, w, h, options: { layout } }] }] })), [w, h, layout]);
  await page.goto('/panel/');
  await expect(page.locator('.w-sessions')).toBeVisible();
  await page.evaluate(async (statuses) => {
    const { D, emit, agentClock } = await import('/panel/main.js');
    window.onAppPause(true); // the demo's own feed stays out of it
    const now = agentClock();
    D.work = { github: { user: null, notifications: 0, reviewRequests: [], myPrs: [], error: null },
      sessions: statuses.map(([name, status, minutes], i) => ({ id: 'claude:' + i, tool: 'claude', title: name, project: 'repo', name: 'repo', status, waitingFor: null,
        since: now - minutes * 60_000, startedAt: now - 7200_000, heartbeat: now, recent: true, outcome: null, pid: 100 + i })) };
    emit('work');
  }, statuses);
}
const counts = (page) => page.locator('.s-count b').allTextContents();
const names = (page) => page.locator('button.sess .nm').allTextContents();
const MIX = [['Runs', 'busy', 1], ['Old done', 'completed', 50], ['Asks', 'waiting', 9], ['Turn over', 'idle', 3], ['Shell', 'shell', 2], ['Failed', 'failed', 20], ['Asks first', 'waiting', 4], ['Odd', 'unknown', 1]];

test('three counts, then the sessions that need you: input first, then finished, newest first', async ({ page }) => {
  await show(page, MIX);
  await expect(page.locator('.s-count')).toHaveText([/2\s*Running/, /3\s*Finished/, /2\s*Needs input/]);
  expect(await names(page)).toEqual(['Asks first', 'Asks', 'Turn over', 'Failed', 'Old done', 'Odd']);
  await page.locator('button.sess').first().click();
  await expect(page.locator('.session-panel h2')).toHaveText('Asks first'); // a row opens its details as in the other layouts
});

test('with everything running it says that nothing needs you, and without sessions that there are none', async ({ page }) => {
  await show(page, [['Runs', 'busy', 1]]);
  expect(await counts(page)).toEqual(['1', '0', '0']);
  await expect(page.locator('.w-sessions .empty')).toHaveText('Nothing needs you');
  await page.evaluate(async () => { const { D, emit } = await import('/panel/main.js'); D.work.sessions = []; emit('work'); });
  expect(await counts(page)).toEqual(['0', '0', '0']);
  await expect(page.locator('.w-sessions .empty')).not.toHaveText('Nothing needs you');
});

test('a session whose prompt waits on the phone needs input, though its row still reads busy', async ({ page }) => {
  await show(page, []);
  await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    const row = (id, title) => ({ id: 'workbuddy:' + id, tool: 'workbuddy', title, name: 'repo', project: 'repo', status: 'busy', since: m.agentClock() - 60_000 });
    m.approvals.push({ id: 'a1', source: 'WorkBuddy', session: 'one' }, { id: 'a2', source: 'WorkBuddy', session: '' },
      { id: 'a3', source: 'OpenCode', session: 'oc' }, { id: 'a5', source: 'Codex', session: '0199-ab' }, { id: 'a4', source: 'Claude Code', session: 'done', reply: true });
    m.D.work.sessions = [row('one', 'Asks'), row('two', 'Runs'),
      { ...row('', 'OpenCode asks'), id: 'opencode:oc', tool: 'opencode' }, { ...row('', 'Turn over'), id: 'claude:done', tool: 'claude', status: 'idle' }, { ...row('', 'Codex asks'), id: 'codex:rollout-2026-12-25T10-00-00-0199-ab.jsonl', tool: 'codex' }];
    m.emit('work');
  });
  expect(await counts(page)).toEqual(['1', '1', '4']); // the question card names no session: counted, without a row
  expect(await names(page)).toEqual(['Asks', 'OpenCode asks', 'Codex asks', 'Turn over']);
});

test('the smallest tile keeps the counts only, all three inside it', async ({ page }) => {
  await show(page, MIX, { w: 3, h: 2 });
  await expect(page.locator('.w-sessions .s-list')).toBeHidden();
  const card = await page.locator('.w-sessions').boundingBox();
  for (const cell of await page.locator('.s-count').all()) {
    await expect(cell).toBeVisible();
    const box = await cell.boundingBox();
    expect(await cell.locator('span').evaluate((e) => e.scrollWidth <= e.clientWidth && e.scrollHeight <= e.clientHeight + 1)).toBe(true); // the label is whole
    expect(box.x >= card.x && box.x + box.width <= card.x + card.width && box.y + box.height <= card.y + card.height).toBe(true);
  }
});

test('the other layouts have no counts', async ({ page }) => {
  await show(page, MIX, { layout: 'grid' });
  await expect(page.locator('.s-count')).toHaveCount(0);
  await expect(page.locator('button.sess')).toHaveCount(8);
});
