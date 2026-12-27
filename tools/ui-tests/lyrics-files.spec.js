// Synced lyrics from the user's own .lrc files (#669): with a folder set the widget asks even with its LRCLIB lookup off,
// and doesn't credit LRCLIB for them. In Settings the folder says how many files it has, or that it can't be used.
const { test, expect } = require('@playwright/test');

async function show(page, folder, options) {
  await page.goto('/panel/style.css');
  await page.evaluate(([folder, options]) => localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' }, lyrics: { folder },
    pages: [{ id: 'p', title: 'P', enabled: true, widgets: [{ id: 'l', type: 'lyrics', x: 0, y: 0, w: 6, h: 6, options }] }] })), [folder, options]);
  await page.goto('/panel/');
}

test('with a lyrics folder the words show without the lookup, and without the credit', async ({ page }) => {
  await show(page, 'C:\\Music', {});
  await expect(page.locator('.w-lyrics .ly-line').first()).toBeVisible();
  await expect(page.locator('.w-lyrics .ly-credit')).toBeHidden();
});

test('a song from the folder is not credited to LRCLIB either while the lookup is on', async ({ page }) => {
  await show(page, 'C:\\Music', { lookup: true });
  await expect(page.locator('.w-lyrics .ly-line').first()).toBeVisible();
  await expect(page.locator('.w-lyrics .ly-credit')).toBeHidden();
});

test('a folder chosen while a song plays brings its words at once', async ({ page }) => {
  await show(page, '', {});
  await expect(page.locator('.w-lyrics .ly-note')).toContainText('Look up lyrics on LRCLIB');
  await page.evaluate(async () => {
    const c = JSON.parse(localStorage.getItem('pb-demo-config'));
    localStorage.setItem('pb-demo-config', JSON.stringify({ ...c, lyrics: { folder: 'C:\\Music' } }));
    await (await import('/panel/main.js')).loadConfig();
  });
  await expect(page.locator('.w-lyrics .ly-line').first()).toBeVisible();
});

test('without a folder nothing changes: off without the lookup, credited with it', async ({ page }) => {
  await show(page, '', {});
  await expect(page.locator('.w-lyrics .ly-note')).toContainText('Look up lyrics on LRCLIB');
  await show(page, '', { lookup: true });
  await expect(page.locator('.w-lyrics .ly-line').first()).toBeVisible();
  await expect(page.locator('.w-lyrics .ly-credit')).toBeVisible();
});

test('the folder in Settings is checked while it is typed', async ({ page }) => {
  await page.goto('/settings/#s/data/mediaArtwork');
  const field = page.locator('#lyricsFolder'), line = page.locator('#lyricsFiles');
  await expect(line).toBeHidden();
  await field.fill('C:\\Music');
  await expect(line).toHaveText('128 lyric files found');
  await field.fill('Music');
  await expect(line).toContainText("can't be used");
  await field.fill('');
  await expect(line).toBeHidden();
  await field.fill('C:\\Music');
  expect(await page.evaluate(() => cfg.lyrics.folder)).toBe('C:\\Music');
});

// an LRCLIB-compatible server of the user's own (#2111)
test('words from the own server are not credited to LRCLIB', async ({ page }) => {
  await show(page, '', { lookup: true });
  await page.evaluate(() => {
    const c = JSON.parse(localStorage.getItem('pb-demo-config'));
    localStorage.setItem('pb-demo-config', JSON.stringify({ ...c, lyrics: { folder: '', server: 'https://lyrics.example.com' } }));
  });
  await page.reload();
  await expect(page.locator('.w-lyrics .ly-line').first()).toBeVisible();
  await expect(page.locator('.w-lyrics .ly-credit')).toBeHidden();
});

test('Settings says when the server address cannot be used', async ({ page }) => {
  await page.goto('/settings/#s/data/mediaArtwork');
  const field = page.locator('#lyricsServer'), bad = page.locator('#lyricsServerBad');
  await expect(bad).toBeHidden();
  for (const [address, usable] of [['https://lyrics.example.com/lrc/', true], ['http://lyrics.example.com', false], ['https://me:pw@lyrics.example.com', false],
    ['https://lyrics.example.com/?a=1', false], ['lyrics.example.com', false], ['', true]]) {
    await field.fill(address);
    await expect(bad)[usable ? 'toBeHidden' : 'toBeVisible']();
  }
  await field.fill('https://lyrics.example.com');
  expect(await page.evaluate(() => cfg.lyrics.server)).toBe('https://lyrics.example.com');
});
