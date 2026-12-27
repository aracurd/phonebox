// Apply JSON with an empty token/key marks the saved one as removed, and typing then clearing it keeps it removed
// (just like clicking Remove), for Slack token, Gitea token, and Trello key/token.
const { test, expect } = require('@playwright/test');

const TOKENS = [
  ['slack', 'token', 'tokenSet', 'slackToken', 'renderSlack'],
  ['gitea', 'token', 'tokenSet', 'giteaToken', 'renderGitea'],
  ['trello', 'key', 'keySet', 'trelloKey', 'renderTrello'],
  ['trello', 'token', 'tokenSet', 'trelloToken', 'renderTrello'],
];

for (const [section, field, flag, inputId, render] of TOKENS) {
  test(`Settings: an empty ${section} ${field} from Apply JSON stays removed when one is typed and cleared`,
    async ({ page }) => {
      await page.goto('/settings/');
      await page.waitForFunction(
        (fn) => typeof cfg === 'object' && cfg && typeof window[fn] === 'function',
        render
      );
      await page.evaluate(([s, f, fl]) => {
        const c = JSON.parse(JSON.stringify(cfg));
        c[s] = { ...(c[s] || {}), [fl]: true, [f]: '' };
        document.getElementById('json').value = JSON.stringify(c);
        document.getElementById('applyJson').click();
      }, [section, field, flag]);
      await expect(page.locator('#jsonErr')).toHaveText('');
      const input = page.locator('#' + inputId);
      await input.evaluate((el) => { el.value = 'typed-token'; el.dispatchEvent(new Event('input')); });
      await input.evaluate((el) => { el.value = ''; el.dispatchEvent(new Event('input')); });
      expect(await page.evaluate(([s, f]) => cfg[s][f], [section, field]), 'EXPECTED: it stays removed').toBe('');
      expect(await page.evaluate((s) => JSON.stringify(cfg[s]), section)).not.toContain('removing');
    }
  );
}
