const { test, expect } = require('@playwright/test');

// Call coach: the agent's answers are faked here, so each test decides what was heard.
const TOPICS = ['Problem', 'Team', 'Budget', 'Date'];
const live = (more = {}) => ({ state: 'listening', seconds: 754, online: null, error: null,
  said: [{ id: 1, text: 'There are six of us.' }, { id: 2, text: "The budget isn't fixed yet." }],
  topics: TOPICS.map((text, i) => ({ text, done: i < 2 })), ...more });
const idle = (state = 'ready', more = {}) => ({ state, online: null, topics: TOPICS.map((text) => ({ text, done: false })), ...more });

async function layout(page, answer) {
  await page.addInitScript((answer) => {
    window.__coach = answer; window.__posts = [];
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'test', title: 'Test', enabled: true, widgets: [{ id: 'co', type: 'coach', x: 0, y: 0, w: 12, h: 6, options: { control: true } }] }] }));
    let real = window.fetch;
    const mine = (url, init) => {
      const at = String(url).match(/\/api\/coach(?:\/(\w+))?\?(.*)$/);
      if (!at) return real(url, init);
      if (at[1]) { window.__posts.push(at[1] + '?' + at[2]); if (window.__after?.[at[1]]) window.__coach = window.__after[at[1]]; }
      return Promise.resolve(window.__fail ? new Response('{}', { status: 500 }) : new Response(JSON.stringify(at[1] ? { ok: true } : window.__coach), { headers: { 'content-type': 'application/json' } }));
    };
    // the demo puts its own fetch in place after this script: keep this one in front of it
    Object.defineProperty(window, 'fetch', { configurable: true, get: () => mine, set: (f) => { real = f; } });
  }, answer);
  await page.goto('/panel/');
  await expect(page.locator('.w-coach')).toBeVisible();
}
const now = (page, answer) => page.evaluate((a) => { window.__coach = a; }, answer);

test('nothing is heard before the button that says everyone agreed', async ({ page }) => {
  await layout(page, idle());
  await expect(page.locator('.co-ready')).toContainText('not your microphone');
  await expect(page.locator('.co-where')).toHaveText('Stays on your network');
  await expect(page.locator('.co-call')).toBeHidden();
  expect(await page.evaluate(() => window.__posts)).toEqual([]);
  await page.evaluate((a) => { window.__after = { start: a }; }, live());
  await page.locator('.co-ready .co-start').click();
  await expect(page.locator('.co-said p').last()).toHaveText("The budget isn't fixed yet.");
  expect(await page.evaluate(() => window.__posts)).toEqual(['start?widget=test%2Fco&told=true']);
});

test('what was said and the topics are shown, the newest words largest, with the red light and the time', async ({ page }) => {
  await layout(page, live());
  await expect(page.locator('.co-said p')).toHaveText(['There are six of us.', "The budget isn't fixed yet."]);
  const size = (i) => page.locator('.co-said p').nth(i).evaluate((el) => parseFloat(getComputedStyle(el).fontSize));
  expect(await size(1)).toBeGreaterThan(await size(0) * 1.3);
  await expect(page.locator('.co-time')).toHaveText('12:34');
  await expect(page.locator('.co-dot')).toBeVisible();
  await expect(page.locator('.co-call .co-topic.done')).toHaveText(['Problem', 'Team']);
  await page.locator('.co-call .co-topic').nth(2).click();
  await expect.poll(() => page.evaluate(() => window.__posts)).toEqual(['tick?widget=test%2Fco&topic=2&on=true']);
});

test('a server on the internet is named before and during the call', async ({ page }) => {
  await layout(page, idle('ready', { online: 'api.example.com' }));
  await expect(page.locator('.co-where')).toHaveText('Sent to api.example.com');
  await now(page, live({ online: 'api.example.com' }));
  await expect(page.locator('.co-to')).toHaveText('Sent to api.example.com', { timeout: 8000 });
});

