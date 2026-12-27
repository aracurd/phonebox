// The NAS widget: the demo serves a TrueNAS server, "NAS", with two healthy pools and a boot pool, and an Unraid server,
// "Unraid". Show picks the overview (uptime, the pools' health, CPU, memory and network) or the pools (space, layout,
// last scrub), and for Unraid also Docker; the widget never shows the address, the user or the key.
const { test, expect } = require('@playwright/test');

const config = (widgets, trueNas) => ({
  night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' },
  pages: [{ id: 'one', title: 'One', widgets }],
  ...(trueNas ? { trueNas } : {}),
});
const big = (options = {}) => [{ id: 'tn', type: 'truenas', x: 0, y: 0, w: 6, h: 6, options }];

async function open(page, cfg) {
  await page.goto('/panel/');
  await page.evaluate((c) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify(c));
  }, cfg);
  await page.reload();
}

test('the overview shows the server, its uptime, healthy pools and the live figures', async ({ page }) => {
  await open(page, config(big()));
  const card = page.locator('.w-truenas .tn-card');
  await expect(card).toBeVisible();
  await expect(card.locator('.kp-name')).toHaveText('nas');
  await expect(card.locator('.kp-status')).toHaveText('TrueNAS 25.04.2.6');
  // 1714065 s read 20 s ago: 19 days and 20 hours
  await expect(card.locator('.tn-up')).toHaveText('Up 19 d 20 h');
  await expect(card.locator('.tn-health')).toHaveClass(/\bok\b/);
  await expect(card.locator('.tn-health')).toHaveText('Pools healthy');
  await expect(card.locator('.tn-meter')).toHaveCount(6);
  // first the panels an Unraid overview has too: the space across the pools (not the boot pool), the alerts that need
  // a look with the notices counted under, the hottest disk with a dot per disk
  await expect(card.locator('.tn-meter').first()).toHaveClass(/\bspace\b/);
  await expect(card.locator('.tn-meter.space .tn-v')).toHaveText('48%');
  await expect(card.locator('.tn-meter.space .tn-s')).toHaveText('10.4 TB of 21.8 TB');
  await expect(card.locator('.tn-meter.alerts')).toHaveClass(/\bwarn\b/);
  await expect(card.locator('.tn-meter.alerts .tn-v')).toHaveText('1');
  await expect(card.locator('.tn-meter.alerts .tn-s')).toHaveText('1 notices');
  await expect(card.locator('.tn-meter.disks')).toHaveClass(/\bwarn\b/); // an HDD at 47 °C
  await expect(card.locator('.tn-meter.disks .tn-v')).toHaveText('47°C');
  await expect(card.locator('.tn-meter.disks .tn-s')).toHaveText('5 disks');
  await expect(card.locator('.tn-meter.disks .tn-pips > i')).toHaveCount(5);
  await expect(card.locator('.tn-meter.cpu .tn-v')).toHaveText(/^\d+%$/);
  await expect(card.locator('.tn-meter.cpu .tn-s')).toHaveText(/^\d+°$/);
  // 33518276608 total, 7038345216 available: 79 % in use
  await expect(card.locator('.tn-meter.ram .tn-v')).toHaveText('79%');
  await expect(card.locator('.tn-meter.ram .tn-s.ok')).toHaveText('24.7 GB of 31.2 GB');
  await expect(card.locator('.tn-meter.ram .tn-s.cache')).toHaveText('ZFS cache 5.5 GB');
  // the memory in use, the ZFS cache within it as its own part of the bar
  await expect(card.locator('.tn-meter.ram .tn-gauge > i')).toHaveCount(2);
  await expect(card.locator('.tn-meter.ram .tn-gauge > i').nth(1)).toHaveClass('cache');
  // received and sent, each with its unit
  await expect(card.locator('.tn-meter.net .tn-rate .tn-v')).toHaveText([/B\/s$/, /B\/s$/]);
  // the load over 1, 5 and 15 minutes, and the processor
  await expect(card.locator('.tn-load .tn-lv b')).toHaveText(['0.57', '0.70', '0.70']);
  await expect(card.locator('.tn-meter.cpu .kp-info')).toHaveText('AMD Ryzen 7 5700G with Radeon Graphics');
  // each pool has its panel too, with a bar filled to its share (a tile too short for them leaves them out, see below)
  const stores = card.locator('.tn-store');
  await expect(stores).toHaveCount(2);
  await expect(stores.nth(0).locator('.tn-name')).toHaveText('tank');
  await expect(stores.nth(0).locator('.tn-pc')).toHaveText('48%');
  await expect(stores.nth(0).locator('.tn-foot .tn-meta').first()).toHaveText('10.1 TB of 20.9 TB');
  await expect(stores.nth(0).locator('.tn-gauge > i')).toHaveAttribute('style', 'width: 48%;');
  // the CPU's line fills in with each reading the widget gets, one every 5 s
  await expect(card.locator('.tn-meter.cpu .tn-spark')).toHaveCount(1, { timeout: 15000 });
  await expect(page.locator('.w-truenas')).not.toContainText('192.168');
});

