// The Lights widget: how each light is set, the switch and the sliders behind the widget's own option, and Settings ›
// Connections › Lights. The demo answers as the agent would, from made-up lights.
const { test, expect } = require('@playwright/test');

const LIGHTS = { enabled: true, elgato: [{ id: 'key-light', name: 'Key Light', host: '192.168.1.80', port: 9123 }, { id: 'fill-light', name: 'Fill Light', host: '192.168.1.81', port: 9123 }] };
const config = (options = {}, { lights = LIGHTS, language = 'en', size = { w: 5, h: 6 } } = {}) => ({
  night: { enabled: false }, rules: [], shortcuts: [], display: { language }, lights,
  pages: [{ id: 'one', title: 'One', widgets: [{ id: 'l', type: 'lights', x: 0, y: 0, ...size, options }] }],
});
async function open(page, cfg, at = '/panel/') {
  await page.goto('/panel/');
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, cfg);
  await page.goto(at);
  await page.reload();
}
const row = (page, name) => page.locator('.w-lights .lt-row', { hasText: name });
const slide = (locator, value) => locator.evaluate((el, v) => { el.value = v; for (const type of ['input', 'change']) el.dispatchEvent(new Event(type, { bubbles: true })); }, String(value));
const saved = (page) => page.evaluate(() => JSON.parse(localStorage.getItem('pb-demo-lights') || '{}'));

test('without the option the widget only shows the lights', async ({ page }) => {
  await open(page, config());
  await expect(row(page, 'Key Light')).toContainText('On · 42% · 4700 K');
  await expect(row(page, 'Fill Light')).toContainText('Off · 20% · 3400 K');
  await expect(page.locator('.w-lights').locator('button, input')).toHaveCount(0);
});

test('the option brings a switch and the sliders, and a change goes to that light only', async ({ page }) => {
  await open(page, config({ control: true }));
  const fill = row(page, 'Fill Light'), toggle = fill.getByRole('button');
  await expect(toggle).toHaveAttribute('aria-pressed', 'false');
  await toggle.click();
  await expect(toggle).toHaveAttribute('aria-pressed', 'true');
  await slide(fill.getByLabel('Brightness'), 75);
  await expect(fill.locator('.lt-value').first()).toHaveText('75%');
  await expect.poll(async () => (await saved(page))['fill-light']?.brightness).toBe(75);
  await slide(fill.getByLabel('Color temperature'), 6500);
  await expect.poll(() => saved(page)).toMatchObject({ 'fill-light': { on: true, brightness: 75, temperature: 6500 }, 'key-light': { on: true, brightness: 42, temperature: 4700 } });
});

test('a refused change says so and the old state comes back', async ({ page }) => {
  await open(page, config({ control: true }));
  const key = row(page, 'Key Light');
  await expect(key.getByRole('button')).toHaveAttribute('aria-pressed', 'true');
  await page.evaluate(() => {
    const real = window.fetch.bind(window);
    window.fetch = (url, init) => (String(url).includes('/lights/set/') ? Promise.resolve(new Response('{"code":"refused"}', { status: 502 })) : real(url, init));
  });
  await slide(key.getByLabel('Brightness'), 90);
  await expect(page.getByText('The light did not take the change')).toBeVisible();
  await expect(key.getByLabel('Brightness')).toHaveValue('42');
});

test('a change the computer never answers does not hold the widget', async ({ page }) => {
  await page.clock.install();
  await open(page, config({ control: true }));
  const key = row(page, 'Key Light').getByRole('button'), fill = row(page, 'Fill Light').getByRole('button');
  await expect(fill).toHaveAttribute('aria-pressed', 'false');
  await page.evaluate(() => {
    const real = window.fetch.bind(window);
    let first = true;
    window.fetch = (url, init) => {
      if (!String(url).includes('/lights/set/') || !first) return real(url, init);
      first = false; // the headers come, the rest never does
      return Promise.resolve(new Response(new ReadableStream({}), { headers: { 'Content-Type': 'application/json' } }));
    };
  });
  await key.click();
  await page.clock.runFor(10_500);
  await expect(page.getByText('The PC did not answer')).toBeVisible();
  await fill.click();
  await expect(fill).toHaveAttribute('aria-pressed', 'true');
});

test('a change without an answer holds its own light only', async ({ page }) => {
  await open(page, config({ control: true }));
  const key = row(page, 'Key Light').getByRole('button'), fill = row(page, 'Fill Light').getByRole('button');
  await expect(key).toBeEnabled();
  await page.evaluate(() => {
    const real = window.fetch.bind(window);
    window.__fill = { state: 'connected', on: false, brightness: 10, temperature: 4000 };
    window.__set = [];
    window.fetch = (url, init) => {
      const u = String(url);
      if (u.includes('/lights/set/')) { window.__set.push(u.match(/set\/([^?]+)/)[1]); return new Promise(() => {}); }
      if (/\/lights$/.test(u)) return Promise.resolve(new Response(JSON.stringify({ enabled: true, lights: [
        { id: 'key-light', name: 'Key Light', state: 'connected', on: false, brightness: 77, temperature: 4000 }, { id: 'fill-light', name: 'Fill Light', ...window.__fill }] }), { headers: { 'Content-Type': 'application/json' } }));
      return real(url, init);
    };
  });
  await expect(row(page, 'Key Light').getByLabel('Brightness')).toHaveValue('77', { timeout: 10_000 });
  await slide(row(page, 'Key Light').getByLabel('Brightness'), 30);
  await page.evaluate(() => { window.__fill.brightness = 55; });
  await expect(row(page, 'Fill Light').getByLabel('Brightness')).toHaveValue('55', { timeout: 8_000 }); // still follows its light
  await expect(row(page, 'Key Light').getByLabel('Brightness')).toHaveValue('30'); // not pulled back while its change is on the way
  await key.click();
  await fill.click();
  expect(await page.evaluate(() => window.__set)).toEqual(['key-light', 'fill-light']);
});

