const { test, expect } = require('@playwright/test');

const HTML = `<script>
window.messages = [];
window.maps = [];
phonebox.on('push', map => maps.push(map));
addEventListener('message', e => {
  if (e.source === parent && e.data?.phonebox === 'data' && e.data.kind === 'push') messages.push(e.data);
});
</script>`;

test('Custom HTML receives one changed or removed item and keeps the complete push map', async ({ page }) => {
  await page.addInitScript((html) => {
    if (window !== top) return;
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { idleReturnSec: 0 },
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 'h', type: 'html', x: 0, y: 0, w: 6, h: 4, options: { html } }] }],
    }));
  }, HTML);
  await page.goto('/panel/');
  const frame = await (await page.locator('iframe.html-frame').elementHandle()).contentFrame();
  await expect.poll(() => frame.evaluate(() => phonebox.data.push?.temperature?.data)).toBe(21.5);
  const push = (key, data) => page.evaluate(async ({ key, data }) => {
    await fetch('/api/push/' + encodeURIComponent(key), data === null ? { method: 'DELETE' } : { method: 'POST', body: JSON.stringify(data) });
  }, { key, data });
  await push('large', 'x'.repeat(40000));
  await expect.poll(() => frame.evaluate(() => phonebox.data.push.large?.data.length)).toBe(40000);
  await frame.evaluate(() => { messages.length = 0; maps.length = 0; });

  await frame.evaluate(() => { phonebox.data.push.large.data = 'edited'; delete phonebox.data.push.temperature; });
  await push('fps', 61);
  await expect.poll(() => frame.evaluate(() => phonebox.data.push.fps?.data)).toBe(61);
  expect(await frame.evaluate(() => ({
    message: messages.at(-1), large: maps.at(-1).large.data.length,
  }))).toMatchObject({ message: { delta: { key: 'fps', item: { data: 61 } } }, large: 40000 });
  expect(await frame.evaluate(() => Object.prototype.hasOwnProperty.call(messages.at(-1), 'value'))).toBe(false);
  expect(await frame.evaluate(() => phonebox.data.push.temperature.data)).toBe(21.5);

  await push('__proto__', 42);
  await expect.poll(() => frame.evaluate(() => phonebox.data.push['__proto__']?.data)).toBe(42);
  expect(await frame.evaluate(() => Object.getPrototypeOf(phonebox.data.push) === Object.prototype)).toBe(true);
  await push('__proto__', null);
  await expect.poll(() => frame.evaluate(() => Object.prototype.hasOwnProperty.call(phonebox.data.push, '__proto__'))).toBe(false);
  expect(await frame.evaluate(() => messages.at(-1))).toMatchObject({ delta: { key: '__proto__', item: null } });
  expect(await frame.evaluate(() => maps.at(-1).fps.data)).toBe(61);
  expect(await frame.evaluate(() => maps[0].fps.data)).toBe(61);
});


test('Custom HTML gets push snapshots while an image is still loading', async ({ page }) => {
  let startImage, finishImage;
  const started = new Promise(resolve => { startImage = resolve; });
  const finish = new Promise(resolve => { finishImage = resolve; });
  await page.route('**/pending-push-image.png', async route => {
    startImage(); await finish; await route.fulfill({ status: 404, body: '' });
  });
  await page.addInitScript(html => {
    if (window !== top) return;
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { idleReturnSec: 0 },
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 'h', type: 'html', x: 0, y: 0, w: 6, h: 4, options: { html } }] }],
    }));
  }, HTML + '<img src="/pending-push-image.png">');
  try {
    await page.goto('/panel/', { waitUntil: 'domcontentloaded' });
    await started;
    const frame = await (await page.locator('iframe.html-frame').elementHandle()).contentFrame();
    await page.evaluate(() => fetch('/api/push/fps', { method: 'POST', body: '42' }));
    await expect.poll(() => frame.evaluate(() => phonebox.data.push?.fps?.data)).toBe(42);
    expect(await frame.evaluate(() => ({ loading: document.readyState !== 'complete', snapshot: !!messages.at(-1).value })))
      .toEqual({ loading: true, snapshot: true });
    finishImage();
    await expect.poll(() => frame.evaluate(() => document.readyState)).toBe('complete');
    await expect.poll(() => frame.evaluate(() => !!messages.at(-1).value)).toBe(true);
    await page.evaluate(() => fetch('/api/push/fps', { method: 'POST', body: '43' }));
    await expect.poll(() => frame.evaluate(() => messages.at(-1).delta?.item?.data)).toBe(43);
    // A new document must get a baseline even when its load event is held back.
    let release;
    const pending = new Promise(resolve => { release = resolve; });
    await page.route('**/pending-push-image.png', async route => {
      await pending;
      await route.fulfill({ status: 404, body: '' });
    });
    try {
      await Promise.all([frame.waitForNavigation({ waitUntil: 'domcontentloaded' }), frame.evaluate(() => location.reload())]);
      await page.evaluate(() => fetch('/api/push/fps', { method: 'POST', body: '44' }));
      await expect.poll(() => frame.evaluate(() => phonebox.data.push?.fps?.data)).toBe(44);
      expect(await frame.evaluate(() => document.readyState !== 'complete' && maps.every(m => m.temperature?.data === 21.5))).toBe(true);
    } finally { release(); }
  } finally { finishImage(); }
});
