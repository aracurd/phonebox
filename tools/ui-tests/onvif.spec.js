const { test, expect } = require('@playwright/test');

// Settings › General › Cameras › a camera's row: find an ONVIF camera and pick its stream. The demo answers
// /api/onvif/* with made-up cameras; a test that needs another answer gives its own.
async function open(page, language) {
  await page.goto('/panel/style.css');
  await page.evaluate((language) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ pages: [], rules: [], shortcuts: [], display: language ? { language } : {}, cameras: { ffmpeg: '', sources: [] } }));
  }, language);
  await page.goto('/settings/#general');
  await page.locator('#cameraAdd').click();
  const row = page.locator('#cameraList .cam-row').first();
  return { row, address: row.locator('input.cal-url') };
}

// the requests the row sends, and what each is answered with (the demo's answer when none is given)
async function answer(page, answers = {}) {
  await page.evaluate((answers) => {
    window.__onvif = [];
    const demo = window.fetch;
    window.fetch = (input, init) => {
      const path = new URL(typeof input === 'string' ? input : input.url, location.href).pathname;
      const action = /\/api\/onvif\/(\w+)$/.exec(path)?.[1];
      if (!action) return demo(input, init);
      window.__onvif.push({ action, body: JSON.parse(init.body) });
      return action in answers ? Promise.resolve(new Response(JSON.stringify(answers[action]), { headers: { 'Content-Type': 'application/json' } })) : demo(input, init);
    };
  }, answers);
}
const sent = (page) => page.evaluate(() => window.__onvif);
const saved = (page) => page.evaluate(async () => (await (await fetch('/api/settings')).json()).cameras.sources);

test('search, pick, ask and choose a stream: only the address field is filled', async ({ page }) => {
  const errors = []; page.on('pageerror', (e) => errors.push(String(e)));
  const { row, address } = await open(page);
  await answer(page);
  await expect(row.locator('.cam-onvif input')).toHaveCount(0);

  await row.locator('.cam-search').click();
  const cameras = row.locator('.cam-onvif select');
  await expect(cameras.locator('option')).toHaveText(['(choose a camera)', 'Front door — 192.168.1.20:8000', 'Garage — https://192.168.1.21']);
  await cameras.selectOption({ index: 1 });
  await expect(address).toHaveValue('192.168.1.20:8000');
  await expect(row.locator('[role=status]')).toHaveText('Address filled in. Now press “Ask the camera…”.');

  await row.locator('.cam-ask').click();
  await row.getByLabel('User name').fill('admin');
  await row.getByLabel('Password').fill('p@ss word');
  await expect(row.getByLabel('Password')).toHaveAttribute('type', 'password');
  await row.getByLabel('Password').press('Enter');
  const streams = row.locator('.cam-onvif select');
  await expect(streams.locator('option')).toHaveText(['(choose a stream)', 'Main (H264 1920x1080)', 'Sub (H264 640x360)']);
  await streams.selectOption({ index: 2 });
  await expect(address).toHaveValue('rtsp://demo:demo@192.168.1.20:554/stream2');
  // the typed login is gone with its fields
  await expect(row.locator('.cam-onvif input')).toHaveCount(0);
  expect((await sent(page)).at(-1)).toEqual({ action: 'streams', body: { address: '192.168.1.20:8000', user: 'admin', password: 'p@ss word' } });

  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  // nothing but the address is saved
  expect(Object.keys((await saved(page))[0]).sort()).toEqual(['fps', 'id', 'name', 'transport', 'url']);
  expect((await saved(page))[0].url).toBe('rtsp://demo:demo@192.168.1.20:554/stream2');
  expect(errors).toEqual([]);
});

test('a camera that already has a stream address is asked at its host, with its login offered again', async ({ page }) => {
  const { row, address } = await open(page);
  await answer(page);
  await address.fill('rtsp://ad%40min:p@ss@192.168.1.20:554/old');
  await row.locator('.cam-ask').click();
  await expect(row.getByLabel('User name')).toHaveValue('ad@min');
  await expect(row.getByLabel('Password')).toHaveValue('p@ss');
  await row.locator('.cam-streams').click();
  await expect(row.locator('.cam-onvif select option')).toHaveCount(3);
  // the login is sent in its two fields, not inside the address
  expect((await sent(page))[0].body).toEqual({ address: 'rtsp://192.168.1.20:554/old', user: 'ad@min', password: 'p@ss' });

  // after a search, the port that camera's ONVIF service is on is used
  await row.locator('.cam-search').click();
  await expect(row.locator('.cam-onvif select option')).toHaveCount(3);
  await row.locator('.cam-ask').click();
  await row.locator('.cam-streams').click();
  await expect.poll(async () => (await sent(page)).at(-1).body.address).toBe('192.168.1.20:8000');

  // editing the address drops what was found for the old one
  await address.fill('192.168.1.30');
  await expect(row.locator('.cam-onvif select')).toHaveCount(0);
  await expect(row.locator('.cam-onvif input')).toHaveCount(0);
});

