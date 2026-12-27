// Apply JSON with an empty key marks the saved key as removed, and typing then clearing a key keeps it removed
// (just like clicking Remove), for Kimi, StepFun, NaN Builders, OpenCode Go, Z.ai, Ollama, and MiniMax.
const { test, expect } = require('@playwright/test');

const PROVIDERS = [
  ['ollama', 'ollamaKey', 'renderOllamaKey'],
  ['zai', 'zaiKey', 'renderZaiKey'],
  ['minimax', 'minimaxKey', 'renderMinimaxKey'],
  ['opencodeGo', 'opencodeGoKey', 'renderOpenCodeGoKey'],
  ['kimi', 'kimiKey', 'renderKimiKey'],
  ['stepfun', 'stepfunKey', 'renderStepFunKey'],
  ['nan', 'nanKey', 'renderNanKey'],
];

for (const [section, field, render] of PROVIDERS) {
  test(`Settings: an empty ${section} key from Apply JSON stays removed when a key is typed and cleared`,
    async ({ page }) => {
      await page.goto('/settings/');
      await page.waitForFunction(
        (fn) => typeof cfg === 'object' && cfg && typeof window[fn] === 'function',
        render
      );
      await page.evaluate((s) => {
        const c = JSON.parse(JSON.stringify(cfg));
        c[s] = { ...(c[s] || {}), apiKeySet: true, apiKey: '' };
        document.getElementById('json').value = JSON.stringify(c);
        document.getElementById('applyJson').click();
      }, section);
      await expect(page.locator('#jsonErr')).toHaveText('');
      const key = page.locator('#' + field);
      await key.evaluate((el) => { el.value = 'typed-key'; el.dispatchEvent(new Event('input')); });
      await key.evaluate((el) => { el.value = ''; el.dispatchEvent(new Event('input')); });
      expect(await page.evaluate((s) => cfg[s].apiKey, section), 'EXPECTED: the key stays removed').toBe('');
      expect(await page.evaluate((s) => JSON.stringify(cfg[s]), section)).not.toContain('removing');
    }
  );
}
