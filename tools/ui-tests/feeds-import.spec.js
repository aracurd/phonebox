const { test, expect } = require('@playwright/test');

async function openSettings(page) {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ display: { language: 'en', theme: 'default' }, pages: [], feeds: [] }));
  });
  await page.goto('/settings/#general');
}

test('parseFeedsInput keeps comma URLs, pipe-titled CSV/TSV rows, case-insensitive schemes, and safe OPML', async ({ page }) => {
  await openSettings(page);

  const parsed = await page.evaluate(() => ({
    bareComma1: parseFeedsInput('https://example.com/feed?tags=tech,ai'),
    bareComma2: parseFeedsInput('https://example.com/feed?tags=tech,ai,ml'),
    barePathComma: parseFeedsInput('https://example.com/2026,12/feed.xml'),
    csvPipeTitle: parseFeedsInput('Tech | Daily,https://example.com/rss'),
    csvPipeCatTitle: parseFeedsInput('News,Tech | Daily,https://example.com/rss'),
    tsvPipeTitle: parseFeedsInput('News\tTech | Daily\thttps://example.com/rss'),
    csvCommaUrl: parseFeedsInput('News,Tech,https://example.com/feed?tags=a,b'),
    csvUrlName: parseFeedsInput('https://example.com/rss,MyFeed'),
    csvUrlSpacedName: parseFeedsInput('https://example.com/rss, My Feed'),
    csvQueryUrlQuotedName: parseFeedsInput('https://example.com/rss?format=xml,"MyFeed"'),
    csvQuotedTitle: parseFeedsInput('"Tech, Inc.",https://example.com/rss'),
    csvSpacedQuotedTitle: parseFeedsInput('Tech, "News, Daily", https://example.com/rss'),
    csvUrlSpacedQuotedTitle: parseFeedsInput('https://example.com/rss, "News, Daily"'),
    csvEmptyLeadingCatQuotedTitle: parseFeedsInput(',"News, Daily",https://example.com/rss', 'Fallback'),
    csvEscapedQuotes: parseFeedsInput('Tech, "The ""Daily"", News", https://example.com/rss'),
    csvUnclosedQuote: parseFeedsInput('Tech, "News, https://example.com/rss'),
    csvUnclosedLastQuote: parseFeedsInput('Tech,"News, Daily","https://example.com/rss'),
    csvQuotedPipeUrl: parseFeedsInput('"Tech | https://example.net/notes",https://example.com/rss'),
    pipeInchMark: parseFeedsInput('6" Display News | https://example.com/rss'),
    pipeStandard: parseFeedsInput('Tech | Ars Technica | https://feeds.arstechnica.com/arstechnica/index'),
    schemes: parseFeedsInput('HTTPS://example.com/upper.xml\nfeed://example.com/feed.xml'),
    opml: parseFeedsInput(
      '<OPML version="2.0"><BODY>'
      + '<Outline text="Tech">'
      + '<Outline title="Good Feed" xmlURL="HTTPS://example.com/good.xml" />'
      + '<Outline title="Feed Scheme" xmlurl="feed://example.com/atom.xml" />'
      + '<Outline title="Bad Script" xmlUrl="javascript:alert(1)" />'
      + '<Outline title="Bad FTP" xmlUrl="ftp://example.com/feed.xml" />'
      + '</Outline></BODY></OPML>',
      'Fallback'
    ),
    opmlAllInvalid: parseFeedsInput(
      '<opml><body><outline xmlUrl="ftp://example.com/feed" title="News,Daily,https://example.com/rss"/></body></opml>'
    ),
  }));

  expect(parsed.bareComma1).toEqual([{ name: '', url: 'https://example.com/feed?tags=tech,ai', category: '' }]);
  expect(parsed.bareComma2).toEqual([{ name: '', url: 'https://example.com/feed?tags=tech,ai,ml', category: '' }]);
  expect(parsed.barePathComma).toEqual([{ name: '', url: 'https://example.com/2026,12/feed.xml', category: '' }]);
  expect(parsed.csvPipeTitle).toEqual([{ name: 'Tech | Daily', url: 'https://example.com/rss', category: '' }]);
  expect(parsed.csvPipeCatTitle).toEqual([{ name: 'Tech | Daily', url: 'https://example.com/rss', category: 'News' }]);
  expect(parsed.tsvPipeTitle).toEqual([{ name: 'Tech | Daily', url: 'https://example.com/rss', category: 'News' }]);
  expect(parsed.csvCommaUrl).toEqual([{ name: 'Tech', url: 'https://example.com/feed?tags=a,b', category: 'News' }]);
  expect(parsed.csvUrlName).toEqual([{ name: 'MyFeed', url: 'https://example.com/rss', category: '' }]);
  expect(parsed.csvUrlSpacedName).toEqual([{ name: 'My Feed', url: 'https://example.com/rss', category: '' }]);
  expect(parsed.csvQueryUrlQuotedName).toEqual([{ name: 'MyFeed', url: 'https://example.com/rss?format=xml', category: '' }]);
  expect(parsed.csvQuotedTitle).toEqual([{ name: 'Tech, Inc.', url: 'https://example.com/rss', category: '' }]);
  expect(parsed.csvSpacedQuotedTitle).toEqual([{ name: 'News, Daily', url: 'https://example.com/rss', category: 'Tech' }]);
  expect(parsed.csvUrlSpacedQuotedTitle).toEqual([{ name: 'News, Daily', url: 'https://example.com/rss', category: '' }]);
  expect(parsed.csvEmptyLeadingCatQuotedTitle).toEqual([{ name: 'News, Daily', url: 'https://example.com/rss', category: 'Fallback' }]);
  expect(parsed.csvEscapedQuotes).toEqual([{ name: 'The "Daily", News', url: 'https://example.com/rss', category: 'Tech' }]);
  expect(parsed.csvUnclosedQuote).toEqual([{ name: 'News', url: 'https://example.com/rss', category: 'Tech' }]);
  expect(parsed.csvUnclosedLastQuote).toEqual([{ name: 'News, Daily', url: 'https://example.com/rss', category: 'Tech' }]);
  expect(parsed.csvQuotedPipeUrl).toEqual([{ name: 'Tech | https://example.net/notes', url: 'https://example.com/rss', category: '' }]);
  expect(parsed.pipeInchMark).toEqual([{ name: '6" Display News', url: 'https://example.com/rss', category: '' }]);
  expect(parsed.pipeStandard).toEqual([{ name: 'Ars Technica', url: 'https://feeds.arstechnica.com/arstechnica/index', category: 'Tech' }]);
  expect(parsed.schemes).toEqual([
    { name: '', url: 'HTTPS://example.com/upper.xml', category: '' },
    { name: '', url: 'feed://example.com/feed.xml', category: '' },
  ]);
  expect(parsed.opml).toEqual([
    { name: 'Good Feed', url: 'HTTPS://example.com/good.xml', category: 'Tech' },
    { name: 'Feed Scheme', url: 'feed://example.com/atom.xml', category: 'Tech' },
  ]);
  expect(parsed.opmlAllInvalid).toEqual([]);
});

