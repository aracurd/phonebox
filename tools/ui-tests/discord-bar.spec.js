const { test, expect } = require('@playwright/test');

// The Discord current-channel bar (discord-bar) and the page reflow it relies on. The demo answers /api/discord with
// you in "Game night" (Ada, Linus); leaving and joining go through the bar's buttons or the demo's POST actions.

const bar = (id, x, y, w, h, options = {}) => ({ id, type: 'discord-bar', x, y, w, h, options: { control: true, ...options } });
const note = (id, x, y, w, h) => ({ id, type: 'note', x, y, w, h, options: { text: id } });

async function show(page, widgets, { discord = { screenShare: true, chat: true }, more = [] } = {}) {
  await page.goto('/panel/');
  await page.evaluate(({ pages, discord }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], discord, pages }));
  }, { pages: [{ id: 'home', title: 'Home', enabled: true, widgets }, ...more], discord });
  await page.reload();
}
const area = (page, id) => page.locator(`.w-note:has-text("${id}")`).evaluate((el) => el.closest('.w').style.gridArea);
// the demo's own actions, as the agent's: joining needs more than the bar's Control (allowControl is on where it is used)
const post = (page, path) => page.evaluate(async (path) => { const m = await import('/panel/main.js'); return (await fetch(m.API + path, { method: 'POST' })).status; }, path);
const join = (page) => post(page, '/discord/join?channel=c1');

test('the bar shows the channel, who is there and its buttons, and mutes', async ({ page }) => {
  const errors = []; page.on('pageerror', (e) => errors.push(String(e)));
  await show(page, [bar('b', 0, 0, 12, 1), note('below', 0, 1, 12, 5)]);
  const b = page.locator('.w-discord-bar');
  await expect(b.locator('.dcb-name')).toHaveText('Game night');
  await expect(b.locator('.dcb-chip', { hasText: 'Ada' })).toBeVisible();
  for (const kind of ['mute', 'deafen', 'leave']) await expect(b.locator(`.dcb-btn.${kind}`)).toHaveAttribute('aria-label', /.+/);
  await b.locator('.dcb-btn.mute').click();
  await expect(b.locator('.dcb-btn.mute')).toHaveClass(/\bon\b/);
  expect(errors).toEqual([]);
});

test('a tall six-column Discord bar shows member names alongside avatars', async ({ page }) => {
  await show(page, [bar('b', 0, 0, 6, 6)]);
  const b = page.locator('.w-discord-bar');
  await expect(b.locator('.dcb-chip', { hasText: 'Ada' })).toBeVisible();
  await expect(b.locator('.dcb-stack')).toBeHidden();
});

test('Discord blue stays the default and theme and custom backgrounds follow tile fill', async ({ page }) => {
  const options = { backgroundMode: 'custom', backgroundColor: '#4d2c56' };
  const appearance = { useGlobalFill: false, widgetFill: 38 };
  const clear = { ...appearance, widgetFill: 0 };
  await show(page, [
    { ...bar('legacy', 0, 0, 12, 1), appearance: clear },
    { ...bar('tint', 0, 1, 12, 1, options), appearance },
    { ...bar('clear', 0, 2, 12, 1, options), appearance: clear },
    { ...bar('theme', 0, 3, 12, 1, { backgroundMode: 'theme' }), appearance: clear },
  ]);
  const bars = page.locator('.w-discord-bar');
  await expect(bars.nth(0)).toHaveCSS('background-color', 'rgb(88, 101, 242)');
  await expect(bars.nth(1)).toHaveCSS('background-color', 'rgba(77, 44, 86, 0.38)');
  await expect(bars.nth(2)).toHaveCSS('background-color', 'rgba(77, 44, 86, 0)');
  await expect(bars.nth(3)).toHaveCSS('background-color', /^rgba\(\d+, \d+, \d+, 0\)$/);
});

