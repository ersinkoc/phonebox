// A Shortcuts grid card shows the picture the user uploaded for the key, the way the phone's key already does, and
// keeps the emoji when nothing was uploaded. Only an upload is shown: a program's own icon never replaces the emoji here.
const { test, expect } = require('@playwright/test');
const PICTURE = '<svg xmlns="http://www.w3.org/2000/svg" width="50" height="50" viewBox="0 0 10 10"><rect width="10" height="10" fill="#e11d48"/></svg>';

/** Opens Settings › Shortcuts with two keys ("up" has an uploaded picture, "plain" has none) and records every request
 *  the page makes for a shortcut's picture. The settings go in through the page's own Apply-JSON path: the picture
 *  requests have to be watched from a fetch installed after the demo's, which answers every /api path it knows. */
async function openSettings(page, holdPicture = false) {
  await page.goto('/settings/#shortcuts');
  // the page reads its settings asynchronously and renders the grid at the end: pasting before that would be undone
  await page.waitForFunction(() => document.querySelectorAll('#deck .key:not(.add)').length > 0);
  await page.evaluate(async ([picture, hold]) => {
    const real = window.fetch.bind(window);
    window.__iconRequests = [];
    window.fetch = (url, options) => {
      const target = String(url);
      if (!target.includes('/api/shortcuts/icon')) return real(url, options);
      const q = new URL(target, location.href).searchParams;
      window.__iconRequests.push({ id: q.get('id'), upload: q.get('upload') });
      if (q.get('upload') === 'true' && q.get('id') === 'up') {
        const answer = () => new Response(picture, { headers: { 'Content-Type': 'image/svg+xml' } });
        // hold=true keeps the picture on its way until the test releases it, so a card can be rebuilt mid-flight
        if (hold) return new Promise((resolve) => { window.__releasePicture = () => resolve(answer()); });
        return Promise.resolve(answer());
      }
      return Promise.resolve(new Response('', { status: 404 }));
    };
    const cfg = await (await fetch('/api/settings')).json();
    cfg.shortcuts = [
      { id: 'up', label: 'Uploaded', icon: '🎨', color: '#6b7280', cmd: 'builtin:keys' },
      { id: 'plain', label: 'Emoji', icon: '🎬', color: '#6b7280', cmd: 'builtin:keys' },
    ];
    document.getElementById('json').value = JSON.stringify(cfg);
    document.getElementById('applyJson').click();
  }, [PICTURE, holdPicture]);
  await expect(page.locator('#deck .key:not(.add)')).toHaveCount(2);
  return page.locator('#deck .key:not(.add)');
}
/** The picture requests the cards made ("upload=true"): the editor's own preview asks for the same route without it. */
const cardRequests = (page) => page.evaluate(() => window.__iconRequests.filter((r) => r.upload === 'true').map((r) => r.id));

test('a grid card shows the uploaded picture instead of the emoji, and an emoji when there is none', async ({ page }) => {
  const cards = await openSettings(page);
  await expect(cards.nth(0).locator('.ki img')).toBeVisible();
  await expect(cards.nth(0).locator('.kl')).toHaveText('Uploaded');
  await expect(cards.nth(1).locator('.ki img')).toHaveCount(0);
  await expect(cards.nth(1).locator('.ki svg')).toBeVisible(); // the emoji, drawn as an icon
});

test('a card asks only for the upload, and does not ask again when another card is picked', async ({ page }) => {
  const cards = await openSettings(page);
  await expect(cards.nth(0).locator('.ki img')).toBeVisible();
  // a program's own icon must never stand in for the emoji, so no card asks for the agent's own choice (upload=false)
  expect(await page.evaluate(() => window.__iconRequests.filter((r) => r.upload === 'false').length)).toBe(0);
  const asked = await cardRequests(page);
  expect(asked.sort()).toEqual(['plain', 'up']);
  await cards.nth(1).click();                                  // selects the second card, which re-renders the grid
  await expect(cards.nth(1)).toHaveClass(/sel/);
  await expect(cards.nth(0).locator('.ki img')).toBeVisible(); // the picture is still there
  // one request per card: the picture is kept, not asked for again on every re-render
  expect((await cardRequests(page)).sort()).toEqual(['plain', 'up']);
});

test('editing a shortcut keeps its picture on the card', async ({ page }) => {
  const cards = await openSettings(page);
  await expect(cards.nth(0).locator('.ki img')).toBeVisible();
  const label = page.locator('#editor input[type=text]').first();
  await label.fill('Renamed');
  await expect(cards.nth(0).locator('.kl')).toHaveText('Renamed');
  await expect(cards.nth(0).locator('.ki img')).toBeVisible();
});

test('a shortcut without an upload keeps its emoji when another card is picked', async ({ page }) => {
  const cards = await openSettings(page);
  await cards.nth(1).click();
  await expect(cards.nth(1)).toHaveClass(/sel/);
  await expect(cards.nth(1).locator('.ki img')).toHaveCount(0);
  await expect(cards.nth(1).locator('.ki svg')).toBeVisible();
});

test('a card rebuilt while its picture is on the way still shows the picture', async ({ page }) => {
  const cards = await openSettings(page, true);
  await cards.nth(1).click();                                  // re-renders the grid while the picture is pending
  await expect(cards.nth(1)).toHaveClass(/sel/);
  await page.evaluate(() => window.__releasePicture());
  await expect(cards.nth(0).locator('.ki img')).toBeVisible(); // the card on screen, not the one that was replaced
});

test('a card asks again after the agent fails, and still shows the emoji meanwhile', async ({ page }) => {
  await page.goto('/settings/#shortcuts');
  await page.waitForFunction(() => document.querySelectorAll('#deck .key:not(.add)').length > 0);
  await page.evaluate(async (picture) => {
    const real = window.fetch.bind(window);
    window.__iconAttempts = 0;
    window.fetch = (url, options) => {
      const target = String(url);
      if (!target.includes('/api/shortcuts/icon')) return real(url, options);
      const q = new URL(target, location.href).searchParams;
      if (q.get('upload') !== 'true' || q.get('id') !== 'up') return Promise.resolve(new Response('', { status: 404 }));
      window.__iconAttempts += 1;
      // the agent is up but has a bad moment: the first answer is a 500, the second one the picture
      if (window.__iconAttempts === 1) return Promise.resolve(new Response('boom', { status: 500 }));
      return Promise.resolve(new Response(picture, { headers: { 'Content-Type': 'image/svg+xml' } }));
    };
    const cfg = await (await real('/api/settings')).json();
    cfg.shortcuts = [
      { id: 'up', label: 'Uploaded', icon: '🎨', color: '#6b7280', cmd: 'builtin:keys' },
      { id: 'plain', label: 'Emoji', icon: '🎬', color: '#6b7280', cmd: 'builtin:keys' },
    ];
    document.getElementById('json').value = JSON.stringify(cfg);
    document.getElementById('applyJson').click();
  }, PICTURE);
  const cards = page.locator('#deck .key:not(.add)');
  await expect(cards).toHaveCount(2);
  // a failed request leaves the emoji, and is not remembered as "this key has no upload"
  await expect(cards.nth(0).locator('.ki svg')).toBeVisible();
  await cards.nth(1).click();                                  // rebuilds the grid: the card asks again
  await expect(cards.nth(0).locator('.ki img')).toBeVisible();
  expect(await page.evaluate(() => window.__iconAttempts)).toBe(2);
});
