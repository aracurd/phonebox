// Settings › Display › Finished message: Banner (the toast, the default) or Full-screen card (#2076). The card takes the
// finished, needs-input and failed messages of a session with their toast's timing, a tap closes it, a second message
// replaces it with "+1", it sits under the night screen as the toast does, it is said once to a screen reader, and with
// Reduce motion it does not rise.
const { test, expect } = require('@playwright/test');

async function load(page, display, night = { enabled: false }) {
  await page.addInitScript(({ d, n }) => {
    const config = JSON.stringify({ night: n, rules: [], shortcuts: [], display: d, pages: [{ id: 'p', title: 'P', widgets: [] }] });
    localStorage.setItem('cfg', config);
    localStorage.setItem('pb-demo-config', config);
  }, { d: display, n: night });
  await page.goto('/panel/');
  await page.evaluate(() => import('/panel/main.js'));
}

// moves made-up sessions through the given states, as the work poll would
const run = (page, states, sessions = [{ id: 'claude:card-test', name: 'Build', tool: 'claude' }]) =>
  page.evaluate(async ({ list, sessions }) => {
    const { notifyTransitions } = await import('/panel/main.js');
    for (const status of list) {
      notifyTransitions(sessions.map((s) => ({ ...s, status, waitingFor: status === 'waiting' ? 'permission prompt' : null })));
    }
  }, { list: states, sessions });

const card = (page) => page.locator('#finishCard');
const cardUp = (page) => page.evaluate(() => {
  const c = document.getElementById('finishCard');
  return !!c && !c.hidden && c.classList.contains('on');
});
const toastOn = (page) => page.evaluate(() => document.getElementById('toast').classList.contains('on'));

test('the banner stays the default: a finished session shows the toast and no card', async ({ page }) => {
  await load(page, {});
  await run(page, ['busy', 'idle']);
  expect(await toastOn(page)).toBe(true);
  expect(await cardUp(page)).toBe(false);
});

test('Full-screen card shows a finished session in place of the banner, for the chosen time', async ({ page }) => {
  await page.clock.install();
  await load(page, { finishStyle: 'card', finishToastSec: 5 });
  await run(page, ['busy', 'idle']);
  expect(await cardUp(page)).toBe(true);
  expect(await toastOn(page), 'EXPECTED: the card takes the banner\'s place').toBe(false);
  await expect(card(page)).toHaveAttribute('data-kind', 'ok');
  await expect(card(page).locator('.fc-name')).toHaveText('Build');
  await expect(card(page).locator('.fc-state')).toHaveText('Finished');
  await expect(card(page).locator('.fc-meta')).toContainText('Claude Code');
  await expect(card(page).locator('.fc-more')).toBeEmpty();
  // one line for a screen reader, the same the banner shows
  await expect(page.locator('#finishCardStatus')).toHaveText('Build finished');
  await expect(page.locator('#finishCardStatus')).toHaveAttribute('role', 'status');
  expect(await card(page).getAttribute('aria-live')).toBeNull();
  await page.clock.runFor(4_500);
  expect(await cardUp(page), 'EXPECTED: a 5 s card still up at 4.5 s').toBe(true);
  await page.clock.runFor(1_000);
  expect(await cardUp(page)).toBe(false);
  await page.clock.runFor(500);
  await expect(card(page)).toBeHidden();
  await expect(page.locator('#finishCardStatus')).toBeEmpty();
});

test('a second message replaces the card and counts +1', async ({ page }) => {
  await load(page, { finishStyle: 'card', finishToastSec: 10 });
  await run(page, ['busy', 'idle']);
  await run(page, ['busy', 'idle'], [{ id: 'claude:card-two', name: 'Deploy', tool: 'claude' }]);
  await expect(card(page).locator('.fc-name')).toHaveText('Deploy');
  await expect(card(page).locator('.fc-more')).toHaveText('+1');
  await expect(page.locator('#finishCardStatus')).toHaveText('Deploy finished');
});

test('"Until tapped" keeps the card up until a tap closes it', async ({ page }) => {
  await page.clock.install();
  await load(page, { finishStyle: 'card', finishToastSec: 0 });
  await run(page, ['busy', 'idle']);
  await page.clock.runFor(60_000);
  expect(await cardUp(page), 'EXPECTED: still up after a minute').toBe(true);
  await expect(card(page).locator('.fc-bar')).toBeHidden();
  await expect(card(page)).toHaveAttribute('role', 'button');
  await card(page).click();
  expect(await cardUp(page)).toBe(false);
  await expect(card(page)).not.toHaveAttribute('tabindex');
  await page.clock.runFor(500);
  await expect(card(page)).toBeHidden();
});