test('a custom colour shows on every tile surface, not the surface\'s own background', async ({ page }) => {
  const options = { backgroundMode: 'custom', backgroundColor: '#4d2c56' };
  const styles = ['cards', 'seamless', 'flat'];
  await show(page, styles.map((style, i) => ({ ...bar('s' + i, 0, i, 12, 1, options), appearance: { useGlobalFill: false, widgetFill: 100, style } })));
  const bars = page.locator('.w-discord-bar');
  await expect(bars).toHaveCount(styles.length);
  for (let i = 0; i < styles.length; i++) {
    await expect(bars.nth(i)).toHaveAttribute('data-widget-surface', styles[i]);
    await expect(bars.nth(i)).toHaveCSS('background-color', 'rgb(77, 44, 86)');
  }
});

test('on the white theme a Theme tile bar draws its buttons in the theme\'s colours', async ({ page }) => {
  await page.goto('/panel/');
  await page.evaluate((widgets) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { theme: 'white' },
      discord: { screenShare: true, chat: true }, pages: [{ id: 'home', title: 'Home', enabled: true, widgets }] }));
  }, [bar('b', 0, 0, 12, 1, { backgroundMode: 'theme' })]);
  await page.reload();
  await expect(page.locator('body')).toHaveAttribute('data-theme', 'white');
  const mute = page.locator('.w-discord-bar .dcb-btn.mute');
  await expect(mute).toBeVisible();
  const ratio = await mute.evaluate((el) => {
    const rgb = (c) => c.match(/[\d.]+/g).map(Number);
    const lum = ([r, g, b]) => [r, g, b].map((v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; })
      .reduce((sum, v, i) => sum + v * [0.2126, 0.7152, 0.0722][i], 0);
    const cs = getComputedStyle(el);
    const [r, g, b, a = 1] = rgb(cs.backgroundColor);
    const under = 255; // the white theme's tile
    const bg = [r, g, b].map((v) => v * a + under * (1 - a));
    const [l1, l2] = [lum(rgb(cs.color)), lum(bg)].sort((x, y) => y - x);
    return (l1 + 0.05) / (l2 + 0.05);
  });
  expect(ratio).toBeGreaterThanOrEqual(4.5);
});

async function themed(page, theme, widgets) {
  await page.goto('/panel/');
  await page.evaluate(({ widgets, theme }) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { theme },
      discord: { screenShare: true, chat: true }, pages: [{ id: 'home', title: 'Home', enabled: true, widgets }] }));
  }, { widgets, theme });
  await page.reload();
  await expect(page.locator('body')).toHaveAttribute('data-theme', theme);
}

test('on the white theme a dark custom colour gets light text', async ({ page }) => {
  await themed(page, 'white', [bar('b', 0, 0, 12, 1, { backgroundMode: 'custom', backgroundColor: '#20232b' })]);
  const b = page.locator('.w-discord-bar');
  await expect(b.locator('.dcb-name')).toHaveText('Game night');
  await expect(b).toHaveAttribute('data-discord-bar-ink', 'light');
  await expect(b.locator('.dcb-name')).toHaveCSS('color', 'rgb(255, 255, 255)');
});

test('on the white theme a custom colour that is not behind the text keeps the theme\'s text colour', async ({ page }) => {
  const options = { backgroundMode: 'custom', backgroundColor: '#20232b' };
  await themed(page, 'white', [
    { ...bar('clear', 0, 0, 12, 1, options), appearance: { useGlobalFill: false, widgetFill: 0 } },
    { ...bar('bare', 0, 1, 12, 1, options), appearance: { useGlobalFill: false, widgetFill: 100, style: 'borderless' } },
  ]);
  const bars = page.locator('.w-discord-bar');
  await expect(bars.nth(1).locator('.dcb-name')).toHaveText('Game night');
  for (let i = 0; i < 2; i++) {
    await expect(bars.nth(i)).not.toHaveAttribute('data-discord-bar-ink', /./);
    await expect(bars.nth(i).locator('.dcb-name')).not.toHaveCSS('color', 'rgb(255, 255, 255)');
  }
});