test('the pools view shows each pool with its space, layout and last scrub, then the boot pool', async ({ page }) => {
  await open(page, config(big({ show: 'pools' })));
  const pools = page.locator('.w-truenas .tn-pool');
  await expect(pools).toHaveCount(3);
  const tank = pools.nth(0);
  await expect(tank.locator('.tn-pool-name b')).toHaveText('tank');
  await expect(tank.locator('.tn-tag')).toHaveText('ONLINE');
  await expect(tank.locator('.tn-ring > b')).toHaveText('48%');
  await expect(tank.locator('.tn-l1')).toHaveText('10.1 TB of 20.9 TB');
  await expect(tank.locator('.kp-info')).toHaveText('RAIDZ1, 4 disks · Last scrub 12d ago');
  await expect(tank.locator('.st-error')).toHaveCount(0);
  // a dot per disk, in the pool's colour
  await expect(tank.locator('.tn-pips > i.ok')).toHaveCount(4);
  await expect(pools.nth(1).locator('.kp-info')).toHaveText(/^MIRROR, 2 disks · /);
  const boot = pools.nth(2);
  await expect(boot).toHaveClass(/\bsmall\b/);
  await expect(boot.locator('.tn-pool-name b')).toHaveText('Boot pool');
  await expect(boot.locator('.tn-ring > b')).toHaveText('10%');
});

test('a 3 × 2 tile still shows the health and the meters, and the pools', async ({ page }) => {
  await open(page, config([{ id: 'tn', type: 'truenas', x: 0, y: 0, w: 3, h: 2, options: {} }]));
  const card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.tn-health')).toBeVisible();
  await expect(card.locator('.tn-meter.space .tn-v')).toBeVisible(); // the first panel, as on an Unraid server
  // what has no room goes whole, the pools first: nothing is cut in half
  await expect(card.locator('.tn-store').first()).toBeHidden();
  expect(await card.evaluate((el) => el.scrollHeight <= el.clientHeight + 1)).toBe(true);
  await open(page, config([{ id: 'tn', type: 'truenas', x: 0, y: 0, w: 3, h: 2, options: { show: 'pools' } }]));
  await expect(page.locator('.w-truenas .tn-pool').first().locator('.tn-ring')).toBeVisible();
});

test('the alerts view lists the alerts, the most severe first, with their age', async ({ page }) => {
  await open(page, config(big({ show: 'alerts' })));
  const card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.kp-status')).toHaveText('2');
  const alerts = card.locator('.tn-alert');
  await expect(alerts).toHaveCount(2);
  await expect(alerts.nth(0)).toHaveClass(/\bwarn\b/);
  await expect(alerts.nth(0).locator('.tn-msg')).toHaveText('3 SSH login failures in the last 24 hours');
  await expect(alerts.nth(0).locator('.tn-age')).toHaveText(/^2\s?h\b.*ago$/);
  await expect(alerts.nth(1)).toHaveClass(/\binfo\b/);
});

test('the disks view shows each disk with its pool and temperature, warm ones marked, in the chosen unit', async ({ page }) => {
  await open(page, config(big({ show: 'disks' })));
  const disks = page.locator('.w-truenas .tn-disk');
  await expect(disks).toHaveCount(5);
  await expect(disks.nth(0).locator('.tn-pool-name')).toHaveText('sdatank');
  await expect(disks.nth(0).locator('.kp-info').first()).toHaveText('WDC WD60EFPX · 5.5 TB');
  await expect(disks.nth(0).locator('.tn-temp b')).toHaveText('36°C');
  await expect(disks.nth(0).locator('.tn-temp')).toHaveClass(/\bok\b/);
  await expect(disks.nth(0).locator('.tn-temp .kp-info')).toHaveText('Last hour 35–37°C');
  await expect(disks.nth(2).locator('.tn-temp')).toHaveClass(/\bwarn\b/); // an HDD at 47 °C
  await expect(disks.nth(2)).toHaveClass(/\bwarn\b/); // its tile tinted too
  await expect(disks.nth(3).locator('.tn-temp')).toHaveClass(/\bok\b/); // an NVMe drive at 44 °C
  await expect(page.locator('.w-truenas .tn-disks')).not.toHaveClass(/\bcompact\b/); // five disks fit as they are
  await open(page, { ...config(big({ show: 'disks' })), weather: { unit: 'fahrenheit' } });
  await expect(page.locator('.w-truenas .tn-disk').nth(0).locator('.tn-temp b')).toHaveText('97°F');
  await expect(page.locator('.w-truenas')).not.toContainText('serial');
});