test('a timed card closes on a tap too, and the next message starts a new count', async ({ page }) => {
  await load(page, { finishStyle: 'card', finishToastSec: 30 });
  await run(page, ['busy', 'idle']);
  await card(page).click();
  await expect(card(page)).toBeHidden();
  await run(page, ['busy', 'idle']);
  expect(await cardUp(page)).toBe(true);
  await expect(card(page).locator('.fc-more')).toBeEmpty();
});

test('Escape closes the card and does not reach the panel behind it, with the focus on the card or not', async ({ page }) => {
  await load(page, { finishStyle: 'card', finishToastSec: 30 });
  await run(page, ['busy', 'idle']);
  await card(page).focus();
  await page.keyboard.press('Escape');
  expect(await cardUp(page)).toBe(false);
  await expect(page.locator('#overview'), 'EXPECTED: the panel\'s Escape did not open the overview').toBeHidden();
  // the card as it comes up, without taking the focus
  await run(page, ['busy', 'idle']);
  await page.evaluate(() => document.activeElement?.blur());
  await page.keyboard.press('Escape');
  expect(await cardUp(page)).toBe(false);
  await expect(page.locator('#overview'), 'EXPECTED: the first Escape only closed the card').toBeHidden();
  // with no card up, Escape is the panel's again
  await page.keyboard.press('Escape');
  await expect(page.locator('#overview')).toBeVisible();
});

test('the Escape that closes the card does not also close the CPU or session details under it', async ({ page }) => {
  await load(page, { finishStyle: 'card', finishToastSec: 30 });
  // the details panels add their own document listener when they open, after the panel's
  await page.evaluate(() => {
    window.detailsEscapes = 0;
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape') window.detailsEscapes++; });
  });
  await run(page, ['busy', 'idle']);
  await page.evaluate(() => document.activeElement?.blur());
  await page.keyboard.press('Escape');
  expect(await cardUp(page)).toBe(false);
  expect(await page.evaluate(() => window.detailsEscapes), 'EXPECTED: the details did not see it').toBe(0);
  await page.keyboard.press('Escape');
  expect(await page.evaluate(() => window.detailsEscapes), 'EXPECTED: with no card up they get Escape again').toBe(1);
});

test('the card is opaque, also in a WebView that does not know color-mix() (before Chromium 111)', async ({ page }) => {
  const backgrounds = () => page.evaluate(() => ['#finishCard', '#finishCard .fc-box'].map((s) => {
    const c = getComputedStyle(document.querySelector(s));
    return { color: c.backgroundColor, image: c.backgroundImage, frame: c.borderTopStyle };
  }));
  await load(page, { finishStyle: 'card', finishToastSec: 30 });
  await run(page, ['busy', 'idle']);
  for (const b of await backgrounds()) {
    expect(b.color).not.toBe('rgba(0, 0, 0, 0)');
    expect(b.image).toContain('gradient');
  }
  // the same stylesheet with every color-mix() unknown, as an older WebView reads it
  await page.evaluate(async () => {
    const link = document.querySelector('link[rel="stylesheet"][href="style.css"]');
    const style = document.createElement('style');
    style.textContent = (await (await fetch(link.href)).text()).replaceAll('color-mix(', 'unknown-mix(');
    link.replaceWith(style);
  });
  const [overlay, box] = await backgrounds();
  expect(overlay.color, 'EXPECTED: the panel does not show through').not.toBe('rgba(0, 0, 0, 0)');
  expect(box.color).not.toBe('rgba(0, 0, 0, 0)');
  expect(box.image, 'EXPECTED: the card keeps its own lighter layer').toContain('linear-gradient');
  expect(box.frame, 'EXPECTED: the card keeps a frame').toBe('solid');
});

test('needs input shows on the card in amber with the toast\'s own timing, even with the finished message off', async ({ page }) => {
  await page.clock.install();
  await load(page, { finishStyle: 'card', finishToast: false, finishToastSec: 0 });
  await run(page, ['busy', 'idle']);
  expect(await cardUp(page), 'EXPECTED: no finished card when the finished message is off').toBe(false);
  await run(page, ['waiting']);
  expect(await cardUp(page)).toBe(true);
  expect(await toastOn(page)).toBe(false);
  await expect(card(page)).toHaveAttribute('data-kind', 'wait');
  await expect(card(page).locator('.fc-state')).toHaveText('Needs your input');
  await expect(card(page).locator('.fc-detail')).toHaveText('permission prompt');
  await expect(page.locator('#finishCardStatus')).toHaveText('Build: permission prompt');
  await page.clock.runFor(3_000);
  expect(await cardUp(page)).toBe(false);
});