test('Discord blue and Theme keep their background on the tile surfaces, and a custom colour on Neumorphism', async ({ page }) => {
  await show(page, [
    { ...bar('blue', 0, 0, 12, 1), appearance: { useGlobalFill: false, widgetFill: 100, style: 'cards' } },
    { ...bar('blue2', 0, 1, 12, 1), appearance: { useGlobalFill: false, widgetFill: 100, style: 'flat' } },
  ]);
  const bars = page.locator('.w-discord-bar');
  await expect(bars.nth(0)).toHaveCSS('background-color', 'rgb(88, 101, 242)');
  await expect(bars.nth(1)).toHaveCSS('background-color', 'rgb(88, 101, 242)');
  await themed(page, 'neumorphism', [
    { ...bar('n', 0, 0, 12, 1, { backgroundMode: 'custom', backgroundColor: '#4d2c56' }), appearance: { useGlobalFill: false, widgetFill: 100, style: 'flat' } },
  ]);
  await expect(page.locator('.w-discord-bar')).toHaveCSS('background-color', 'rgb(77, 44, 86)');
});

test('changing the background of a mounted Discord bar removes its old tint', async ({ page }) => {
  await show(page, [bar('b', 0, 0, 12, 1)]);
  const result = await page.evaluate(async () => {
    const { W } = await import('/panel/registry.js');
    const box = document.createElement('div');
    box.className = 'w w-discord-bar card';
    document.body.append(box);
    const o = { backgroundMode: 'custom', autoHide: false };
    const instance = W['discord-bar'].create(box, { o, page: {} });
    function snapshot() {
      return {
        mode: box.dataset.discordBarBackground,
        tint: box.style.getPropertyValue('--discord-bar-bg-rgb'),
        colour: getComputedStyle(box).backgroundColor,
      };
    }
    try {
      const custom = snapshot();
      o.backgroundMode = 'theme';
      instance.update('tick');
      const theme = snapshot();
      o.backgroundMode = 'discord';
      instance.update('tick');
      return { custom, theme, discord: snapshot() };
    } finally {
      instance.destroy();
      box.remove();
    }
  });
  expect(result.custom).toMatchObject({ mode: 'custom', tint: '32, 35, 43' });
  expect(result.theme).toMatchObject({ mode: 'theme', tint: '' });
  expect(result.theme.colour).not.toBe(result.custom.colour);
  expect(result.discord).toEqual({ mode: undefined, tint: '', colour: 'rgb(88, 101, 242)' });
});

test('the Russian Discord bar inspector shows the colour picker only in custom mode', async ({ page }) => {
  await show(page, [bar('b', 0, 0, 12, 1)]);
  await page.evaluate(() => {
    const config = JSON.parse(localStorage.getItem('pb-demo-config'));
    config.display = { ...config.display, language: 'ru' };
    localStorage.setItem('pb-demo-config', JSON.stringify(config));
  });
  await page.setViewportSize({ width: 1280, height: 1000 });
  await page.goto('/settings/#pages');
  await page.locator('.wb').first().click();
  const mode = page.locator('.field').filter({ hasText: 'Фон панели Discord' }).locator('select');
  const colour = page.locator('.field').filter({ hasText: 'Цвет фона плитки' }).locator('input[type=color]');
  await expect(mode).toHaveValue('discord');
  await expect(mode.locator('option')).toHaveText(['Фирменный цвет Discord', 'Фон плитки из темы', 'Свой цвет']);
  await expect(colour).toHaveCount(0);
  await mode.selectOption('custom');
  await expect(colour).toHaveValue('#20232b');
  await mode.selectOption('theme');
  await expect(colour).toHaveCount(0);
});

test('outside a channel the bar hides after a short wait and the widget below takes its row', async ({ page }) => {
  await show(page, [bar('b', 0, 0, 12, 1), note('below', 0, 1, 12, 5)], { discord: { allowControl: true } });
  const b = page.locator('.w-discord-bar');
  await expect(b.locator('.dcb-name')).toHaveText('Game night');
  expect(await area(page, 'below')).toBe('2 / 1 / span 5 / span 12');
  await b.locator('.dcb-btn.leave').click();
  // a grace period first: a short reconnect must not make the page jump
  await page.waitForTimeout(1200);
  await expect(b).toBeVisible();
  await expect(b).toBeHidden({ timeout: 5000 });
  expect(await area(page, 'below')).toBe('1 / 1 / span 6 / span 12');
  // back in a channel: everything returns to its own cells
  await join(page);
  await expect(b).toBeVisible({ timeout: 5000 });
  await expect.poll(() => area(page, 'below')).toBe('2 / 1 / span 5 / span 12');
});