/** Gives the demo's TrueNAS server 30 more disks, one of them hot, and 8 more pools, the last one degraded. */
async function manyDisks(page) {
  await page.addInitScript(() => {
    const native = window.fetch;
    let demo = null;
    const changed = async (input, init) => {
      const res = await demo(input, init);
      if (!new URL(typeof input === 'string' ? input : input.url, location.href).pathname.endsWith('/api/truenas')) return res;
      const body = await res.json();
      for (const s of body.servers || []) {
        if (s.type === 'unraid' || !s.disks) continue;
        for (let i = 0; i < 30; i++) s.disks.push({ name: 'big' + i, type: 'HDD', model: 'M', size: 8e12, pool: 'big', temp: i === 25 ? 58 : 35, min: 34, max: 36 });
        for (let i = 0; i < 8; i++) s.pools.push({ name: 'p' + i, status: i === 7 ? 'DEGRADED' : 'ONLINE', healthy: i !== 7, warning: false,
          used: 1e12, size: 4e12, layout: 'MIRROR', vdevs: 1, disks: 2, errors: 0, scan: null });
      }
      return new Response(JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } });
    };
    Object.defineProperty(window, 'fetch', { configurable: true, get: () => (demo ? changed : native), set: (f) => { demo = f; } });
  });
}

/** The name of the disk or pool shown first, top left, in a list. */
const first = (list) => list.evaluate((el) => [...el.children].filter((c) => c.offsetParent)
  .sort((a, b) => a.getBoundingClientRect().top - b.getBoundingClientRect().top || a.getBoundingClientRect().left - b.getBoundingClientRect().left)[0]
  ?.querySelector('.tn-pool-name b')?.textContent);

test('too many disks or pools for the tile: the list turns compact, what needs a look first', async ({ page }) => {
  await manyDisks(page);
  const tile = (show) => config([{ id: 'tn', type: 'truenas', x: 0, y: 0, w: 6, h: 3, options: { show } }]);
  await open(page, tile('disks'));
  const disks = page.locator('.w-truenas .tn-disks');
  await expect(disks).toHaveClass(/\bcompact\b/);
  await expect(disks.locator('.tn-disk')).toHaveCount(35);
  expect(await first(disks)).toBe('big25'); // the hot one, at 58 °C, though it came 31st
  await expect(disks.locator('.tn-disk .kp-info').first()).toBeHidden(); // the model and size go
  await open(page, tile('pools'));
  const pools = page.locator('.w-truenas .tn-pools');
  await expect(pools).toHaveClass(/\bcompact\b/);
  expect(await first(pools)).toBe('p7'); // degraded, though it came last
  await expect(pools.locator('.tn-tag.ok').first()).toBeHidden(); // "ONLINE": the ring's colour says it
  await expect(pools.locator('.tn-pool .kp-info').first()).toBeHidden(); // the layout and the dots go
  await expect(pools.locator('.tn-pool .tn-pips').first()).toBeHidden();
  await expect(pools.locator('.tn-tag.warn')).toHaveText('DEGRADED');
});

test('a server name that is not there, and the setting off, say so', async ({ page }) => {
  await open(page, config(big({ server: 'Backup' })));
  await expect(page.locator('.w-truenas .empty')).toHaveText('No server with this name');
  await open(page, config(big(), { enabled: false, servers: [{ name: 'NAS' }] }));
  await expect(page.locator('.w-truenas .empty')).toHaveText('Turn on NAS servers in Settings › General');
});

test('the widget is translated', async ({ page }) => {
  await open(page, { ...config(big()), display: { language: 'fr' } });
  const card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.tn-health')).toHaveText('Pools en bonne santé');
  await expect(card.locator('.tn-meter.ram .tn-k')).toHaveText('Mémoire');
});