test('a failed WorkBuddy turn shows a red card', async ({ page }) => {
  await load(page, { finishStyle: 'card' });
  await run(page, ['busy', 'failed'], [{ id: 'workbuddy:card', name: 'Night build', tool: 'workbuddy' }]);
  await expect(card(page)).toHaveAttribute('data-kind', 'err');
  await expect(card(page).locator('.fc-state')).toHaveText('Failed');
  await expect(card(page).locator('.fc-meta')).toContainText('WorkBuddy');
});

test('the card sits under the night screen, as the toast does', async ({ page }) => {
  const NOON = new Date(2026, 0, 1, 12, 0, 0).getTime();
  await page.clock.install({ time: NOON });
  await load(page, { finishStyle: 'card', finishToastSec: 10 }, { enabled: true, start: '11:00', end: '13:00' });
  await expect(page.locator('body')).toHaveClass(/night/);
  await run(page, ['busy', 'idle']);
  expect(await cardUp(page)).toBe(true);
  const top = await page.evaluate(() => document.elementFromPoint(innerWidth / 2, innerHeight / 2)?.closest('#night, #wake, #finishCard')?.id);
  expect(top).not.toBe('finishCard');
  // Escape and Back belong to the night screen, not to the card under it
  await page.keyboard.press('Escape');
  await page.evaluate(() => window.onAndroidBack());
  expect(await cardUp(page)).toBe(true);
});

test('Android Back closes the card first; a permission prompt over the card keeps its keys', async ({ page }) => {
  await load(page, { finishStyle: 'card', finishToastSec: 30 });
  await run(page, ['busy', 'idle']);
  await page.evaluate(() => window.onAndroidBack());
  expect(await cardUp(page)).toBe(false);
  await expect(page.locator('#overview'), 'EXPECTED: Back only closed the card').toBeHidden();
  await page.evaluate(() => window.onAndroidBack());
  await expect(page.locator('#overview')).toBeVisible();
  // a prompt appears while the card has the focus: Escape, Enter and Space do not close the card behind it
  await page.evaluate(() => window.onAndroidBack());
  await run(page, ['busy', 'idle']);
  await card(page).focus();
  await page.evaluate(() => { document.getElementById('approval').hidden = false; });
  for (const key of ['Escape', 'Enter', ' ']) await card(page).press(key);
  expect(await cardUp(page)).toBe(true);
});

test('the idle dimmer keeps Escape and Back; an enlarged camera keeps the banner', async ({ page }) => {
  await load(page, { finishStyle: 'card', finishToastSec: 30 });
  await run(page, ['busy', 'idle']);
  await page.evaluate(() => document.body.classList.add('dimmed'));
  await page.keyboard.press('Escape');
  await page.evaluate(() => window.onAndroidBack());
  expect(await cardUp(page), 'EXPECTED: the card waits under the dimmer').toBe(true);
  await page.evaluate(() => document.body.classList.remove('dimmed'));
  await page.keyboard.press('Escape');
  expect(await cardUp(page)).toBe(false);
  // the computer's desktop enlarged in a Camera widget: the card would cover it while its keyboard still types
  await page.evaluate(() => { const v = document.createElement('div'); v.className = 'cam cam-big'; document.body.append(v); });
  await run(page, ['busy', 'idle']);
  expect(await cardUp(page)).toBe(false);
  expect(await toastOn(page)).toBe(true);
});

test('with Reduce motion the card fades in without rising', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await load(page, { finishStyle: 'card' });
  await run(page, ['busy', 'idle']);
  const box = await page.evaluate(() => {
    const s = getComputedStyle(document.querySelector('#finishCard .fc-box'));
    return { transform: s.transform, transition: s.transitionProperty };
  });
  expect(box.transform).toBe('none');
  expect(box.transition).not.toContain('transform');
});

test('Display saves and reloads the finished message style', async ({ page }) => {
  await page.goto('/settings/#s/device/display');
  const style = page.getByLabel('Finished message', { exact: true });
  await page.waitForFunction(() => typeof document.getElementById('finishStyle')?.onchange === 'function');
  await expect(style).toHaveValue('banner');
  await style.selectOption('card');
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  await page.reload();
  await expect(style).toHaveValue('card');
});