test('two stacked bars give both rows to the widget below them', async ({ page }) => {
  await show(page, [bar('a', 0, 0, 12, 1), bar('b', 0, 1, 12, 1), note('below', 0, 2, 12, 4)]);
  await expect(page.locator('.w-discord-bar').first().locator('.dcb-name')).toHaveText('Game night');
  await page.locator('.w-discord-bar').first().locator('.dcb-btn.leave').click();
  await expect(page.locator('.w-discord-bar').first()).toBeHidden({ timeout: 6000 });
  await expect(page.locator('.w-discord-bar').nth(1)).toBeHidden({ timeout: 6000 });
  expect(await area(page, 'below')).toBe('1 / 1 / span 6 / span 12');
});

test('with nothing below, the widget above grows down into the bar row', async ({ page }) => {
  await show(page, [note('above', 0, 0, 12, 5), bar('b', 0, 5, 12, 1)]);
  await expect(page.locator('.dcb-name')).toHaveText('Game night');
  await page.locator('.dcb-btn.leave').click();
  await expect(page.locator('.w-discord-bar')).toBeHidden({ timeout: 6000 });
  expect(await area(page, 'above')).toBe('1 / 1 / span 6 / span 12');
});

test('with Hide outside a voice channel off it stays and says so', async ({ page }) => {
  await show(page, [bar('b', 0, 0, 12, 1, { autoHide: false }), note('below', 0, 1, 12, 5)]);
  await page.locator('.dcb-btn.leave').click();
  await page.waitForTimeout(4000);
  await expect(page.locator('.w-discord-bar')).toBeVisible();
  await expect(page.locator('.w-discord-bar .empty')).toBeVisible();
  expect(await area(page, 'below')).toBe('2 / 1 / span 5 / span 12');
});

test('as a Smart Stack card it never hides (a stack has no rows to give away)', async ({ page }) => {
  await show(page, [{ id: 's', type: 'stack', x: 0, y: 0, w: 12, h: 2, options: { interval: 0, widgets: [{ id: 'b', type: 'discord-bar', options: { control: true } }] } },
    note('below', 0, 2, 12, 4)]);
  const b = page.locator('.stack-item.active .w-discord-bar');
  await expect(b.locator('.dcb-name')).toHaveText('Game night');
  expect(await post(page, '/discord/leave')).toBe(200);
  await page.waitForTimeout(4500);
  await expect(b).toBeVisible();
  await expect(b.locator('.empty')).toBeVisible();
});

test('in the settings live preview it never hides', async ({ page }) => {
  const widgets = [bar('b', 0, 0, 12, 1), note('below', 0, 1, 12, 5)];
  await show(page, widgets);
  // the settings page's live preview: the panel in a frame of the same origin, given its settings by message
  await page.evaluate((widgets) => new Promise((done) => {
    const f = document.createElement('iframe');
    f.src = '/panel/?preview';
    f.style.cssText = 'position:fixed;inset:0;width:780px;height:360px;border:0;z-index:99999;background:#000';
    f.onload = () => {
      f.contentWindow.postMessage({ type: 'phonebox-preview', page: 0, config: { pages: [{ id: 'home', title: 'Home', enabled: true, widgets }] } }, location.origin);
      done();
    };
    document.body.appendChild(f);
  }), widgets);
  const frame = page.frameLocator('iframe');
  await expect(frame.locator('.dcb-name')).toHaveText('Game night');
  // the preview runs its own demo, so it leaves the channel there
  const inner = page.frames().find((f) => f.url().includes('preview'));
  expect(await post(inner, '/discord/leave')).toBe(200);
  await page.waitForTimeout(4500);
  await expect(frame.locator('.w-discord-bar')).toBeVisible();
});

