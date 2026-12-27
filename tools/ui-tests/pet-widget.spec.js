const { test, expect } = require('@playwright/test');

// The Pet widget on the panel (web demo): it draws at any size, takes its colours from its options, reacts to a tap,
// animates only while it is on screen, and keeps still when the system asks for reduced motion.
const QUIET = { reactAi: false, reactPc: false, reactCi: false, reactMusic: false, reactQuota: false };

async function layout(page, pages) {
  await page.goto('/panel/');
  await page.evaluate((pages) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], pages }));
  }, pages);
  await page.reload();
}
const pet = (id, options = {}, size = { x: 0, y: 0, w: 6, h: 6 }) => ({ id, type: 'pet', ...size, options });

test('draws small and large without errors, in the colours of its options', async ({ page }) => {
  const errors = [];
  page.on('pageerror', (e) => errors.push(String(e)));
  page.on('console', (m) => {
    if (m.type() !== 'error') return;
    // The panel's default demo also asks the public weather API; a shared CI runner can get a 429 there.
    // That is outside this pet-widget test, so do not fail this test on that one external response.
    const externalRateLimit = /429 \(Too Many Requests\)/.test(m.text()) && m.location().url.includes('api.open-meteo.com');
    if (!externalRateLimit) errors.push(m.text());
  });
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [
    pet('big', { ...QUIET, color: '#ff8800', eyeColor: '#2233ff', mouthColor: '#aa0011' }),
    pet('small', QUIET, { x: 6, y: 0, w: 2, h: 2 }),
  ] }]);
  const pets = page.locator('.w-pet');
  await expect(pets).toHaveCount(2);
  for (const i of [0, 1]) {
    const box = await pets.nth(i).locator('svg').boundingBox();
    expect(box.width).toBeGreaterThan(20);
    expect(box.height).toBeGreaterThan(20);
  }
  const big = pets.nth(0);
  await expect(big.locator('stop').nth(1)).toHaveAttribute('stop-color', '#ff8800');
  await expect(big.locator('.pt-pupil').first()).toHaveAttribute('fill', '#2233ff');
  await expect(big.locator('.pt-brow').first()).toHaveAttribute('stroke', '#2233ff');
  await expect(big.locator('.pt-mouth')).toHaveAttribute('stroke', '#aa0011');
  // the mouth has its own colour: without it, it stays dark whatever the eyes are
  await expect(pets.nth(1).locator('.pt-mouth')).toHaveAttribute('stroke', '#111111');
  // two pets on one page do not share a gradient
  const ids = await pets.locator('radialGradient').evaluateAll((g) => g.map((x) => x.id));
  expect(new Set(ids).size).toBe(2);
  // a bad colour falls back to the default instead of breaking the drawing
  await expect(pets.nth(1).locator('stop').nth(1)).toHaveAttribute('stop-color', '#4ade80');
  await expect(big).toHaveAttribute('data-running', '1');
  expect(errors).toEqual([]);
});

test('a tap changes its face, then it goes back to its own mood', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', QUIET)] }]);
  const w = page.locator('.w-pet');
  await expect(w).toHaveAttribute('data-reason', 'free');
  await w.locator('svg').click();
  await expect(w).toHaveAttribute('data-reason', 'touch');
  expect(['happy', 'love', 'surprised']).toContain(await w.getAttribute('data-mood'));
  await expect(w).toHaveAttribute('data-reason', 'free', { timeout: 4000 });
});

test('reacts to the demo computer: a waiting AI session wins over everything else it sees', async ({ page }) => {
  // the demo has a Claude Code session waiting for a file edit to be approved, other sessions working, and music
  // playing; with every reaction on, the waiting session is what shows
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', {}), pet('b', { reactAi: false }, { x: 6, y: 0, w: 6, h: 6 })] }]);
  const [all, noAi] = [page.locator('.w-pet').nth(0), page.locator('.w-pet').nth(1)];
  await expect(all).toHaveAttribute('data-reason', 'ai-waiting', { timeout: 8000 });
  await expect(all).toHaveAttribute('data-mood', 'surprised');
  // with the AI reactions off, the same computer shows the next thing down the list
  await expect(noAi).not.toHaveAttribute('data-reason', /^ai-/, { timeout: 8000 });
  await expect(noAi).not.toHaveAttribute('data-reason', 'free');
});

