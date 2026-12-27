// Settings › Phone connection: a phone on the USB cable that nobody trusted on this computer waits (UsbTrust). The page
// says so in a banner on every section and lists it with Trust and Ignore; the answer's lists and version are taken on,
// so the next Save neither fails nor puts the old lists back. The phone's own name is shown as text, never as markup.
const { test, expect } = require('@playwright/test');

const STRANGER = { serial: 'STRANGER1', name: 'Pixel 9 <img src=x onerror="window.__xss=1">', model: 'Pixel 9' };

async function open(page, hash = '#s/system/conn') {
  await page.goto('/panel/style.css');
  await page.evaluate(() => localStorage.setItem('pb-demo-config', JSON.stringify({ display: { language: 'en', theme: 'default' }, pages: [] })));
  await page.goto('/settings/' + hash);
  await page.waitForFunction(() => typeof cfg === 'object' && cfg && Array.isArray(cfg.pages));
  await page.evaluate((stranger) => {
    const real = window.fetch;
    window.__sent = [];
    window.__waiting = [stranger];
    window.fetch = async (input, init) => {
      const url = String(input);
      if (url.endsWith('/api/info')) {
        const info = await (await real(input, init)).json();
        return Response.json({ ...info, untrusted: window.__waiting });
      }
      if (url.includes('/api/settings/usb-')) {
        window.__sent.push({ url, method: init?.method, version: init?.headers?.['X-Config-Version'] });
        window.__waiting = [];
        const trust = url.includes('usb-trust');
        return Response.json({ ok: true, version: '999', trustedUsbSerials: trust ? ['STRANGER1'] : [], ignoredDeviceSerials: trust ? [] : ['STRANGER1'] });
      }
      return real(input, init);
    };
  }, STRANGER);
  await page.evaluate(() => loadInfo());
}

test('a waiting phone shows a banner and Trust trusts it, with the new version taken on', async ({ page }) => {
  await open(page);
  const banner = page.locator('#usbTrustBanner');
  await expect(banner).toBeVisible();
  await expect(banner).toContainText('A phone on USB is waiting for you to trust it');
  await expect(banner).toContainText('STRANGER1');
  // the name the phone reports is text: no element comes from it
  await expect(page.locator('#usbTrustBannerText')).toContainText('<img src=x');
  expect(await page.locator('#usbTrustBanner img, #usbUntrustedList img').count()).toBe(0);
  await expect(page.locator('#usbUntrusted')).toBeVisible();
  const versionBefore = await page.evaluate(() => cfgVersion);

  await page.locator('#usbUntrustedList button', { hasText: 'Trust' }).click();
  await expect.poll(() => page.evaluate(() => window.__sent.length)).toBe(1);
  const sent = await page.evaluate(() => window.__sent[0]);
  expect(sent.url).toBe('/api/settings/usb-trust?serial=STRANGER1');
  expect(sent.method).toBe('POST');
  expect(sent.version).toBe(versionBefore);
  await expect(page.locator('#usbTrustBanner')).toBeHidden();
  await expect(page.locator('#usbUntrusted')).toBeHidden();
  expect(await page.evaluate(() => cfgVersion)).toBe('999');
  expect(await page.evaluate(() => cfg.trustedUsbSerials)).toEqual(['STRANGER1']);
  expect(await page.evaluate(() => JSON.parse(saved).trustedUsbSerials)).toEqual(['STRANGER1']);
  await expect(page.locator('#save')).toBeDisabled(); // nothing left unsaved
  expect(await page.evaluate(() => window.__xss)).toBeUndefined();
});

test('Ignore puts the phone with the ignored devices and keeps the page clean', async ({ page }) => {
  await open(page);
  await page.locator('#usbUntrustedList button', { hasText: 'Ignore device' }).click();
  await expect.poll(() => page.evaluate(() => window.__sent.map((s) => s.url))).toEqual(['/api/settings/usb-ignore?serial=STRANGER1']);
  await expect(page.locator('#usbTrustBanner')).toBeHidden();
  await expect(page.locator('#ignoredDeviceSerials')).toHaveValue(/STRANGER1/);
  expect(await page.evaluate(() => cfg.ignoredDeviceSerials)).toContain('STRANGER1');
  await expect(page.locator('#save')).toBeDisabled();
});

test('the banner shows on another section, and Review opens Phone connection', async ({ page }) => {
  await open(page, '#pages');
  await expect(page.locator('#usbTrustBanner')).toBeVisible();
  await page.click('#usbTrustReview');
  await expect(page).toHaveURL(/#s\/system\/conn$/);
  await expect(page.locator('#usbUntrusted')).toBeVisible();
  await expect(page.locator('#usbUntrustedList button', { hasText: 'Trust' })).toBeVisible();
});

test('the question is translated', async ({ page }) => {
  await open(page);
  await page.evaluate(() => { cfg.display.language = 'de'; window.PhoneBoxI18n.setLang('de'); loadInfo(); });
  await expect(page.locator('#usbTrustBannerText')).toContainText('Ein Telefon am USB wartet');
});