test('Screen opens the share view of the Discord widget, and Stop ends a share from the bar', async ({ page }) => {
  await show(page, [bar('b', 0, 0, 12, 1), note('below', 0, 1, 12, 5)], {
    more: [{ id: 'dc', title: 'Discord', enabled: true, widgets: [{ id: 'd', type: 'discord', x: 0, y: 0, w: 12, h: 6, options: { control: true } }] }] });
  await page.locator('.dcb-btn.share').click();
  const app = page.locator('.dc-app', { hasText: 'Space Racers' });
  await expect(app).toBeVisible({ timeout: 5000 });
  await app.click();
  await page.evaluate(async () => (await import('/panel/main.js')).goPage(0, true));
  const stop = page.locator('.dcb-btn.share.live');
  await expect(stop).toBeVisible({ timeout: 6000 });
  await expect(page.locator('.dcb-badge')).toBeVisible();
  // the state alone carries no name (PRIVACY.md): the bar doesn't show it
  await expect(page.locator('.dcb-sub')).toHaveCount(0);
  await stop.click();
  await expect(page.locator('.dcb-btn.share:not(.live)')).toBeVisible({ timeout: 6000 });
});

test('Screen opens the share tab in the side-by-side Discord layout', async ({ page }) => {
  await show(page, [bar('b', 0, 0, 12, 1)], {
    more: [{ id: 'dc', title: 'Discord', enabled: true, widgets: [
      { id: 'd', type: 'discord', x: 0, y: 0, w: 12, h: 6, options: { control: true, layout: 'focus' } },
    ] }],
  });
  await page.locator('.dcb-btn.share').click();
  await expect(page.getByRole('button', { name: 'Space Racers' })).toBeVisible();
});

test("the bar's own Control does not start shares or join channels", async ({ page }) => {
  await show(page, [bar('b', 0, 0, 12, 1)], { more: [{ id: 'dc', title: 'Discord', enabled: true, widgets: [{ id: 'd', type: 'discord', x: 0, y: 0, w: 12, h: 6, options: { control: false } }] }] });
  await expect(page.locator('.dcb-name')).toHaveText('Game night');
  // no Discord widget with Control: no Screen button to start a share
  await expect(page.locator('.dcb-btn.share')).toHaveCount(0);
  const out = await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    const post = async (p) => (await fetch(m.API + p, { method: 'POST' })).status;
    return { join: await post('/discord/join?channel=c3'), pick: await post('/discord/share/pick'), mute: await post('/discord/mute') };
  });
  expect(out).toEqual({ join: 400, pick: 400, mute: 200 });
});

test('at the smallest size Mic and Leave fit inside the bar', async ({ page }) => {
  await page.setViewportSize({ width: 780, height: 360 });
  await show(page, [bar('b', 0, 0, 2, 1), note('rest', 2, 0, 10, 6)]);
  const b = page.locator('.w-discord-bar');
  await expect(b.locator('.dcb-btn.mute')).toBeVisible();
  const box = await b.boundingBox();
  for (const kind of ['mute', 'leave']) {
    const r = await b.locator(`.dcb-btn.${kind}`).boundingBox();
    expect(r.y).toBeGreaterThanOrEqual(box.y - 0.5);
    expect(r.y + r.height).toBeLessThanOrEqual(box.y + box.height + 0.5);
    expect(r.x + r.width).toBeLessThanOrEqual(box.x + box.width + 0.5);
  }
});