test('animates only on the page on screen', async ({ page }) => {
  await layout(page, [
    { id: 'one', title: 'One', enabled: true, widgets: [pet('a', QUIET)] },
    { id: 'two', title: 'Two', enabled: true, widgets: [pet('b', QUIET)] },
  ]);
  const [a, b] = [page.locator('.w-pet').nth(0), page.locator('.w-pet').nth(1)];
  await expect(a).toHaveAttribute('data-running', '1');
  await expect(b).not.toHaveAttribute('data-running', '1');
  const shape = () => b.locator('.pt-blob').getAttribute('d');
  const before = await shape();
  await page.waitForTimeout(300);
  expect(await shape()).toBe(before);
  await page.evaluate(async () => (await import('/panel/main.js')).goPage(1, true));
  await expect(b).toHaveAttribute('data-running', '1', { timeout: 3000 });
  await expect(a).toHaveAttribute('data-running', '0', { timeout: 3000 });
  await expect.poll(shape).not.toBe(before);
});

test('keeps still with reduced motion, but still changes its face', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', QUIET)] }]);
  const w = page.locator('.w-pet');
  await expect(w).toHaveAttribute('data-still', '1');
  await expect(w).toHaveAttribute('data-running', 'still');
  const shape = () => w.locator('.pt-blob').getAttribute('d');
  const before = await shape();
  await page.waitForTimeout(400);
  expect(await shape()).toBe(before);
  const mouth = await w.locator('.pt-mouth').getAttribute('d');
  await w.locator('svg').click();
  await expect(w).toHaveAttribute('data-reason', 'touch');
  expect(await w.locator('.pt-mouth').getAttribute('d')).not.toBe(mouth);
});

test('with something playing it puts on headphones and listens, and takes them off when it stops', async ({ page }) => {
  // the demo's player is playing; only the audio reaction is on
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', { ...QUIET, reactMusic: true })] }]);
  const w = page.locator('.w-pet');
  await expect(w).toHaveAttribute('data-reason', 'music', { timeout: 8000 });
  await expect(w).toHaveAttribute('data-mood', 'headphones');
  await expect.poll(async () => +(await w.locator('.pt-phones').getAttribute('opacity'))).toBe(1);
  expect(await w.locator('.pt-band').getAttribute('d')).toMatch(/^M[\d.]+,[\d.]+ C/);
  await page.evaluate(() => fetch('/api/media/playpause', { method: 'POST' }));
  await expect(w).not.toHaveAttribute('data-reason', 'music', { timeout: 8000 });
  await expect.poll(async () => +(await w.locator('.pt-phones').getAttribute('opacity'))).toBe(0);
});

test('the pet is a button: Enter or Space on it does what a tap does', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', QUIET)] }]);
  const w = page.locator('.w-pet');
  const svg = w.locator('.pet-svg');
  await expect(svg).toHaveAttribute('role', 'button');
  await expect(svg).toHaveAttribute('aria-label', /.+/);
  await svg.focus();
  await page.keyboard.press('Enter');
  await expect(w).toHaveAttribute('data-reason', 'touch');
  await expect(w).toHaveAttribute('data-reason', 'free', { timeout: 4000 });
  const scroll = await page.evaluate(() => document.scrollingElement.scrollTop);
  await page.keyboard.press(' ');
  await expect(w).toHaveAttribute('data-reason', 'touch');
  expect(await page.evaluate(() => document.scrollingElement.scrollTop)).toBe(scroll);
});

test('an activation with no pointer behind it (a screen reader) is a tap too', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', QUIET)] }]);
  const w = page.locator('.w-pet');
  await w.locator('.pet-svg').evaluate((svg) => svg.dispatchEvent(new MouseEvent('click', { bubbles: true, detail: 0 })));
  await expect(w).toHaveAttribute('data-reason', 'touch');
  await expect(w).toHaveAttribute('data-reason', 'free', { timeout: 4000 });
  await w.locator('.pet-svg').click();
  await expect(w).toHaveAttribute('data-reason', 'touch');
});