test('an @ behind the host is not taken for a login', async ({ page }) => {
  const { row, address } = await open(page);
  await answer(page);
  await address.fill('rtsp://admin:pw@192.168.1.20/live?email=a@b');
  await row.locator('.cam-ask').click();
  await row.locator('.cam-streams').click();
  await expect(row.locator('.cam-onvif select')).toHaveCount(1);
  expect((await sent(page))[0].body).toEqual({ address: 'rtsp://192.168.1.20/live?email=a@b', user: 'admin', password: 'pw' });
});

test('Revert drops the streams that were found for the edited address', async ({ page }) => {
  const { row, address } = await open(page);
  await answer(page);
  await address.fill('rtsp://192.168.1.40/a');
  await page.locator('#save').click();
  await expect(page.locator('#save')).toBeDisabled();
  await address.fill('192.168.1.20');
  await row.locator('.cam-ask').click();
  await row.locator('.cam-streams').click();
  await expect(row.locator('.cam-onvif select')).toHaveCount(1);
  await page.locator('#revert').click();
  await expect(address).toHaveValue('rtsp://192.168.1.40/a');
  await expect(row.locator('.cam-onvif select')).toHaveCount(0);
  await expect(row.locator('.cam-onvif input')).toHaveCount(0);
});

for (const [error, text] of Object.entries({
  address: 'First type the camera’s address in the address field (like 192.168.1.20), or search the network.',
  notLocal: 'Only a camera on your own network can be asked.',
  login: 'The camera refused the user name or password.',
  basic: 'This camera only takes a sign-in that sends the password as plain text, so PhoneBox doesn’t use it. Type the stream address by hand.',
  noAnswer: 'No answer. Check the address, or search the network.',
  badAnswer: 'The camera gave no usable stream address. Type it by hand.',
  tooLarge: 'The camera gave no usable stream address. Type it by hand.',
  noStream: 'The camera gave no usable stream address. Type it by hand.',
})) {
  test(`the row says what went wrong: ${error}`, async ({ page }) => {
    const { row, address } = await open(page);
    await answer(page, { streams: { streams: null, error } });
    await address.fill('192.168.1.20');
    await row.locator('.cam-ask').click();
    await row.locator('.cam-streams').click();
    await expect(row.locator('[role=status]')).toHaveText(text);
    await expect(address).toHaveValue('192.168.1.20');
  });
}

test('an empty address and an empty search are said, and nothing is sent without a press', async ({ page }) => {
  const { row } = await open(page);
  await answer(page, { search: { cameras: [] } });
  await row.locator('.cam-ask').click();
  await expect(row.locator('[role=status]')).toContainText('First type the camera’s address');
  expect(await sent(page)).toEqual([]);
  await row.locator('.cam-search').click();
  await expect(row.locator('[role=status]')).toHaveText('No camera answered. Type its address in the address field.');
});

test('names from the network are shown as text', async ({ page }) => {
  const { row, address } = await open(page);
  const name = '<img src=x onerror="window.__ran=1">';
  await answer(page, { search: { cameras: [{ address: '192.168.1.20', name }] }, streams: { streams: [{ name, url: 'rtsp://192.168.1.20/a' }] } });
  await row.locator('.cam-search').click();
  await expect(row.locator('.cam-onvif option').nth(1)).toHaveText(`${name} — 192.168.1.20`);
  await address.fill('192.168.1.20');
  await row.locator('.cam-ask').click();
  await row.locator('.cam-streams').click();
  await expect(row.locator('.cam-onvif option').nth(1)).toHaveText(name);
  await expect(page.locator('#cameraList img')).toHaveCount(0);
  expect(await page.evaluate(() => window.__ran)).toBeUndefined();
});

test('the screen and a browser tab have no address, so no search', async ({ page }) => {
  await open(page);
  await page.locator('#cameraAddTab').click();
  await expect(page.locator('#cameraList .cam-row')).toHaveCount(2);
  await expect(page.locator('#cameraList .cam-onvif')).toHaveCount(1);
});

test('the row is translated', async ({ page }) => {
  const { row } = await open(page, 'de');
  await expect(row.locator('.cam-search')).toHaveText('Im Netzwerk suchen');
  await expect(row.locator('.cam-ask')).toHaveText('Kamera fragen…');
});