test('one light by its name, and a word for each thing that is missing', async ({ page }) => {
  await open(page, config({ light: 'fill light' }));
  await expect(page.locator('.w-lights .lt-row')).toHaveCount(1);
  for (const [cfg, text] of [
    [config({ light: 'Nobody' }), 'No light with this name'],
    [config({}, { lights: { enabled: true, elgato: [] } }), 'Add a light in Settings'],
    [config({}, { lights: { ...LIGHTS, enabled: false } }), 'Turn on the lights in Settings'],
  ]) {
    await open(page, cfg);
    await expect(page.locator('.w-lights')).toContainText(text);
  }
});

test('a light that cannot be reached shows no old values', async ({ page }) => {
  await open(page, config({ control: true }));
  await expect(row(page, 'Key Light').getByLabel('Brightness')).toBeVisible();
  await page.evaluate(() => {
    const real = window.fetch.bind(window);
    window.fetch = (url, init) => (/\/lights$/.test(String(url)) ? Promise.resolve(new Response(JSON.stringify({ enabled: true, lights: [
      { id: 'key-light', name: 'Key Light', state: 'error', errorKind: 'network', on: null, brightness: null, temperature: null }] }), { headers: { 'Content-Type': 'application/json' } })) : real(url, init));
  });
  await expect(row(page, 'Key Light')).toContainText('can\'t be reached', { timeout: 10_000 });
  await expect(row(page, 'Key Light').getByRole('button')).toBeDisabled();
  await expect(row(page, 'Key Light').locator('input:visible')).toHaveCount(0);
});

test('Settings adds, tests and saves a light', async ({ page }) => {
  await open(page, config({}, { lights: { enabled: false, elgato: [] } }), '/settings/#s/connections/lights');
  const card = page.locator('#lightsCard');
  await expect(card).toBeVisible();
  await card.locator('#lightsAdd').click();
  await card.getByLabel('Name').fill('Desk');
  await card.getByLabel('IP address').fill('192.168.1.90');
  await card.getByRole('button', { name: 'Test' }).click();
  await expect(card.getByRole('status')).toHaveText('Found: Elgato Key Light Air');
  await page.locator('#save').click();
  await expect.poll(() => page.evaluate(() => JSON.parse(localStorage.getItem('pb-demo-config')).lights.elgato)).toMatchObject([{ name: 'Desk', host: '192.168.1.90', port: 9123 }]);
});

test('two new lights with the same name are two lights in the demo, and keep their ids', async ({ page }) => {
  const light = (name, host) => ({ name, host, port: 9123 });
  const save = (elgato) => page.evaluate(async (elgato) => {
    const cfg = await (await fetch('/api/settings')).json();
    cfg.lights = { enabled: true, elgato };
    await fetch('/api/settings', { method: 'PUT', headers: { 'X-Config-Version': String((await (await fetch('/api/config')).json()).version) }, body: JSON.stringify(cfg) });
    return JSON.parse(localStorage.getItem('pb-demo-config')).lights.elgato;
  }, elgato);
  await open(page, config({ control: true }), '/settings/#s/connections/lights');
  const kept = await save([light('Desk', '192.168.1.2'), light('Desk', '192.168.1.3'), light('Света', '192.168.1.4'), light('Лампа', '192.168.1.5')]);
  expect(kept.map((l) => l.id)).toEqual(['desk', 'desk-2', 'light', 'light-2']);
  kept[0].name = 'Window';
  expect((await save([light('Desk', '192.168.1.6'), ...kept])).map((l) => l.id)).toEqual(['desk-3', 'desk', 'desk-2', 'light', 'light-2']);
  // an id the agent would not take is replaced, and a long name gives one it takes
  const odd = await save([{ ...light('Desk', '192.168.1.2'), id: 'Not An Id' }, { ...light('Shelf', '192.168.1.3'), id: 'x'.repeat(49) }, light('a'.repeat(60), '192.168.1.4')]);
  expect(odd.map((l) => l.id)).toEqual(['desk', 'shelf', 'a'.repeat(40)]);
  await save(kept);
  await page.goto('/panel/');
  await expect(page.locator('.w-lights .lt-row')).toHaveCount(4);
});

test('the widget speaks the chosen language', async ({ page }) => {
  await open(page, config({ control: true }, { language: 'de' }));
  await expect(row(page, 'Key Light').getByLabel('Farbtemperatur')).toBeVisible();
  await expect(row(page, 'Key Light')).toContainText('An');
});
