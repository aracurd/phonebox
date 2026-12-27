// The card about config.json on the settings page (ConfigLoad, ConfigStore): the values of the wrong type the agent left
// out, by path and line, and the earlier file it keeps as config.json.unreadable. The agent answers /api/settings/file
// only to this page on the computer; the demo has no agent, so the answer is made up here (window.__demoSettingsFile).
const { test, expect } = require('@playwright/test');

const ignored = {
  ignored: [
    { path: 'display.rotationSec', line: 12, expected: 'number', entry: null },
    { path: 'rules[2].enabled', line: 40, expected: 'value', entry: 'rules[2]' },
  ],
  kept: null,
};

// one init script: the first answer, or the one answerNext left for the reload
async function open(page, answer) {
  await page.addInitScript((first) => {
    const next = sessionStorage.getItem('pb-test-settings-file');
    window.__demoSettingsFile = next ? JSON.parse(next) : first;
  }, answer);
  await page.goto('/settings/#general');
}

async function answerNext(page, answer) {
  await page.evaluate((a) => sessionStorage.setItem('pb-test-settings-file', JSON.stringify(a)), answer);
  await page.reload();
}

test('the card lists what was left out, by path and line, and what the next save keeps', async ({ page }) => {
  await open(page, ignored);
  const card = page.locator('#settingsFileBanner');
  await expect(card).toBeVisible();
  await expect(card).toContainText('display.rotationSec');
  await expect(card).toContainText('line 12');
  await expect(card).toContainText('needs a number');
  await expect(card).toContainText('rules[2].enabled');
  await expect(card).toContainText('(the whole entry rules[2] is left out)');
  await expect(card).toContainText('config.json.unreadable');
  // it stays on every section
  await page.goto('/settings/#pages');
  await expect(card).toBeVisible();
});

test('the card names an earlier file that is kept, and follows the language', async ({ page }) => {
  await open(page, { ignored: [], kept: 'config.json.unreadable' });
  const card = page.locator('#settingsFileBanner');
  await expect(card).toContainText('An earlier settings file that could not be read in full is kept as config.json.unreadable');
  await page.locator('#langSel').selectOption('tr');
  await expect(card).toContainText('Tamamı okunamayan önceki bir ayar dosyası');
});

test('with nothing to say, or an answer of the wrong shape, there is no card', async ({ page }) => {
  await open(page, { ignored: [], kept: null });
  await expect(page.locator('#settingsFileBanner')).toBeHidden();
  await answerNext(page, { ignored: 'x', kept: 7 });
  await expect(page.locator('#settingsFileBanner')).toBeHidden();
});

test('a file that could not be read is named by its setting and line, never its value', async ({ page }) => {
  await open(page, { unreadable: { setting: 'lan', line: 7 }, ignored: [], kept: null });
  const card = page.locator('#settingsFileBanner');
  await expect(card).toContainText('config.json could not be read because of lan (line 7)');
  await expect(card).toContainText('saving here first keeps the file as config.json.unreadable');
  await answerNext(page, { unreadable: { setting: null, line: 3 }, ignored: [], kept: null });
  await expect(card).toContainText('config.json is not valid JSON (line 3)');
});

test('a switch with a value that is not true or false says which side it took', async ({ page }) => {
  await open(page, { ignored: [{ path: 'claude.phoneApprovals', line: 9, expected: 'bool-off', entry: null }], kept: null });
  await expect(page.locator('#settingsFileBanner')).toContainText('needs true or false, so it is off');
});

test('while an earlier copy is kept, both error states say the next save replaces it', async ({ page }) => {
  await open(page, { ...ignored, kept: 'config.json.unreadable' });
  const card = page.locator('#settingsFileBanner');
  await expect(card).toContainText('were left out or replaced by a safe value');
  await expect(card).toContainText('config.json.unreadable already holds an earlier settings file; the next save replaces it.');
  await answerNext(page, { unreadable: { setting: 'lan', line: 7 }, ignored: [], kept: 'config.json.unreadable' });
  await expect(card).toContainText('config.json could not be read because of lan (line 7)');
  await expect(card).toContainText('the next save replaces it.');
});