test('the screen face fills its box in its own colours', async ({ page }) => {
  const errors = [];
  page.on('pageerror', (e) => errors.push(String(e)));
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [
    pet('a', { ...QUIET, look: 'screen', screenColor: '#112233', faceColor: '#ddeeff' }),
    pet('b', { ...QUIET, look: 'screen', screenColor: 'nope', faceColor: '' }, { x: 6, y: 0, w: 3, h: 3 }),
  ] }]);
  const [a, b] = [page.locator('.w-pet').nth(0), page.locator('.w-pet').nth(1)];
  await expect(a.locator('.pet-screen .ps-bg')).toHaveAttribute('fill', '#112233');
  await expect(a.locator('.ps-eyeball').first()).toHaveAttribute('fill', '#ddeeff');
  await expect(b.locator('.ps-bg')).toHaveAttribute('fill', '#f3e5b1');
  await expect(b.locator('.ps-eyeball').first()).toHaveAttribute('fill', '#2b2a33');
  const [box, svg] = [await a.boundingBox(), await a.locator('.pet-screen').boundingBox()];
  expect(Math.abs(box.width - svg.width)).toBeLessThanOrEqual(2);
  expect(Math.abs(box.height - svg.height)).toBeLessThanOrEqual(2);
  await expect(a.locator('.pt-blob')).toHaveCount(0);
  await expect(a).toHaveAttribute('data-running', '1');
  expect(errors).toEqual([]);
});

test('the screen face pulls a face on a tap, then goes back', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', { ...QUIET, look: 'screen' })] }]);
  const w = page.locator('.w-pet');
  await expect(w).toHaveAttribute('data-reason', 'free');
  await w.locator('.pet-screen').click();
  await expect(w).toHaveAttribute('data-reason', 'touch');
  await expect(w).toHaveAttribute('data-reason', 'free', { timeout: 4000 });
});

test('the screen face keeps still with reduced motion', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', { ...QUIET, look: 'screen' })] }]);
  await expect(page.locator('.w-pet')).toHaveAttribute('data-running', 'still');
});

test('the slime stays the look without the option', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', QUIET)] }]);
  await expect(page.locator('.w-pet .pt-blob')).toHaveCount(1);
  await expect(page.locator('.w-pet .pet-screen')).toHaveCount(0);
});

test('loudness turns the spectrum into how far the mouth opens', async ({ page }) => {
  await page.goto('/panel/');
  const out = await page.evaluate(async () => {
    const { loudness } = await import('/panel/widgets/pet-screen.js');
    const bands = (f) => Array.from({ length: 48 }, (_, i) => f(i));
    return { empty: loudness([]), silent: loudness(bands(() => 0)), full: loudness(bands(() => 100)),
      lows: loudness(bands((i) => (i < 16 ? 60 : 0))), junk: loudness(null) };
  });
  expect(out.empty).toBe(0);
  expect(out.silent).toBe(0);
  expect(out.full).toBe(1);
  expect(out.lows).toBeGreaterThan(0.2);
  expect(out.lows).toBeLessThan(0.8);
  expect(out.junk).toBe(0);
});

// The demo answers the spectrum poll for a screen face with a made-up beat; these tests send the frames themselves (as
// the live stream does) or none, so the poll answers without frames.
async function noPolledFrames(page) {
  await page.evaluate(() => {
    const demo = window.fetch;
    window.fetch = (url, init) => (String(url).includes('/api/spectrum')
      ? Promise.resolve(new Response(JSON.stringify({ shown: true, active: false, b: null }), { headers: { 'Content-Type': 'application/json' } }))
      : demo(url, init));
  });
}

// the mouth's height over a second, while the page sends spectrum frames of this loudness (or none)
async function mouthHeights(page, level) {
  return page.evaluate(async (level) => {
    const mouth = document.querySelector('.w-pet .ps-mouth');
    const heights = [];
    for (let i = 0; i < 20; i++) {
      if (level !== null) window.dispatchEvent(new CustomEvent('phonebox-spectrum', { detail: { b: Array(48).fill(level) } }));
      await new Promise((r) => setTimeout(r, 50));
      heights.push(mouth.getBBox().height);
    }
    return heights;
  }, level);
}