// Unraid: three data disks and a parity disk (one of them spun down), a cache pool of two SSDs, one unread warning and
// six containers; sizes in powers of 1000, as Unraid shows them
const UNRAID = { enabled: true, servers: [{ name: 'NAS' }, { name: 'Unraid', type: 'unraid' }] };
const unraid = (show) => config(big({ server: 'Unraid', ...(show ? { show } : {}) }), UNRAID);

test('an Unraid overview shows the array and pools healthy, their space, the unread alerts and the disks', async ({ page }) => {
  await open(page, unraid());
  const card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.kp-name')).toHaveText('tower');
  await expect(card.locator('.kp-status')).toHaveText('Unraid 7.2.0');
  // 278520 s read 20 s ago: 3 days and 5 hours
  await expect(card.locator('.tn-up')).toHaveText('Up 3 d 5 h');
  await expect(card.locator('.tn-health')).toHaveClass(/\bok\b/);
  await expect(card.locator('.tn-health')).toHaveText('Array and pools healthy');
  await expect(card.locator('.tn-meter')).toHaveCount(4); // space, alerts, disks and Docker
  // 14.23 TB + 312.4 GB used of 23.99 TB + 980.1 GB
  await expect(card.locator('.tn-meter.space .tn-v')).toHaveText('58%');
  await expect(card.locator('.tn-meter.space .tn-s')).toHaveText('14.5 TB of 25.0 TB');
  await expect(card.locator('.tn-meter.alerts')).toHaveClass(/\bwarn\b/);
  await expect(card.locator('.tn-meter.alerts .tn-v')).toHaveText('1');
  await expect(card.locator('.tn-meter.alerts .tn-s')).toHaveText('2 notices');
  await expect(card.locator('.tn-meter.disks .tn-v')).toHaveText('43°C');
  await expect(card.locator('.tn-meter.disks .tn-s')).toHaveText('1 of 6 spun down');
  // the array and the pool, each with its bar
  await expect(card.locator('.tn-store .tn-name')).toHaveText(['Array', 'cache']);
  await expect(card.locator('.tn-store').nth(0).locator('.tn-foot .tn-meta').nth(1)).toHaveText('Data disks: 3 · Parity: 1 · Last parity check 9d ago');
  // the containers, counted: 5 of 6 running, the unhealthy one in red, a dot each, trouble first
  const docker = card.locator('.tn-meter.docker');
  await expect(docker).toHaveClass(/\berr\b/);
  await expect(docker.locator('.tn-v')).toHaveText('5 / 6');
  await expect(docker.locator('.tn-s.err')).toHaveText('1 · Unhealthy');
  await expect(docker.locator('.tn-chip')).toHaveCount(0); // beside the title it pushed the title out of a narrow panel
  await expect(docker.locator('.tn-pips > i')).toHaveCount(6);
  await expect(docker.locator('.tn-pips > i').first()).toHaveClass('err');
  await expect(card.locator('.tn-meter.space .tn-gauge > i')).toHaveAttribute('style', 'width: 58%;');
  await expect(page.locator('.w-truenas')).not.toContainText('192.168');
});

/**
 * Changes the demo's Unraid server before the widget gets it: the demo replaces fetch when it loads, so a setter keeps its
 * fetch and the panel gets one that edits /api/truenas. `kind` is what to change: a pool whose health is unknown, a pool
 * in trouble whose disks are not in the list (it stops at 40), a pool in trouble through one of its disks, an array disk
 * or a pool disk whose health is unknown, or a part that did not answer, with the reason the agent gives.
 */
