const { test, expect } = require('@playwright/test');

async function mixer(page, routeOutput, platform = 'windows') {
  await page.addInitScript(({ routeOutput, platform }) => {
    window.__demoOs = platform;
    window.__demoPulse = platform === 'linux';
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'audio', title: 'Audio', widgets: [{
        id: 'mixer', type: 'audio-mixer', x: 0, y: 0, w: 2, h: 2, options: { routeOutput },
      }] }],
    }));
  }, { routeOutput, platform });
  await page.goto('/panel/');
  await expect(page.getByRole('slider', { name: 'Browser volume' })).toBeAttached();
}

test('the minimum-size mixer opens a picker and follows observed output after a request', async ({ page }) => {
  await mixer(page, true);
  const browser = page.getByRole('button', { name: 'App output: Browser' });
  await expect(browser).toHaveText('Desk speakers');

  // Windows can acknowledge the request long before the stream moves.
  await page.evaluate(() => {
    const fetch = window.fetch;
    let waiting = true;
    window.fetch = (input, init) => {
      if (waiting && String(input).includes('/controls/command/route-application?')) {
        waiting = false;
        return Promise.resolve(Response.json({ ok: true }));
      }
      return fetch(input, init);
    };
  });

  await browser.click();
  const dialog = page.getByRole('dialog', { name: 'App output' });
  await expect(dialog).toBeVisible();
  await expect(dialog.getByRole('button', { name: 'Desk microphone' })).toHaveCount(0);
  await dialog.getByRole('button', { name: 'Headphones' }).click();
  await expect(page.locator('#toast')).toContainText('Routing requested');
  await expect(browser).toHaveText('Desk speakers');

  await browser.click();
  await dialog.getByRole('button', { name: 'Headphones' }).click();
  await expect(browser).toHaveText('Headphones');
  await expect(page.getByRole('button', { name: 'App output: Spotify' })).toHaveText('Desk speakers');
});

test('the mixer hides the picker by default', async ({ page }) => {
  await mixer(page, undefined);
  await expect(page.getByRole('button', { name: 'App output: Browser' })).toHaveCount(0);
});

test('the picker works with Linux application streams', async ({ page }) => {
  await mixer(page, true, 'linux');
  const browser = page.getByRole('button', { name: 'App output: Browser' });
  await browser.click();
  await page.getByRole('dialog', { name: 'App output' }).getByRole('button', { name: 'Headphones' }).click();
  await expect(browser).toHaveText('Headphones');
});