test('the screen face sings along: its mouth opens with the music', async ({ page }) => {
  // the demo's player is playing; only the audio reaction is on
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', { ...QUIET, reactMusic: true, look: 'screen' })] }]);
  await noPolledFrames(page);
  const w = page.locator('.w-pet');
  await expect(w).toHaveAttribute('data-mood', 'headphones');
  await page.waitForTimeout(600);   // the face eases into its music face
  // silent frames first: the mouth closes from its own sing-along before the quiet one is measured (a slow runner
  // would otherwise still catch it closing)
  await mouthHeights(page, 0);
  const quiet = Math.max(...await mouthHeights(page, 0));
  const loud = Math.max(...await mouthHeights(page, 95));
  expect(loud).toBeGreaterThan(quiet * 1.5);
});

test('without the spectrum the screen face still sings while something plays', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', { ...QUIET, reactMusic: true, look: 'screen' })] }]);
  await noPolledFrames(page);
  await expect(page.locator('.w-pet')).toHaveAttribute('data-mood', 'headphones');
  await page.waitForTimeout(600);
  const h = await mouthHeights(page, null);
  expect(Math.max(...h) - Math.min(...h)).toBeGreaterThan(1);
});

const FULL = { ...QUIET, look: 'screen', tap: 'fullscreen' };
const small = { x: 0, y: 0, w: 3, h: 3 };

test('a tap fills the screen with it, and the next one shrinks it back', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', FULL, small)] }]);
  await page.locator('.w-pet .pet-screen').click();
  const layer = page.locator('#petFull .pet-screen');
  await expect(layer).toHaveCount(1);
  const vp = page.viewportSize();
  await expect.poll(async () => Math.round((await layer.boundingBox()).width)).toBe(vp.width);
  expect(Math.round((await layer.boundingBox()).height)).toBe(vp.height);
  await layer.click();
  await expect(page.locator('.w-pet .pet-screen')).toHaveCount(1);
  await expect(layer).toHaveCount(0);
  await expect(page.locator('#petFull')).toBeHidden();
});

test('it is still full screen after a reload', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', FULL, small)] }]);
  await page.locator('.w-pet .pet-screen').click();
  await expect(page.locator('#petFull .pet-screen')).toHaveCount(1);
  await page.reload();
  await expect(page.locator('#petFull .pet-screen')).toHaveCount(1);
});

test('full screen, it keeps moving whichever page is current', async ({ page }) => {
  await layout(page, [
    { id: 'one', title: 'One', enabled: true, widgets: [] },
    { id: 'two', title: 'Two', enabled: true, widgets: [pet('a', FULL, small)] },
  ]);
  await page.evaluate(async () => (await import('/panel/main.js')).goPage(1, true));
  await page.locator('.w-pet .pet-screen').click();
  await expect(page.locator('#petFull .pet-screen')).toHaveCount(1);
  await page.evaluate(async () => (await import('/panel/main.js')).goPage(0, true));
  await page.waitForTimeout(1500);
  await expect(page.locator('.w-pet')).toHaveAttribute('data-running', '1');
});

test('two pets take turns at the full screen', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [
    pet('a', FULL, small), pet('b', { ...QUIET, tap: 'fullscreen' }, { x: 3, y: 0, w: 3, h: 3 }),
  ] }]);
  await page.locator('.w-pet .pet-screen').click();
  await expect(page.locator('#petFull .pet-screen')).toHaveCount(1);
  await page.locator('#petFull .pet-screen').click();   // a back in its box
  await page.locator('.w-pet .pet-svg').click();         // the slime fills the screen
  await expect(page.locator('#petFull .pet-svg')).toHaveCount(1);
  await expect(page.locator('#petFull .pet-screen')).toHaveCount(0);
  // a tap on the other one while b is full screen is impossible (the layer covers it), so swap through the module
  await page.evaluate(async () => {
    const box = document.querySelectorAll('.w-pet')[0];
    box.querySelector('.pet-screen').dispatchEvent(new MouseEvent('click', { bubbles: true, detail: 1 }));
  });
  await expect(page.locator('#petFull .pet-screen')).toHaveCount(1);
  await expect(page.locator('#petFull .pet-svg')).toHaveCount(0);
  await expect(page.locator('.w-pet .pet-svg')).toHaveCount(1);
});

