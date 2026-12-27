const { test, expect } = require('@playwright/test');

// #613: without a full audio backend (macOS, or Linux without pactl) the agent reports only the system output
// (PortableDeckNative: no sessions, no inputs, one output that cannot be switched; the demo answers the same for
// __demoOs). The deck widgets that need more say so instead of an empty list. With pactl (__demoPulse) Linux reports
// every device and application stream, and the widgets work as on Windows. macOS lists every device through Core
// Audio (MacDeckAudio) but no application streams and no per-channel volume.
async function show(page, type, os, pulse = false, options = {}) {
  await page.addInitScript(([os, pulse]) => { window.__demoOs = os; window.__demoPulse = pulse; }, [os, pulse]);
  await page.goto('/panel/style.css');
  await page.evaluate(([type, options]) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'controls', title: 'Controls', widgets: [{ id: 'control', type, x: 0, y: 0, w: 12, h: 6, options }] }] }));
  }, [type, options]);
  await page.goto('/panel/');
}

// each widget's own control: a session's volume slider, an output's button, the enabled push-to-talk button
for (const [type, text, control] of [
  ['audio-mixer', 'Per-app volume is only on Windows for now', (page) => page.getByRole('slider', { name: 'Spotify volume', exact: true })],
  ['audio-outputs', 'Switching audio devices is only on Windows for now', (page) => page.getByRole('button', { name: 'Headphones', exact: true })],
  ['audio-devices', 'Switching audio devices is only on Windows for now', (page) => page.getByRole('button', { name: 'Headphones', exact: true })],
  ['push-to-talk', 'Microphone control is only on Windows for now', (page) => page.getByRole('button', { name: 'Hold to talk' })],
]) {
  test(`${type} says it is Windows-only on Linux`, async ({ page }) => {
    await show(page, type, 'linux');
    await expect(page.getByText(text, { exact: true }).first()).toBeVisible();   // the audio devices card says it once per section
    await expect(control(page).and(page.locator(':enabled'))).toHaveCount(0); // push-to-talk stays, disabled
  });

  for (const [label, os, pulse] of [['on Windows', 'windows', false], ['on Linux with pactl', 'linux', true]]) {
    test(`${type} keeps its controls ${label}`, async ({ page }) => {
      await show(page, type, os, pulse);
      await expect(control(page)).toBeVisible();
      await expect(control(page)).toBeEnabled();
      await expect(page.getByText(text, { exact: true })).toHaveCount(0);
    });
  }

  // pactl answered once, then the sound server stopped: the agent reports audio unavailable, which is not Windows-only
  test(`${type} says audio is unavailable when the sound server stops`, async ({ page }) => {
    await show(page, type, 'linux', 'down');
    await expect(page.getByText('The sound server did not answer (pactl)', { exact: true }).first()).toBeVisible();
    await expect(page.getByText(text, { exact: true })).toHaveCount(0);
  });
}

test('device-volume controls the system output on Linux', async ({ page }) => {
  await show(page, 'device-volume', 'linux');
  const output = page.getByRole('slider', { name: 'System output volume', exact: true });
  await expect(output).toBeVisible();
  const before = Number(await output.inputValue());
  await output.focus(); await output.press('ArrowLeft');
  await expect(output).toHaveValue(String(before - 1));
  // the command reached the demo agent's "default" device, which follows the computer's volume
  await expect.poll(() => page.evaluate(async () => (await (await fetch('/agent/api/controls/state')).json()).audio.devices[0].volume)).toBe(before - 1);
});

test('a mute-only device command keeps a volume set elsewhere on Linux', async ({ page }) => {
  await show(page, 'device-volume', 'linux');
  await expect(page.getByRole('slider', { name: 'System output volume', exact: true })).toBeVisible();
  const after = await page.evaluate(async () => {
    const post = (p) => fetch(p, { method: 'POST' }).then((r) => r.json());
    await post('/agent/api/volume?level=23');                                      // e.g. the volume keys
    await post('/agent/api/controls/command/device?id=default&muted=true');       // mute only
    return (await (await fetch('/agent/api/controls/state')).json()).audio.devices[0];
  });
  expect(after).toMatchObject({ volume: 23, muted: true });
});

// macOS: Core Audio lists every output and microphone, so switching devices and the microphone work as on Windows
for (const [type, control] of [
  ['audio-outputs', (page) => page.getByRole('button', { name: 'Headphones', exact: true })],
  ['audio-devices', (page) => page.getByRole('button', { name: 'Headphones', exact: true })],
  ['push-to-talk', (page) => page.getByRole('button', { name: 'Hold to talk' })],
]) {
  test(`${type} keeps its controls on macOS`, async ({ page }) => {
    await show(page, type, 'macos');
    await expect(control(page)).toBeVisible();
    await expect(control(page)).toBeEnabled();
    await expect(page.getByText(/only on Windows for now/)).toHaveCount(0);
  });
}

test('an output picked on macOS becomes the default', async ({ page }) => {
  await show(page, 'audio-outputs', 'macos');
  await page.getByRole('button', { name: 'Headphones', exact: true }).click();
  await expect.poll(() => page.evaluate(async () =>
    (await (await fetch('/agent/api/controls/state')).json()).audio.devices.find((d) => d.id === 'headphones').default)).toBe(true);
});