test('importing bulk feeds through the modal preserves comma URLs and pipe titles', async ({ page }) => {
  await openSettings(page);
  await page.locator('#feedImport').click();
  await page.locator('#modalBody textarea').fill([
    'https://example.com/feed?tags=tech,ai',
    'Tech | Daily,https://example.com/rss',
    'feed://example.com/atom.xml',
  ].join('\n'));
  await page.locator('#feedImportDo').click();
  expect(await page.evaluate(() => cfg.feeds)).toEqual([
    { name: '', url: 'https://example.com/feed?tags=tech,ai', category: '' },
    { name: 'Tech | Daily', url: 'https://example.com/rss', category: '' },
    { name: '', url: 'feed://example.com/atom.xml', category: '' },
  ]);
});

test('a feed moves up and down the list, and the buttons at the ends are off (#1967)', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ display: { language: 'en', theme: 'default' }, pages: [], feeds: [
      { name: 'A', url: 'https://a.example/rss', category: 'News' },
      { name: 'B', url: 'https://b.example/rss', category: 'Tech' },
      { name: 'C', url: 'https://c.example/rss', category: 'News' },
    ] }));
  });
  await page.goto('/settings/#general');
  const rows = page.locator('#feedList .feed-row');
  const names = () => rows.evaluateAll((rs) => rs.map((r) => r.querySelectorAll('input')[1].value));
  await expect(rows).toHaveCount(3);
  await expect(rows.nth(0).getByRole('button', { name: 'Move up' })).toBeDisabled();
  await expect(rows.nth(2).getByRole('button', { name: 'Move down' })).toBeDisabled();

  await rows.nth(2).getByRole('button', { name: 'Move up' }).click();
  expect(await names()).toEqual(['A', 'C', 'B']);
  // the keyboard stays on the button that moved
  await expect(rows.nth(1).getByRole('button', { name: 'Move up' })).toBeFocused();
  await rows.nth(0).getByRole('button', { name: 'Move down' }).click();
  expect(await names()).toEqual(['C', 'A', 'B']);
  expect(await page.evaluate(() => cfg.feeds.map((f) => f.name))).toEqual(['C', 'A', 'B']);
});

test('a feed moved to either end keeps the keyboard on its row, and Add is off at 30 feeds', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    const feeds = Array.from({ length: 30 }, (_, i) => ({ name: 'F' + i, url: `https://f${i}.example/rss`, category: '' }));
    localStorage.setItem('pb-demo-config', JSON.stringify({ display: { language: 'en', theme: 'default' }, pages: [], feeds }));
  });
  await page.goto('/settings/#general');
  const rows = page.locator('#feedList .feed-row');
  await expect(rows).toHaveCount(30);
  await expect(page.locator('#feedAdd')).toBeDisabled();
  await rows.nth(1).getByRole('button', { name: 'Move up' }).click();
  await expect(rows.nth(0).getByRole('button', { name: 'Move down' })).toBeFocused();
  await rows.nth(28).getByRole('button', { name: 'Move down' }).click();
  await expect(rows.nth(29).getByRole('button', { name: 'Move up' })).toBeFocused();
  await rows.nth(0).getByRole('button', { name: 'Remove' }).click();
  await expect(page.locator('#feedAdd')).toBeEnabled();
});