test('a tap only pulls a face without the option', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', { ...QUIET, look: 'screen' }, small)] }]);
  await page.locator('.w-pet .pet-screen').click();
  await expect(page.locator('.w-pet')).toHaveAttribute('data-reason', 'touch');
  await expect(page.locator('#petFull .pet-screen')).toHaveCount(0);
});

test('happy arc eyes have no eyeball line under them', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', { ...QUIET, look: 'screen' })] }]);
  const w = page.locator('.w-pet');
  // a tap pulls happy, love or surprised at random: tap until it is one of the two with arc eyes
  for (let i = 0; i < 10; i++) {
    await w.locator('.pet-screen').click();
    await page.waitForTimeout(150);
    if (['happy', 'love'].includes(await w.getAttribute('data-mood'))) break;
    await expect(w).toHaveAttribute('data-reason', 'free', { timeout: 4000 });
  }
  expect(['happy', 'love']).toContain(await w.getAttribute('data-mood'));
  await page.waitForTimeout(500);   // eased into the face
  for (const o of await w.locator('.ps-eyeball').evaluateAll((els) => els.map((e) => Number(e.getAttribute('opacity'))))) {
    expect(o).toBeLessThan(0.05);
  }
});

test('a quirk blends in, holds and blends out', async ({ page }) => {
  await page.goto('/panel/');
  const out = await page.evaluate(async () => {
    const { quirkLevel, SCREEN_QUIRKS } = await import('/panel/widgets/pet-screen.js');
    return { names: Object.keys(SCREEN_QUIRKS).length, before: quirkLevel(1000, -1), start: quirkLevel(1000, 0),
      fadingIn: quirkLevel(1000, 125), held: quirkLevel(1000, 500), fadingOut: quirkLevel(1000, 825), after: quirkLevel(1000, 1000) };
  });
  expect(out.names).toBeGreaterThanOrEqual(8);
  expect(out).toMatchObject({ before: 0, start: 0, held: 1, after: 0 });
  expect(out.fadingIn).toBeCloseTo(0.5, 2);
  expect(out.fadingOut).toBeCloseTo(0.5, 2);
});

test('left alone, the screen face pulls a quirk now and then', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', { ...QUIET, look: 'screen' })] }]);
  await expect.poll(() => page.locator('.w-pet').getAttribute('data-quirk'), { timeout: 12_000 }).toMatch(/\w+/);
});

test('full screen, it keeps following the computer four pages away', async ({ page }) => {
  // the demo's player is playing; the pet reacts to sound only
  await layout(page, [
    { id: 'one', title: 'One', enabled: true, widgets: [pet('a', { ...FULL, reactMusic: true }, small)] },
    ...['two', 'three', 'four', 'five'].map((id) => ({ id, title: id, enabled: true, widgets: [{ id: `c-${id}`, type: 'clock', x: 0, y: 0, w: 4, h: 2, options: {} }] })),
  ]);
  const w = page.locator('.w-pet');
  await expect(w).toHaveAttribute('data-mood', 'headphones');
  await page.locator('.w-pet .pet-screen').click();
  await expect(page.locator('#petFull .pet-screen')).toHaveCount(1);
  await page.evaluate(async () => (await import('/panel/main.js')).goPage(4, true));
  // the media it needs keeps coming: pause the player, and the face notices on page 5
  await page.evaluate(() => fetch('/api/media/playpause', { method: 'POST' }));
  await expect(w).not.toHaveAttribute('data-mood', 'headphones', { timeout: 10_000 });
  // and so does the spectrum: no Spectrum bars anywhere, yet the frames arrive for its mouth
  await page.evaluate(() => fetch('/api/media/playpause', { method: 'POST' }));
  await expect(w).toHaveAttribute('data-mood', 'headphones', { timeout: 10_000 });
  const before = await page.evaluate(async () => (await import('/panel/main.js')).D.spectrumAt || 0);
  await expect.poll(async () => page.evaluate(async () => (await import('/panel/main.js')).D.spectrumAt || 0), { timeout: 5000 }).toBeGreaterThan(before);
});

