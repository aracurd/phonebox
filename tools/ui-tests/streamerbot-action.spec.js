// A Control Deck action of the kind "streamerbot" (#2559): chosen from Streamer.bot's own list in Settings, run from the lists
const { test, expect } = require('@playwright/test');
const ID = '4af4bdef-f396-421f-a1a5-02983ae638cb';

async function openControl(page, action) {
  await page.goto('/panel/style.css');
  await page.evaluate((a) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ display: { language: 'en', theme: 'default' }, pages: [], controls: { actions: [a], profiles: [] } }));
  }, action);
  await page.goto('/settings/#general');
  await page.waitForFunction(() => typeof saved === 'string' && saved !== '');
  const box = page.locator('#controlSettings details', { has: page.locator('summary', { hasText: action.label }) }).last();
  await box.locator('summary').first().click();
  return box;
}

test('the picker fills the target and the name of a new control', async ({ page }) => {
  const box = await openControl(page, { id: 'c1', label: 'New control', kind: 'shortcut', target: '', enabled: true });
  const load = box.getByRole('button', { name: 'Load Streamer.bot actions' }), pick = box.getByLabel('Choose an action…');
  await expect(load).toBeHidden();
  await box.getByLabel('Control kind').selectOption('streamerbot');
  await expect(pick).toBeHidden(); // nothing to choose from yet
  await load.click();
  await pick.selectOption({ label: 'Be right back' });
  expect(await page.evaluate(() => { const { kind, target, label } = cfg.controls.actions[0]; return { kind, target, label }; })).toEqual({ kind: 'streamerbot', target: ID, label: 'Be right back' });
  await expect(page.locator('#controlSettings summary', { hasText: 'Be right back' })).toBeVisible();
});

test('a chosen action keeps its own name, and a wrong port says so', async ({ page }) => {
  const box = await openControl(page, { id: 'c1', label: 'Pause', kind: 'streamerbot', target: ID, device: '8080', enabled: true });
  await box.getByRole('button', { name: 'Load Streamer.bot actions' }).click();
  await expect(box.getByRole('status')).toHaveText('Streamer.bot does not answer. Is its HTTP server on?');
  await page.evaluate(() => { cfg.controls.actions[0].device = ''; });
  await box.getByRole('button', { name: 'Load Streamer.bot actions' }).click();
  await expect(box.getByLabel('Choose an action…')).toHaveValue(ID); // the saved one is chosen
  await expect(box.getByRole('status')).toHaveText('');
  await box.getByLabel('Choose an action…').selectOption({ label: 'Play a sound' });
  expect(await page.evaluate(() => cfg.controls.actions[0].label)).toBe('Pause');
});

test('another port empties the list and drops an answer still on its way', async ({ page }) => {
  const box = await openControl(page, { id: 'c1', label: 'Pause', kind: 'streamerbot', target: ID, enabled: true });
  const load = box.getByRole('button', { name: 'Load Streamer.bot actions' }), pick = box.getByLabel('Choose an action…'), device = box.getByLabel(/^Device/);
  await load.click();
  await expect(pick).toBeVisible();
  await device.fill('8080');
  await expect(pick).toBeHidden();
  await expect(pick.locator('option')).toHaveCount(0);
  await device.fill('');
  await page.evaluate(() => {
    const real = window.fetch;
    window.fetch = (url, options) => (String(url).includes('/streamerbot/actions') ? new Promise((done) => {
      // resolves once the page has read the answer and gone on with it
      window.__answer = () => new Promise((read) => real(url, options).then((r) => {
        const json = r.json.bind(r);
        r.json = async () => { const list = await json(); setTimeout(() => read(list.actions.length), 0); return list; };
        done(r);
      }));
    }) : real(url, options));
  });
  await load.click();
  await device.fill('8080');
  expect(await page.evaluate(() => window.__answer())).toBeGreaterThan(0); // a list did come, for the old port
  await expect(pick).toBeHidden();
  await expect(pick.locator('option')).toHaveCount(0);
  expect(await page.evaluate(() => { const { target, label, device } = cfg.controls.actions[0]; return { target, label, device }; })).toEqual({ target: ID, label: 'Pause', device: '8080' });
});

test('a pad without its own option says where to turn it on', async ({ page }) => {
  for (const [streamerbot, language, text] of [[undefined, 'en', 'Turn on “Allow Streamer.bot actions from the phone”'], [undefined, 'de', 'Schalten Sie in den Einstellungen'], [true, 'en', null]]) {
    await page.goto('/panel/style.css');
    await page.evaluate(({ target, streamerbot, language }) => {
      localStorage.clear();
      localStorage.setItem('pb-demo-config', JSON.stringify({ display: { language }, night: { enabled: false }, shortcuts: [],
        controls: { actions: [{ id: 'brb', label: 'Be right back', kind: 'streamerbot', target, enabled: true }], profiles: [] },
        pages: [{ id: 'p', title: 'P', enabled: true, widgets: [{ id: 'w', type: 'macro-pad', x: 0, y: 0, w: 6, h: 4, options: { streamerbot } }] }] }));
    }, { target: ID, streamerbot, language });
    await page.goto('/panel/');
    await page.getByRole('button', { name: 'Be right back' }).click();
    if (text) await expect(page.locator('#toast')).toContainText(text);
    else { await page.waitForTimeout(500); await expect(page.locator('#toast')).not.toHaveClass(/err/); }
  }
});

for (const type of ['macro-pad', 'script-pad'])
  test(`${type} shows it and sends only the control's id`, async ({ page }) => {
    await page.goto('/panel/style.css');
    await page.evaluate(({ type, target }) => {
      localStorage.clear();
      localStorage.setItem('pb-demo-config', JSON.stringify({ display: { language: 'en' }, night: { enabled: false }, shortcuts: [],
        controls: { actions: [{ id: 'brb', label: 'Be right back', kind: 'streamerbot', target, enabled: true }], profiles: [] },
        pages: [{ id: 'p', title: 'P', enabled: true, widgets: [{ id: 'w', type, x: 0, y: 0, w: 6, h: 4, options: {} }] }] }));
    }, { type, target: ID });
    await page.goto('/panel/');
    const button = page.getByRole('button', { name: 'Be right back' });
    await expect(button).toBeEnabled();
    await page.evaluate(() => {
      const real = window.fetch; window.__sent = [];
      window.fetch = (url, options) => {
        if (!String(url).includes('/api/controls/command/')) return real(url, options);
        window.__sent.push(String(url));
        return Promise.resolve(Response.json({ ok: false, error: 'Streamer.bot does not answer. Is its HTTP server on?' }));
      };
    });
    await button.click();
    await expect(page.locator('body')).toContainText('Streamer.bot does not answer. Is its HTTP server on?');
    const sent = await page.evaluate(() => window.__sent);
    expect(sent).toHaveLength(1);
    expect(sent[0]).toMatch(/\/api\/controls\/command\/action\?id=brb(&op=)?$/);
  });