async function changeUnraid(page, kind) {
  await page.addInitScript((kind) => {
    const native = window.fetch;
    let demo = null;
    const edit = (s) => {
      const pool = s.pools[0];
      if (kind === 'unknown') Object.assign(pool, { status: null, healthy: null });
      if (kind === 'poolDown') { Object.assign(pool, { status: 'DISK_DSBL', healthy: false }); s.disks = s.disks.filter((d) => d.pool !== pool.name); }
      if (kind === 'diskDown') {
        Object.assign(pool, { status: 'DISK_DSBL', healthy: false });
        Object.assign(s.disks.find((d) => d.name === 'cache2'), { status: 'DISK_DSBL', healthy: false });
      }
      // the agent's unknown health: a disk without a status, and the pool it is in
      if (kind === 'diskUnknown') Object.assign(s.disks.find((d) => d.name === 'disk2'), { status: null, healthy: null });
      if (kind === 'poolDiskUnknown') {
        Object.assign(pool, { healthy: null });
        Object.assign(s.disks.find((d) => d.name === 'cache2'), { status: null, healthy: null });
      }
      if (kind === 'notificationsOther' || kind === 'notificationsRole')
        Object.assign(s, { notices: null, alerts: null, unanswered: { notifications: kind === 'notificationsRole' ? 'role' : 'other' } });
      if (kind === 'dockerRole') Object.assign(s, { docker: null, unanswered: { docker: 'role' } });
      if (kind === 'dockerOff') s.docker = null;
      if (kind === 'dockerOther') Object.assign(s, { docker: null, unanswered: { docker: 'other' } });
      if (kind === 'dockerBadIcon') s.docker = s.docker.map((c) => ({ ...c, icon: 'gone' }));
      if (kind === 'dockerNone') s.docker = [];
      if (kind === 'dockerLong') s.docker = [14, 56, 90, 720, 730].map((days, i) => ({ name: 'c' + i, state: 'RUNNING', healthy: null, autoStart: true, upSec: days * 86400 }));
    };
    const changed = async (input, init) => {
      const res = await demo(input, init);
      const path = new URL(typeof input === 'string' ? input : input.url, location.href).pathname;
      if (path.endsWith('/api/truenas/icon') && !res.ok) window.__failedIcons = (window.__failedIcons || 0) + 1;
      if (!path.endsWith('/api/truenas')) return res;
      const body = await res.json();
      for (const s of body.servers || []) if (s.type === 'unraid' && s.pools?.length) edit(s);
      return new Response(JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } });
    };
    Object.defineProperty(window, 'fetch', { configurable: true, get: () => (demo ? changed : native), set: (f) => { demo = f; } });
  }, kind);
}

for (const [kind, cls, text, why] of [
  ['unknown', 'unk', 'Health unknown: cache', 'a pool whose health Unraid did not give is not called healthy'],
  ['poolDown', 'err', 'Needs attention: cache', 'a pool in trouble is named when its disks are not in the list'],
  ['diskDown', 'err', 'Needs attention: cache2', 'a pool in trouble through one of its disks names the disk, not both'],
  ['diskUnknown', 'unk', 'Health unknown: disk2', 'an array disk whose health Unraid did not give is not called healthy'],
  ['poolDiskUnknown', 'unk', 'Health unknown: cache2', 'a pool unknown through one of its disks names the disk, not both'],
]) {
  test(`the Unraid overview: ${why}`, async ({ page }) => {
    await changeUnraid(page, kind);
    await open(page, unraid());
    const health = page.locator('.w-truenas .tn-card .tn-health');
    await expect(health).toHaveText(text);
    await expect(health).toHaveClass(new RegExp(`\\b${cls}\\b`));
  });
}

test('the Unraid pools view: an array disk whose health is unknown makes the array grey, not green', async ({ page }) => {
  await changeUnraid(page, 'diskUnknown');
  await open(page, unraid('pools'));
  const array = page.locator('.w-truenas .tn-card .tn-pool').first();
  await expect(array.locator('.tn-pool-name b')).toHaveText('Array');
  await expect(array.locator('.tn-tag')).toHaveClass(/\bunk\b/);
  await expect(array.locator('.tn-ring')).toHaveClass(/\bunk\b/);
});

for (const [kind, show, text, why] of [
  ['notificationsOther', 'alerts', 'The server did not answer as expected. Press Test in Settings.', 'alerts that did not answer get the general text'],
  ['notificationsRole', 'alerts', 'The key may not read this. Give it the Viewer role (see docs/TRUENAS.md).', "alerts the key's role may not read name the role"],
  ['dockerOff', 'docker', 'Docker did not answer. Check that Docker is enabled on the server.', 'Docker without an answer says so'],
  ['dockerRole', 'docker', 'The key may not read this. Give it the Viewer role (see docs/TRUENAS.md).', "Docker the key's role may not read names the role"],
]) {
  test(`the Unraid ${show} view: ${why}`, async ({ page }) => {
    await changeUnraid(page, kind);
    await open(page, unraid(show));
    await expect(page.locator('.w-truenas .tn-card .tn-note')).toHaveText(text);
  });
}