for (const [state, text] of [['off', 'Let this phone start listening'], ['setup', 'Add a speech server'], ['online', 'on the internet'], ['busy', 'Another phone']]) {
  test(`it says why it cannot start: ${state}`, async ({ page }) => {
    await layout(page, idle(state));
    await expect(page.locator('.co-why')).toContainText(text);
    await expect(page.locator('.co-ready .co-start')).toBeDisabled();
  });
}

test('a view-only browser says so and cannot start', async ({ page }) => {
  await page.addInitScript(() => { window.__pbViewOnly = true; });
  await layout(page, idle('off'));
  await expect(page.locator('.co-why')).toHaveText('This screen is view only.');
  await expect(page.locator('.co-ready .co-start')).toBeDisabled();
});

test('after Stop only the topics stay, and Done clears them', async ({ page }) => {
  await layout(page, live());
  await expect(page.locator('.co-stop')).toBeVisible();
  await now(page, idle());
  await expect(page.locator('.co-ended')).toContainText('What was said is gone');
  await expect(page.locator('.co-ended .co-topic')).toHaveCount(4);
  await expect(page.locator('.w-coach')).not.toContainText('budget');
  await page.locator('.co-ended .co-start').click();
  await expect(page.locator('.co-ready')).toBeVisible();
});

test('a server that fails is named, and what is on screen stays', async ({ page }) => {
  await layout(page, live({ error: 'key' }));
  await expect(page.locator('.co-to')).toHaveText('The server refused the key');
  await expect(page.locator('.co-said')).toContainText('budget');
  await now(page, live({ error: 'speech' }));
  await expect(page.locator('.co-to')).toHaveText('The speech server does not answer');
});

test('out of sight it stops asking, so the agent ends the session', async ({ page }) => {
  await layout(page, live());
  await expect(page.locator('.co-time')).toHaveText('12:34');
  await page.evaluate(() => document.body.classList.add('night'));
  await page.waitForTimeout(1200);
  await now(page, live({ seconds: 900 }));
  await page.waitForTimeout(1500);
  await expect(page.locator('.co-time')).toHaveText('12:34');
});

test('on a small card the newest words are in sight from the first moment', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 330 });
  await layout(page, live({ said: [{ id: 1, text: 'There are six of us in operations, and two more in finance.' }, { id: 2, text: "Honestly, the budget isn't fixed yet. It has to be less than what we pay today." }] }));
  await expect(page.locator('.co-said p')).toHaveCount(2);
  expect(await page.locator('.co-said').evaluate((el) => el.scrollHeight - el.clientHeight - el.scrollTop)).toBeLessThanOrEqual(1);
});

test('text from the call is never markup, and the end of a long passage is in sight', async ({ page }) => {
  const long = 'Before we go on, let me say how this works on our side. '.repeat(6) + 'It ends here.';
  await layout(page, live({ said: [{ id: 1, text: '<img src=x onerror=alert(1)>' }, { id: 2, text: long }] }));
  await expect(page.locator('.co-said p').first()).toHaveText('<img src=x onerror=alert(1)>');
  expect(await page.locator('.w-coach img').count()).toBe(0);
  for (const size of [{ width: 780, height: 360 }, { width: 360, height: 780 }, { width: 360, height: 330 }]) {
    await page.setViewportSize(size);
    await now(page, live({ said: [{ id: size.height, text: `${long} ${size.height}` }] }));
    await expect(page.locator('.co-said p').last()).toContainText(`here. ${size.height}`);
    expect(await page.locator('.co-said').evaluate((el) => el.scrollHeight - el.clientHeight - el.scrollTop)).toBeLessThanOrEqual(1);
    const [topics, card] = [await page.locator('.co-call .co-topics').boundingBox(), await page.locator('.w-coach').boundingBox()];
    expect(topics.y + topics.height).toBeLessThanOrEqual(card.y + card.height);
  }
});