// what macOS does not list keeps its own message instead of an empty "No matching audio devices"
for (const [type, text] of [
  ['audio-mixer', 'Per-app volume is only on Windows for now'],
  ['audio-balance', 'Balance is only on Windows for now'],
]) {
  test(`${type} says it is Windows-only on macOS`, async ({ page }) => {
    await show(page, type, 'macos');
    await expect(page.getByText(text, { exact: true })).toBeVisible();
    await expect(page.getByText('No matching audio devices', { exact: true })).toHaveCount(0);
  });
}

// before macOS listed every device, its only device was "default" (the system output): a widget saved with it follows
// the default output instead of finding nothing
test('a device-volume widget saved with the old system output follows the default output on macOS', async ({ page }) => {
  await show(page, 'device-volume', 'macos', false, { device: 'default' });
  await expect(page.getByRole('slider', { name: 'Desk speakers volume', exact: true })).toBeVisible();
  await expect(page.getByText('No matching audio devices', { exact: true })).toHaveCount(0);
});

// a monitor's speakers have no volume macOS can set: listed, with the slider and mute off and the reason shown
test('a device without a volume says it is unavailable on macOS', async ({ page }) => {
  await show(page, 'device-volume', 'macos');
  const slider = page.getByRole('slider', { name: 'Desk display volume', exact: true });
  await expect(slider).toBeDisabled();
  await expect(page.getByRole('button', { name: 'Mute Desk display' })).toBeDisabled();
  await expect(page.locator('.deck-channel', { hasText: 'Desk display' }).getByText('Unavailable', { exact: true })).toBeVisible();
  // the controllable devices keep their numbers
  await expect(page.getByRole('slider', { name: 'Desk speakers volume', exact: true })).toBeEnabled();
});

// ...but it can still be the default output
test('a device without a volume can be made the default output on macOS', async ({ page }) => {
  await show(page, 'audio-outputs', 'macos');
  await page.getByRole('button', { name: 'Desk display', exact: true }).click();
  await expect.poll(() => page.evaluate(async () =>
    (await (await fetch('/agent/api/controls/state')).json()).audio.devices.find((d) => d.id === 'display-audio').default)).toBe(true);
  await expect(page.getByText('Device unavailable')).toHaveCount(0);
});

// a microphone with a mute but no volume: no slider at 100, but its mute button works
test('a microphone with only a mute keeps its mute button and shows no volume on macOS', async ({ page }) => {
  await show(page, 'microphone', 'macos', false, { device: 'conference-mic' });
  await expect(page.getByRole('slider', { name: 'Conference microphone volume', exact: true })).toBeDisabled();
  await expect(page.locator('.deck-channel', { hasText: 'Conference microphone' }).getByText('Unavailable', { exact: true })).toBeVisible();
  const mute = page.getByRole('button', { name: 'Mute Conference microphone' });
  await expect(mute).toBeEnabled();
  await mute.click();
  await expect.poll(() => page.evaluate(async () =>
    (await (await fetch('/agent/api/controls/state')).json()).audio.devices.find((d) => d.id === 'conference-mic').muted)).toBe(true);
});

// ...and Emergency mute, "Unmute microphones" and push-to-talk reach it like any other microphone
test('the bulk mutes and push-to-talk reach a microphone with only a mute on macOS', async ({ page }) => {
  await show(page, 'microphone', 'macos', false, { device: 'conference-mic' });
  const conference = () => page.evaluate(async () =>
    (await (await fetch('/agent/api/controls/state')).json()).audio.devices.find((d) => d.id === 'conference-mic'));
  const command = (path) => page.evaluate(async (path) =>
    (await fetch('/agent/api/controls/command/' + path, { method: 'POST' })).json(), path);
  expect((await conference()).muted).toBe(false);
  expect((await command('panic')).ok).toBe(true);
  expect((await conference()).muted).toBe(true);
  expect((await command('mics-on')).mics).toBe('unmuted');
  expect((await conference()).muted).toBe(false);
  expect((await command('ptt?id=conference-mic&op=begin')).ok).toBe(true);
});

// two holds on it at once: it goes back to how it was only when the last one ends, as MicrophoneLeases does
test('overlapping push-to-talk holds on a microphone with only a mute share its original state on macOS', async ({ page }) => {
  await show(page, 'microphone', 'macos', false, { device: 'conference-mic' });
  const muted = () => page.evaluate(async () =>
    (await (await fetch('/agent/api/controls/state')).json()).audio.devices.find((d) => d.id === 'conference-mic').muted);
  const command = (path) => page.evaluate(async (path) =>
    (await fetch('/agent/api/controls/command/' + path, { method: 'POST' })).json(), path);
  expect((await command('device?id=conference-mic&muted=true')).ok).toBe(true);
  const a = (await command('ptt?id=conference-mic&op=begin')).lease;
  const b = (await command('ptt?id=conference-mic&op=begin')).lease;
  expect(await muted()).toBe(false);
  expect((await command(`ptt?id=conference-mic&op=end&lease=${a}`)).ok).toBe(true);
  expect(await muted()).toBe(false); // the other hold still has it open
  expect((await command(`ptt?id=conference-mic&op=end&lease=${b}`)).ok).toBe(true);
  expect(await muted()).toBe(true);
});