test('the keyboard grows and shrinks it once per key, and keeps the focus on it', async ({ page }) => {
  await layout(page, [{ id: 'p', title: 'P', enabled: true, widgets: [pet('a', FULL, small)] }]);
  await page.locator('.w-pet .pet-screen').focus();
  await page.keyboard.press('Enter');
  await expect(page.locator('#petFull .pet-screen')).toHaveCount(1);
  expect(await page.evaluate(() => document.activeElement?.classList.contains('pet-screen'))).toBe(true);
  await page.keyboard.press('Enter');
  await expect(page.locator('.w-pet .pet-screen')).toHaveCount(1);
  await expect(page.locator('#petFull')).toBeHidden();
  expect(await page.evaluate(() => document.activeElement?.classList.contains('pet-screen'))).toBe(true);
});

test('a screen face whose box measures exactly 100 by 100 still gets its colour', async ({ page }) => {
  await page.goto('/panel/');
  const box = await page.evaluate(async () => {
    const { screenPet } = await import('/panel/widgets/pet-screen.js');
    const { petOptions } = await import('/panel/widgets/pet-mood.js');
    const { rawSignals } = await import('/panel/widgets/pet.js');
    const el = document.createElement('div');
    el.className = 'w-pet';   // the widget's own rule makes the drawing fill the box (style.css)
    el.style.cssText = 'position:fixed;left:0;top:0;width:100px;height:100px;display:flex';
    document.body.appendChild(el);
    const o = { look: 'screen', screenColor: '#112233', reactAi: false, reactPc: false, reactCi: false, reactMusic: false, reactQuota: false };
    screenPet(el, { o, page: { id: 'p' }, w: { id: 'a' }, opts: petOptions(o), rawSignals });
    const bg = el.querySelector('.ps-bg');
    return { fill: bg.getAttribute('fill'), w: bg.getAttribute('width'), h: bg.getAttribute('height'), view: el.querySelector('.pet-screen').getAttribute('viewBox') };
  });
  expect(box.fill).toBe('#112233');
  expect(box.w).toBe('100');
  expect(box.h).toBe('100');
  expect(box.view).toBe('0 0 100 100');
});

// Steady cost: a pet that only breathes draws about 30 times a second, and writes nothing for the parts that can't be seen.
for (const look of ['slime', 'screen']) {
  test(`a calm ${look} pet draws at half rate and leaves its hidden parts alone`, async ({ page }) => {
    await page.addInitScript(() => {
      // known waits between blinks, glances and quirks, and an idle free mood
      Math.random = () => 0.5;
      window.__frames = 0;
      const raf = window.requestAnimationFrame.bind(window);
      window.requestAnimationFrame = (f) => raf((t) => { if (f.name === 'step') window.__frames++; f(t); });
    });
    await page.goto('/panel/style.css');
    await page.evaluate(([look, quiet]) => {
      localStorage.clear();
      localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], rules: [], display: { language: 'en' },
        pages: [{ id: 'p', title: 'P', widgets: [{ id: 'w', type: 'pet', x: 0, y: 0, w: 6, h: 5, options: look === 'screen' ? { ...quiet, look } : quiet }] }] }));
    }, [look, QUIET]);
    await page.goto('/panel/');
    const pet = page.locator('.w-pet');
    await expect(pet).toHaveAttribute('data-running', '1');
    await expect(pet).toHaveAttribute('data-mood', 'idle');
    await page.waitForTimeout(2000); // after the first blink (1.5 s), well before the next one (3.5 s later)
    const calm = await page.evaluate(async () => {
      const hidden = document.querySelector('.pt-zzz, .ps-zzz');
      let writes = 0;
      const seen = new MutationObserver((list) => { writes += list.length; });
      seen.observe(hidden, { attributes: true });
      // the calmest of a few short windows: on a slow runner the next blink or quirk can fall into one of them
      let rate = Infinity;
      for (let i = 0; i < 5; i++) {
        const from = window.__frames, t = performance.now();
        await new Promise((r) => setTimeout(r, 300));
        rate = Math.min(rate, (window.__frames - from) / (performance.now() - t) * 1000);
      }
      seen.disconnect();
      return { rate, writes };
    });
    expect(calm.writes).toBe(0);
    // wake-ups, not drawings: on a slow runner the loop wakes now and then just before a drawing is due (13 in 300 ms
    // were seen, for 9 drawings). Always at full rate it is 18.
    expect(calm.rate).toBeLessThan(52);
    expect(calm.rate).toBeGreaterThan(5);
  });
}
