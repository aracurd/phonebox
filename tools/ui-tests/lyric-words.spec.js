// The Synced lyrics widget's word helpers: how a line is cut into the words that light one by one, in every script, and how long
// each is sung. Pure functions, read from the module in the web demo.
const { test, expect } = require('@playwright/test');

async function helpers(page, fn, arg) {
  await page.goto('/panel/');
  return page.evaluate(async ({ src, arg }) => {
    const m = await import('./widgets/lyrics.js');
    return new Function('m', 'arg', `return (${src})(m, arg);`)(m, arg);
  }, { src: fn.toString(), arg });
}

test('a line with spaces is cut at the spaces, a script without them into letters or syllables that are never torn apart', async ({ page }) => {
  const out = await helpers(page, (m) => {
    const sw = (t) => m.splitWords(t).map((w) => w.text + (w.glue ? '~' : ''));
    return {
      en: sw('Hello world, tonight'),
      hi: sw('तेरे बिना जिया जाए ना'), // Devanagari has spaces: a conjunct such as क्ष stays whole
      ja: sw('君の名前を呼ぶ'),
      zh: sw('我爱你，中国。'), // the comma and the full stop go with the letter before them
      mixed: sw('Hello世界, ok'),
      emoji: sw('😀 hi 👨‍👩‍👧'), // a family is one picture, not three
      clusters: [m.clusters('क्षमा').length, m.clusters('เรา').length, m.clusters('e\u0301a').length, m.clusters('👨‍👩‍👧').length],
    };
  });
  expect(out.en).toEqual(['Hello', 'world,', 'tonight']);
  expect(out.hi).toEqual(['तेरे', 'बिना', 'जिया', 'जाए', 'ना']);
  expect(out.ja).toEqual(['君~', 'の~', '名~', '前~', 'を~', '呼~', 'ぶ']); // ~ marks "no space after this one"
  expect(out.zh).toEqual(['我~', '爱~', '你，~', '中~', '国。']);
  expect(out.mixed).toEqual(['Hello~', '世~', '界,', 'ok']);
  expect(out.emoji).toEqual(['😀', 'hi', '👨‍👩‍👧']);
  expect(out.clusters).toEqual([2, 2, 2, 1]);
});

test('Thai, Lao, Khmer and Myanmar lines are cut in pieces that join back into the line and never start with a mark', async ({ page }) => {
  const out = await helpers(page, (m) => {
    const lines = ['ฉันรักเธอมากเลยนะ ที่รัก', 'မင်္ဂလာပါ ကျေးဇူးတင်ပါတယ်', 'សួស្តីពិភពលោក', 'ສະບາຍດີທຸກຄົນ'];
    return lines.map((l) => {
      const ws = m.splitWords(l);
      const rebuilt = ws.map((w, i) => w.text + (i < ws.length - 1 && !w.glue ? ' ' : '')).join('');
      return { same: rebuilt === l, marks: ws.filter((w) => /^\p{M}/u.test(w.text)).length, n: ws.length };
    });
  });
  for (const r of out) { expect(r.same).toBe(true); expect(r.marks).toBe(0); expect(r.n).toBeGreaterThanOrEqual(1); }
});

test('a line says whether it reads from the right and whether its script needs gentler type', async ({ page }) => {
  const out = await helpers(page, (m) => ['أحبك كثيرا', 'אני אוהב', 'hello', 'ฉันรัก', 'तेरे बिना', '사랑해'].map((t) => m.scriptOf(t)));
  expect(out).toEqual([
    { rtl: true, complex: true }, { rtl: true, complex: true }, { rtl: false, complex: false },
    { rtl: false, complex: true }, { rtl: false, complex: true }, { rtl: false, complex: false },
  ]);
});

test('the words of a line light one after the other, a longer word taking longer, and a line is sung inside its gap', async ({ page }) => {
  const out = await helpers(page, (m) => ({
    at: m.lineWords('one two three four').map((w) => w.at),
    none: m.lineWords('   '),
    open: m.lineSpanMs([{ ms: 0, text: 'hello there my friend' }, { ms: 20000, text: 'x' }], 0),
    tight: m.lineSpanMs([{ ms: 0, text: 'hello there my friend' }, { ms: 1000, text: 'x' }], 0),
    last: m.lineSpanMs([{ ms: 0, text: 'hello' }], 0),
    long: m.lineSpanMs([{ ms: 0, text: 'la '.repeat(200) }, { ms: 60000, text: 'x' }], 0),
  }));
  expect(out.at[0]).toBe(0);
  for (let i = 1; i < out.at.length; i++) expect(out.at[i]).toBeGreaterThan(out.at[i - 1]);
  expect(out.at[out.at.length - 1]).toBeLessThan(1);
  expect(out.at[3] - out.at[2]).toBeGreaterThan(out.at[2] - out.at[1]); // "three" is sung longer than "two"
  expect(out.none).toEqual([]);
  expect(out.open).toBeGreaterThan(1500); // a guess from the letters: well over a second for four words
  expect(out.tight).toBeLessThanOrEqual(900); // never past 90% of the gap to the next line
  expect(out.last).toBeGreaterThan(500);
  expect(out.long).toBeLessThanOrEqual(7000); // a very long line is not stretched over the whole break
});