test('the Unraid pools view shows the array with its disks and last parity check, then the pool', async ({ page }) => {
  await open(page, unraid('pools'));
  const pools = page.locator('.w-truenas .tn-pool');
  await expect(pools).toHaveCount(2);
  const array = pools.nth(0);
  await expect(array.locator('.tn-pool-name b')).toHaveText('Array');
  await expect(array.locator('.tn-tag')).toHaveText('STARTED');
  await expect(array.locator('.tn-ring > b')).toHaveText('59%');
  await expect(array.locator('.tn-l1')).toHaveText('14.2 TB of 24.0 TB');
  await expect(array.locator('.kp-info')).toHaveText('Data disks: 3 · Parity: 1 · Last parity check 9d ago');
  // the parity and data disks as dots, the sleeping one hollow
  await expect(array.locator('.tn-pips > i')).toHaveCount(4);
  await expect(array.locator('.tn-pips > i.sleep')).toHaveCount(1);
  const cache = pools.nth(1);
  await expect(cache.locator('.tn-pool-name b')).toHaveText('cache');
  await expect(cache.locator('.tn-tag')).toHaveText('OK');
  await expect(cache.locator('.tn-l1')).toHaveText('312 GB of 980 GB');
  await expect(cache.locator('.kp-info')).toHaveText('2 disks');
});

test('the Unraid overview: Docker that did not answer says so', async ({ page }) => {
  await changeUnraid(page, 'dockerOther');
  await open(page, unraid());
  const panel = page.locator('.w-truenas .tn-meter.docker');
  await expect(panel.locator('.tn-v')).toHaveText('—');
  await expect(panel.locator('.tn-why')).toHaveText('Docker did not answer. Check that Docker is enabled on the server.');
});

test('the Unraid overview: a server with no container has no Docker panel', async ({ page }) => {
  await changeUnraid(page, 'dockerNone');
  await open(page, unraid());
  await expect(page.locator('.w-truenas .tn-meter')).toHaveCount(3);
  await expect(page.locator('.w-truenas .tn-meter.docker')).toHaveCount(0);
});

test('the Unraid Docker view keeps the unit Docker gave: weeks, months and years too', async ({ page }) => {
  await changeUnraid(page, 'dockerLong');
  await open(page, unraid('docker'));
  await expect(page.locator('.w-truenas .tn-app .kp-info')).toHaveText(['Up 2 wks', 'Up 8 wks', 'Up 3 mths', 'Up 24 mths', 'Up 2 yrs']);
});

/** Holds the demo's TrueNAS figures still, only their time moving on, and counts 21 alerts where the list has fewer. */
async function steady(page) {
  await page.addInitScript(() => {
    const native = window.fetch;
    let demo = null, at = 0;
    const changed = async (input, init) => {
      const res = await demo(input, init);
      if (!new URL(typeof input === 'string' ? input : input.url, location.href).pathname.endsWith('/api/truenas')) return res;
      const body = await res.json();
      at ||= Date.now();
      at += window.pbStep || 1000;
      for (const s of body.servers || []) if (s.live) Object.assign(s, { live: { ...s.live, cpu: 20, cpuTemp: 50, rx: 1000, tx: 1000, at }, alertCount: { look: 21, notices: 3 } });
      return new Response(JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } });
    };
    Object.defineProperty(window, 'fetch', { configurable: true, get: () => (demo ? changed : native), set: (f) => { demo = f; } });
  });
}

test('the overview counts every alert, and its lines move on when the figures stay the same', async ({ page }) => {
  await steady(page);
  await open(page, config(big()));
  const card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.tn-meter.alerts .tn-v')).toHaveText('21');
  await expect(card.locator('.tn-meter.alerts .tn-s')).toHaveText('3 notices');
  const line = card.locator('.tn-meter.cpu .tn-line');
  const points = async () => ((await line.count()) ? (await line.getAttribute('d')).split('L').length : 0);
  await expect.poll(points, { timeout: 12_000 }).toBeGreaterThanOrEqual(2);
  const before = await points();
  await expect.poll(points, { timeout: 12_000 }).toBeGreaterThan(before);
  // a minute without a reading (another page was on): the line starts again instead of joining the old readings
  await page.evaluate(() => { window.pbStep = 60_000; });
  await expect(line).toHaveCount(0, { timeout: 12_000 });
});

