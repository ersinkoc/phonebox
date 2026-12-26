// Jira as a source of the Task board widget (docs/JIRA.md): the demo's made-up issues from /api/jira, and its settings card.
const { test, expect } = require('@playwright/test');

const config = (options = {}, language = 'en') => ({ night: { enabled: false }, rules: [], shortcuts: [], display: { language },
  pages: [{ id: 'one', title: 'One', widgets: [{ id: 'tb', type: 'trello', x: 0, y: 0, w: 6, h: 5, options: { source: 'jira', ...options } }] }] });

async function show(page, cfg, answer) {
  await page.goto('/panel/');
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, cfg);
  // records what the panel asks the demo's agent, and can answer /jira itself
  await page.addInitScript((a) => {
    window.jiraCalls = [];
    let real = window.fetch;
    Object.defineProperty(window, 'fetch', { configurable: true, get: () => (url, opts) => {
      const u = String(url && url.url || url);
      if (u.includes('/jira') && !u.includes('locale')) {
        window.jiraCalls.push((opts && opts.method || 'GET') + ' ' + u.slice(u.indexOf('/jira')));
        if (a) return Promise.resolve(new Response(JSON.stringify(a.body), { status: a.status || 200, headers: { 'Content-Type': 'application/json' } }));
      }
      return real(url, opts);
    }, set: (f) => { real = f; } });
  }, answer || null);
  await page.reload();
  return page.locator('.w-trello');
}

test('the issues come by due day, with their key, status and priority', async ({ page }) => {
  const box = await show(page, config());
  const rows = box.locator('.tb-row');
  await expect(rows.locator('.tb-name')).toHaveText(['Checkout keeps an expired voucher', 'Write the release notes', 'Dark theme for the order list', 'Look at the slow start']);
  await expect(rows.locator('.tb-where')).toHaveText(['SHOP-118 · In Progress · High', 'SHOP-124 · To Do · Medium', 'APP-37 · In Review · Medium', 'APP-52 · To Do · Low']);
  await expect(rows.nth(0)).toHaveClass(/tb-overdue/);
  await expect(rows.nth(1)).toHaveClass(/tb-today/); // the whole day: a due date has no time
  await expect(rows.nth(3)).toHaveClass(/tb-none/);
  await expect(box.locator('.w-sub')).toHaveText('1 overdue');
  await expect(box.locator('button')).toHaveCount(0); // opening is off by default
});

test('a tap sends the key only, with the option on', async ({ page }) => {
  const box = await show(page, config({ openIssue: true }));
  await box.getByRole('button', { name: /Write the release notes/ }).click();
  await expect(page.locator('#toast')).toContainText('Opening on the PC');
  expect((await page.evaluate(() => window.jiraCalls)).filter((c) => c.startsWith('POST'))).toEqual(['POST /jira/open?widget=one%2Ftb&key=SHOP-124&list=demo']);
});

test("Trello's own option does not make issues open", async ({ page }) => {
  const box = await show(page, config({ open: true }));
  await expect(box.locator('.tb-row')).toHaveCount(4);
  await expect(box.locator('button')).toHaveCount(0);
});

for (const [name, body, language, text] of [
  ['Jira is off', { enabled: false, canOpen: false, snapshot: { connected: false, issues: [] } }, 'en', 'Turn on Jira in Settings › General'],
  ['the token was refused', { enabled: true, snapshot: { connected: false, errorKind: 'refused', issues: [] } }, 'de', 'Jira hat das Token abgelehnt'],
  ['something is missing', { enabled: true, snapshot: { connected: false, errorKind: 'setup', issues: [] } }, 'en', 'Enter the site, the email and the token'],
  ['Jira does not answer', { enabled: true, snapshot: { connected: false, errorKind: 'failed', issues: [] } }, 'en', 'Jira does not answer'],
  ['nothing is left to do', { enabled: true, snapshot: { connected: true, errorKind: null, issues: [] } }, 'en', 'No tasks'],
]) {
  test('the widget says it when ' + name, async ({ page }) => {
    const box = await show(page, config({}, language), { body });
    await expect(box.locator('.empty')).toContainText(text);
  });
}

test('the settings card keeps the token write-only and saves the account', async ({ page }) => {
  await page.goto('/settings/');
  await page.waitForFunction(() => typeof cfg === 'object' && cfg && typeof renderJira === 'function');
  expect(await page.evaluate(() => cfg.jira)).toEqual({ enabled: false, scoped: true });
  await page.evaluate(() => { cfg.jira = { enabled: true, site: 'https://example.atlassian.net', email: 'me@example.com', tokenSet: true, scoped: true }; renderJira(); });
  await expect(page.locator('#jiraToken')).toHaveValue('');
  await expect(page.locator('#jiraToken')).toHaveAttribute('placeholder', '••••••••');
  const type = (id, v) => page.locator(id).evaluate((el, x) => { el.value = x; el.dispatchEvent(new Event('input', { bubbles: true })); }, v);
  await type('#jiraSite', 'https://other.atlassian.net');
  await type('#jiraToken', 'typed-token');
  expect(await page.evaluate(() => [cfg.jira.site, cfg.jira.token])).toEqual(['https://other.atlassian.net', 'typed-token']);
  await type('#jiraToken', '');
  expect(await page.evaluate(() => 'token' in cfg.jira)).toBe(false); // the stored one stays
  await page.locator('#jiraTokenRemove').evaluate((b) => b.click());
  expect(await page.evaluate(() => cfg.jira.token)).toBe('');
});