test.describe('large Discord call buttons', () => {
  test.use({ hasTouch: true });

  test('fit the smallest bar and reflect mute and deafen after a tap', async ({ page }, testInfo) => {
    const box = page.locator('.w-discord-bar');
    const mic = box.getByRole('button', { name: 'Mic', exact: true });
    const sound = box.getByRole('button', { name: 'Sound', exact: true });
    await show(page, [bar('b', 0, 0, 2, 1, { callButtons: true }), note('rest', 2, 0, 10, 6)]);
    await expect(box.getByRole('button')).toHaveCount(2);
    const bounds = await box.boundingBox();
    for (const button of [mic, sound]) {
      await expect(button).toBeVisible();
      await expect(button).toBeEnabled();
      await expect(button).toHaveAttribute('aria-pressed', 'false');
      const target = await button.boundingBox();
      expect(target.width).toBeGreaterThanOrEqual(44);
      expect(target.height).toBeGreaterThanOrEqual(44);
      expect(target.x).toBeGreaterThanOrEqual(bounds.x);
      expect(target.y).toBeGreaterThanOrEqual(bounds.y);
      expect(target.x + target.width).toBeLessThanOrEqual(bounds.x + bounds.width);
      expect(target.y + target.height).toBeLessThanOrEqual(bounds.y + bounds.height);
    }
    await box.screenshot({ path: testInfo.outputPath('discord-call-buttons-small.png'), animations: 'disabled' });

    await mic.tap();
    await expect(mic).toHaveAttribute('aria-pressed', 'true');
    await expect(sound).toHaveAttribute('aria-pressed', 'false');
    await mic.tap();
    await expect(mic).toHaveAttribute('aria-pressed', 'false');
    await sound.tap();
    await expect(sound).toHaveAttribute('aria-pressed', 'true');
    await expect(mic).toHaveAttribute('aria-pressed', 'true');
    await sound.tap();
    await expect(sound).toHaveAttribute('aria-pressed', 'false');
    await expect(mic).toHaveAttribute('aria-pressed', 'false');

    await show(page, [bar('b', 0, 0, 8, 3, { callButtons: true })]);
    await expect(mic.getByText('Mic', { exact: true })).toBeVisible();
    await expect(sound.getByText('Sound', { exact: true })).toBeVisible();
    await sound.tap();
    await expect(sound.getByText('Sound off')).toBeVisible();
    await expect(sound).toBeEnabled();
    await box.screenshot({ path: testInfo.outputPath('discord-call-buttons-large.png'), animations: 'disabled' });
  });

  for (const allowControl of [false, true]) {
    test('both layouts follow global control when widget Control is off (global ' + (allowControl ? 'on' : 'off') + ')', async ({ page }) => {
      await show(page, [
        bar('full', 0, 0, 12, 2, { control: false }),
        bar('large', 0, 2, 12, 2, { callButtons: true, control: false }),
      ], {
        discord: { allowControl },
      });
      await page.evaluate(() => {
        const fetch = window.fetch;
        window.voiceActions = [];
        window.fetch = (input, init) => {
          const action = String(input).match(/\/discord\/(mute|deafen)$/);
          if (init?.method === 'POST' && action) window.voiceActions.push(action[1]);
          return fetch(input, init);
        };
      });

      const actions = [];
      const voiceActions = () => page.evaluate(() => window.voiceActions);
      for (const layout of ['.dcb', '.dcb-call-buttons']) {
        for (const kind of ['mute', 'deafen']) {
          const button = page.locator(layout).locator('.dcb-btn.' + kind);
          await expect(button).toBeVisible();
          if (allowControl) {
            await expect(button).toBeEnabled();
            await button.tap();
            actions.push(kind);
            await expect.poll(voiceActions).toEqual(actions);
          } else {
            await expect(button).toBeDisabled();
            await button.tap({ force: true });
          }
        }
      }
      expect(await voiceActions()).toEqual(actions);
    });
  }
});
test('rebuilt outside a channel, the bar stays hidden: the widgets around it do not jump', async ({ page }) => {
  await show(page, [bar('b', 0, 0, 12, 1), note('below', 0, 1, 12, 5)]);
  const b = page.locator('.w-discord-bar');
  await expect(b.locator('.dcb-name')).toHaveText('Game night');
  await b.locator('.dcb-btn.leave').click();
  await expect(b).toBeHidden({ timeout: 6000 });
  // a rebuild of the page (here a rotation and back) creates the bar again
  await page.setViewportSize({ width: 360, height: 780 });
  await page.setViewportSize({ width: 780, height: 360 });
  const seen = await page.evaluate(() => new Promise((done) => {
    let shown = false; const until = Date.now() + 1500;
    const look = () => { const el = document.querySelector('.w-discord-bar'); if (el && !el.hidden) shown = true; if (Date.now() < until) requestAnimationFrame(look); else done(shown); };
    look();
  }));
  expect(seen).toBe(false);
  expect(await area(page, 'below')).toBe('1 / 1 / span 6 / span 12');
});