test("the overview's lines keep five minutes by the readings' times, and start again after a gap", async ({ page }) => {
  await open(page, config(big()));
  const kept = await page.evaluate(async () => {
    const { addReading } = await import('/panel/widgets/truenas.js');
    const run = (times) => times.reduce((list, at) => addReading(list, { at }), []).map((x) => x.at);
    const every20 = Array.from({ length: 31 }, (_, i) => i * 20_000); // ten minutes
    return { long: run(every20), gap: run([0, 5000, 10_000, 50_000, 55_000]), same: run([0, 5000, 5000]), back: run([50_000, 55_000, 1000]) };
  });
  expect(kept.long[0]).toBe(300_000);
  expect(kept.long.at(-1)).toBe(600_000);
  expect(kept.long).toHaveLength(16);
  expect(kept.gap).toEqual([50_000, 55_000]);
  expect(kept.same).toEqual([0, 5000]);
  expect(kept.back).toEqual([1000]); // the computer's clock was set back
});

test('a line breaks where its own figure was missing for longer than the gap', async ({ page }) => {
  await open(page, config(big()));
  const moves = await page.evaluate(async () => {
    const { spark } = await import('/panel/widgets/truenas.js');
    // the network answered all along; the CPU's figure was missing from 10 s to 50 s
    const past = Array.from({ length: 13 }, (_, i) => ({ at: i * 5000, rx: 10, cpu: i > 2 && i < 10 ? null : 20 }));
    const starts = (key) => (spark(past, key, 100).querySelector('.tn-line').getAttribute('d').match(/M/g) || []).length;
    return { rx: starts('rx'), cpu: starts('cpu') };
  });
  expect(moves).toEqual({ rx: 1, cpu: 2 });
});

test('the Unraid alerts, disks and Docker views', async ({ page }) => {
  await open(page, unraid('alerts'));
  let card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.kp-status')).toHaveText('1');
  await expect(card.locator('.tn-alert')).toHaveCount(1);
  await expect(card.locator('.tn-alert')).toHaveClass(/\bwarn\b/);
  await expect(card.locator('.tn-alert .tn-msg')).toHaveText('Disk 2 temperature');
  await expect(card.locator('.tn-alert .kp-info')).toHaveText('Disk 2 reached 46 °C');
  await expect(card.locator('.tn-alert .tn-age')).toHaveText(/^5\s?h\b.*ago$/);

  await open(page, unraid('disks'));
  const disks = page.locator('.w-truenas .tn-disk');
  await expect(disks).toHaveCount(6);
  await expect(disks.nth(0).locator('.tn-pool-name')).toHaveText('parity');
  await expect(disks.nth(0).locator('.tn-temp b')).toHaveText('34°C');
  await expect(disks.nth(0).locator('.tn-temp')).toHaveClass(/\bok\b/);
  // a spun-down disk has no temperature: Unraid does not wake it to read one
  await expect(disks.nth(3).locator('.kp-info')).toHaveText('8.00 TB · Spun down');
  await expect(disks.nth(3).locator('.tn-temp b.tn-moon')).toHaveText('');
  await expect(disks.nth(3).locator('.tn-temp')).toHaveClass(/\bunk\b/);
  // a pool's other device carries its pool's name; the one that names the pool needs no tag
  await expect(disks.nth(4).locator('.tn-tag')).toHaveCount(0);
  await expect(disks.nth(5).locator('.tn-pool-name')).toHaveText('cache2cache');

  await open(page, unraid('docker'));
  card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.kp-status')).toHaveText('5/6');
  // running, stopped, unhealthy at the top
  await expect(card.locator('.tn-sum b')).toHaveText(['5', '1', '1']);
  const containers = card.locator('.tn-app');
  await expect(containers).toHaveCount(6);
  // the unhealthy one first, then those running by name, then the one stopped on purpose
  await expect(containers.locator('.tn-msg')).toHaveText(['photos', 'database', 'downloads', 'streaming', 'web', 'backup']);
  await expect(containers.nth(0)).toHaveClass(/\berr\b/);
  // its first letter in a round face, its state a dot on it
  await expect(containers.nth(0).locator('.tn-face')).toHaveText('P');
  await expect(containers.nth(0).locator('.tn-face .mq-dot')).toBeVisible();
  // how long each has been up as Docker rounds it, in one unit; the stopped one, how long ago
  await expect(containers.nth(0).locator('.kp-info')).toHaveText('Up 10h · Unhealthy');
  await expect(containers.nth(3).locator('.kp-info')).toHaveText('Up 2d');
  await expect(containers.nth(4).locator('.kp-info')).toHaveText('Up 5m');
  await expect(containers.nth(5)).toHaveClass(/\boff\b/);
  await expect(containers.nth(5).locator('.kp-info')).toHaveText('Stopped · 9d ago');
});

