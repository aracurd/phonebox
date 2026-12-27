// Settings › Phone connection › Wi-Fi ADB › Pair with a QR code (#2317): the page shows the agent's code, asks how it goes
// while it is on screen, and says what came of it.
const { test, expect } = require('@playwright/test');

async function open(page, language = 'en') {
  await page.goto('/panel/style.css');
  await page.evaluate((language) => localStorage.setItem('pb-demo-config', JSON.stringify({ display: { language, theme: 'default' }, pages: [] })), language);
  await page.goto('/settings/#s/system/conn');
  await page.evaluate(() => {
    const real = window.fetch;
    window.__sent = [];
    window.__start = { status: 200, body: { id: 'one', svg: '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1 1"/>', seconds: 120 } };
    window.__state = { state: 'waiting', secondsLeft: 118 };
    window.fetch = async (input, init) => {
      const url = String(input);
      if (!url.includes('/api/adb/wifi/qr')) return real(input, init);
      const post = init?.method === 'POST';
      window.__sent.push(url + (post ? ' ' + init.body : ''));
      const [status, body] = post && !url.endsWith('/hide') ? [window.__start.status, window.__start.body] : window.__state ? [200, window.__state] : [404, {}];
      return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
    };
  });
}
const status = (page) => page.locator('#wifiAdbQrStatus');
const code = (page) => page.locator('#wifiAdbQrCode');
const state = (page, s) => page.evaluate((s) => { window.__state = s; }, s);

test('the code is shown, then the phone pairs, connects and is remembered', async ({ page }) => {
  await open(page);
  await expect(code(page)).toBeHidden();
  await page.check('#wifiAdbQrRemember');
  await page.click('#wifiAdbQrShow');
  await expect(code(page)).toBeVisible();
  await expect(code(page)).toHaveAttribute('src', /^data:image\/svg\+xml/);
  await expect(status(page)).toHaveText('Waiting for the phone… 118 s');
  await state(page, { state: 'waiting', secondsLeft: 60 });
  await expect(status(page)).toContainText('use the pairing code below');
  await state(page, { state: 'connecting' });
  await expect(status(page)).toHaveText('Paired. Connecting…');
  await expect(code(page)).toBeHidden();
  await state(page, { state: 'done', remembered: true });
  await expect(status(page)).toHaveText(/^Connected\. It is remembered/);
  await expect(page.locator('#wifiAdbQrHide')).toBeHidden();
  const sent = await page.evaluate(() => window.__sent);
  expect(sent[0]).toBe('/api/adb/wifi/qr {"remember":true}');
  expect(sent[1]).toBe('/api/adb/wifi/qr?id=one');
  // it is over: nothing more is asked
  await page.waitForTimeout(1300);
  expect(await page.evaluate(() => window.__sent.length)).toBe(sent.length);
});

test('hiding the code tells the agent and stops asking', async ({ page }) => {
  await open(page);
  await page.click('#wifiAdbQrShow');
  await expect(code(page)).toBeVisible();
  await page.click('#wifiAdbQrHide');
  await expect(code(page)).toBeHidden();
  await expect(status(page)).toHaveText('');
  await expect.poll(() => page.evaluate(() => window.__sent.at(-1))).toBe('/api/adb/wifi/qr/hide {"id":"one"}');
});

test('a code hidden before it arrived is not shown, and opening another card ends one', async ({ page }) => {
  await open(page);
  await page.click('#wifiAdbQrShow');
  await expect(code(page)).toBeVisible();
  await page.evaluate(() => { // a second code, whose answer comes late
    const now = window.fetch;
    window.__start.body = { ...window.__start.body, id: 'two' };
    window.fetch = async (input, init) => { const r = await now(input, init); if (String(input).endsWith('/qr')) await new Promise((f) => { window.__late = f; }); return r; };
  });
  await page.click('#wifiAdbQrShow');
  await page.click('#wifiAdbQrHide');
  await page.evaluate(() => window.__late());
  await expect.poll(() => page.evaluate(() => window.__sent.at(-1))).toBe('/api/adb/wifi/qr/hide {"id":"two"}');
  await expect(code(page)).toBeHidden();
  await page.click('#wifiAdbQrShow');
  await page.evaluate(() => window.__late());
  await expect(code(page)).toBeVisible();
  await page.evaluate(() => { location.hash = '#s/data/mediaArtwork'; });
  await expect.poll(() => page.evaluate(() => window.__sent.filter((x) => x.includes('/hide')).length)).toBe(3);
});

test('failures and an expired code are said in the page\'s language', async ({ page }) => {
  await open(page, 'tr');
  for (const [s, text] of [[{ state: 'failed', errorKind: 'qrNoPort' }, /^Eşleştirildi ama/], [{ state: 'expired' }, /^Kodun süresi doldu\./], [null, /^Kodun süresi doldu\./]]) {
    await state(page, s);
    await page.click('#wifiAdbQrShow');
    await expect(status(page)).toHaveText(text);
    await expect(code(page)).toBeHidden();
  }
  await page.evaluate(() => { window.__start = { status: 400, body: { ok: false, errorKind: 'adb' } }; });
  await page.click('#wifiAdbQrShow');
  await expect(status(page)).toContainText('ADB');
  await expect(code(page)).toBeHidden();
});
