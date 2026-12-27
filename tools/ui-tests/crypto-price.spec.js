const { test, expect } = require('@playwright/test');

// Coins worth less than a millionth (BitTorrent) are read like the others, not as "3.944e-7".
test('crypto writes out the price of a coin worth less than a millionth', async ({ page }) => {
  await page.addInitScript(() => {
    const config = JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [],
      pages: [{ id: 'crypto-test', title: 'Crypto', widgets: [
        { id: 'prices', type: 'crypto', x: 0, y: 0, w: 12, h: 6, options: { coins: ['shiba-inu', 'bittorrent', 'rounds-up'] } },
      ] }] });
    localStorage.setItem('cfg', config);
    localStorage.setItem('pb-demo-config', config);
  });
  await page.route('https://api.coingecko.com/**', (route) => route.fulfill({
    json: [['shiba-inu', 'shib', 0.00000316], ['bittorrent', 'btt', 3.9438e-7], ['rounds-up', 'up', 9.9996e-8]].map(([id, symbol, price]) => (
      { id, symbol, current_price: price, price_change_percentage_24h: 1.5, sparkline_in_7d: { price: [1, 2, 3] } })),
    headers: { 'Access-Control-Allow-Origin': '*' },
  }));
  await page.goto('/panel/');
  await expect(page.locator('[data-id="crypto-test"] .fx-v')).toHaveText(['0.000003160', '0.0000003944', '0.0000001000']);
});