test('while you share, Stop stays inside even the smallest bar', async ({ page }) => {
  await page.setViewportSize({ width: 780, height: 360 });
  await show(page, [bar('b', 0, 0, 2, 1), note('rest', 2, 0, 10, 6)], {
    more: [{ id: 'dc', title: 'Discord', enabled: true, widgets: [{ id: 'd', type: 'discord', x: 0, y: 0, w: 12, h: 6, options: { control: true } }] }] });
  const b = page.locator('.w-discord-bar');
  await expect(b.locator('.dcb-btn.mute')).toBeVisible();
  // a share started by the Discord widget's Control
  expect(await post(page, '/discord/share/app?pid=4242')).toBe(200);
  const stop = b.locator('.dcb-btn.share.live');
  await expect(stop).toBeVisible({ timeout: 6000 });
  const box = await b.boundingBox();
  for (const btn of [stop, b.locator('.dcb-btn.mute'), b.locator('.dcb-btn.leave'), b.locator('.dcb-overflow')]) {
    const r = await btn.boundingBox();
    expect(r.y + r.height).toBeLessThanOrEqual(box.y + box.height + 0.5);
    expect(r.x + r.width).toBeLessThanOrEqual(box.x + box.width + 0.5);
    expect(r.x).toBeGreaterThanOrEqual(box.x - 0.5);
  }
});

test('hidden Discord bar actions remain available from More at narrow sizes', async ({ page }) => {
  await page.setViewportSize({ width: 780, height: 360 });
  await show(page, [bar('b', 0, 0, 2, 1), note('rest', 2, 0, 10, 6)]);
  const b = page.locator('.w-discord-bar');
  await expect(b.locator('.dcb-btn.deafen')).toBeHidden();
  const more = b.locator('.dcb-overflow');
  await expect(more).toBeVisible();
  await more.click();
  const menu = page.getByRole('dialog', { name: 'Show more' });
  await expect(menu.locator('.deafen')).toBeVisible();
  await expect(menu.locator('.mute, .leave')).toHaveCount(0);
  await page.keyboard.press('Escape');
  await expect(menu).toHaveCount(0);
  await expect(page.locator('#overview')).toBeHidden();
  await more.click();
  await page.evaluate(() => window.onAndroidBack());
  await expect(menu).toHaveCount(0);
  await expect(page.locator('#overview')).toBeHidden();
  await more.click();
  await menu.locator('.deafen').click();
  await expect(menu).toHaveCount(0);
  await expect(b.locator('.dcb-btn.deafen')).toHaveClass(/\bon\b/);
});


for (const id of ['approval', 'otherPcAsk']) {
  test(`Discord More gives way to #${id}`, async ({ page }) => {
    await page.setViewportSize({ width: 780, height: 360 });
    await show(page, [bar('b', 0, 0, 2, 1), note('rest', 2, 0, 10, 6)]);
    const more = page.locator('.w-discord-bar .dcb-overflow');
    await more.click();
    await expect(page.locator('.dcb-menu')).toBeVisible();
    await page.evaluate(id => { document.getElementById(id).hidden = false; }, id);
    await expect(page.locator('.dcb-menu')).toHaveCount(0);
    await more.evaluate(el => el.click());
    await expect(page.locator('.dcb-menu')).toHaveCount(0);
    expect(await page.evaluate(id => document.getElementById(id).hidden, id)).toBe(false);
  });
}

test('Discord More closes when an instant page jump leaves its bar far behind', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await show(page, [note('home', 0, 0, 12, 6)], { more: [
    { id: 'two', title: 'Two', enabled: true, widgets: [note('two', 0, 0, 12, 6)] },
    { id: 'three', title: 'Three', enabled: true, widgets: [note('three', 0, 0, 12, 6)] },
    { id: 'four', title: 'Four', enabled: true, widgets: [bar('b', 0, 0, 2, 1), note('rest', 2, 0, 10, 6)] },
  ] });
  await page.evaluate(async () => (await import('/panel/main.js')).goPage(3, true));
  const more = page.locator('.dcb-overflow');
  await expect(more).toBeVisible();
  await more.click();
  const menu = page.getByRole('dialog', { name: 'Show more' });
  await expect(menu).toBeVisible();
  await page.evaluate(async () => (await import('/panel/main.js')).goPage(0, true));
  await expect.poll(() => page.evaluate(async () => (await import('/panel/main.js')).curPage)).toBe(0);
  await expect(menu).toHaveCount(0);
});