test('a container shows its picture once it loads, and its first letter when it has none or it fails', async ({ page }) => {
  await open(page, unraid('docker'));
  const face = (name) => page.locator('.w-truenas .tn-app', { hasText: name }).locator('.tn-face');
  await expect(face('database').locator('img')).toHaveAttribute('src', /^blob:/); // from the agent, never the picture's site
  await expect(face('database')).toHaveClass(/\bpic\b/);
  await expect(face('database')).toHaveText('');
  await expect(face('database').locator('.mq-dot')).toBeVisible();
  await expect(face('photos').locator('img')).toHaveCount(0);
  await expect(face('photos')).toHaveText('P');

  await changeUnraid(page, 'dockerBadIcon');
  await open(page, unraid('docker'));
  // the face starts with its letter: wait until the picture has failed and the widget has dealt with it
  await expect.poll(() => page.evaluate(() => window.__failedIcons || 0)).toBe(1); // the same id for all: asked for once
  await page.evaluate(() => new Promise((done) => { requestAnimationFrame(() => setTimeout(done, 100)); }));
  await expect(face('database')).toHaveText('D');
  await expect(face('database').locator('img')).toHaveCount(0);
});

test("the containers' pictures are asked for only once the Docker view is on screen", async ({ page }) => {
  // counts what the panel asks the demo for: the servers' state, and the pictures
  await page.addInitScript(() => {
    const native = window.fetch;
    let demo = null;
    window.__state = window.__icons = 0;
    const counted = (input, init) => {
      const path = new URL(typeof input === 'string' ? input : input.url, location.href).pathname;
      if (path.endsWith('/api/truenas')) window.__state++;
      if (path.endsWith('/api/truenas/icon')) window.__icons++;
      return demo(input, init);
    };
    Object.defineProperty(window, 'fetch', { configurable: true, get: () => (demo ? counted : native), set: (f) => { demo = f; } });
  });
  const count = (name) => page.evaluate((n) => window[n], name);
  const clock = { id: 'c', type: 'clock', x: 0, y: 0, w: 6, h: 4, options: {} };
  const docker = big({ server: 'Unraid', show: 'docker' });

  // on the neighbouring page: its containers are ready, their pictures are not asked for
  const cfg = config([clock], UNRAID);
  cfg.pages.push({ id: 'two', title: 'Two', widgets: docker });
  await open(page, cfg);
  await expect(page.locator('.w-truenas .tn-app')).toHaveCount(6);
  await expect.poll(() => count('__state'), { timeout: 15000 }).toBeGreaterThan(1);
  expect(await count('__icons')).toBe(0);
  await page.locator('#dots .dot').nth(1).click();
  await expect(page.locator('.w-truenas .tn-face.pic')).toHaveCount(4);
  expect(await count('__icons')).toBe(4); // one for each container that has one

  // the same behind another card of a Smart Stack
  const stack = { id: 's', type: 'stack', x: 0, y: 0, w: 12, h: 6, options: { interval: 0, widgets: [
    { id: 'c', type: 'clock', enabled: true, options: {} }, { id: 'n', type: 'truenas', enabled: true, options: docker[0].options }] } };
  await open(page, config([stack], UNRAID));
  await expect(page.locator('.w-truenas .tn-app')).toHaveCount(6);
  await expect.poll(() => count('__state'), { timeout: 15000 }).toBeGreaterThan(1);
  expect(await count('__icons')).toBe(0);
});

test('Docker is an Unraid view: a TrueNAS server shows its overview instead', async ({ page }) => {
  await open(page, config(big({ show: 'docker' }), UNRAID));
  const card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.kp-name')).toHaveText('nas');
  await expect(card.locator('.tn-meter.cpu')).toBeVisible();
});

test('the Unraid views are translated', async ({ page }) => {
  await open(page, { ...unraid(), display: { language: 'fr' } });
  const card = page.locator('.w-truenas .tn-card');
  await expect(card.locator('.tn-health')).toHaveText('Grappe et pools en bonne santé');
  await expect(card.locator('.tn-meter.space .tn-s')).toHaveText('14.5 To sur 25.0 To');
  await expect(card.locator('.tn-meter.disks .tn-s')).toHaveText('1 sur 6 en veille');
  // a container's time in the panel's language, in the one unit Docker gave
  await open(page, { ...unraid('docker'), display: { language: 'fr' } });
  await expect(page.locator('.w-truenas .tn-app').first().locator('.kp-info')).toHaveText('Allumé depuis 10h · En mauvaise santé');
});
