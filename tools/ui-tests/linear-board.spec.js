// Linear as a source of the Task board widget (docs/LINEAR.md): the demo's made-up issues from /api/linear, and its settings card.
const { test, expect } = require('@playwright/test');

const config = (options = {}, language = 'en') => ({ night: { enabled: false }, rules: [], shortcuts: [], display: { language },
  pages: [{ id: 'one', title: 'One', widgets: [{ id: 'tb', type: 'trello', x: 0, y: 0, w: 6, h: 5, options: { source: 'linear', ...options } }] }] });

async function show(page, cfg, answer) {
  await page.goto('/panel/');
  await page.evaluate((c) => { localStorage.clear(); localStorage.setItem('pb-demo-config', JSON.stringify(c)); }, cfg);
  // records what the panel asks the demo's agent, and can answer /linear itself
  await page.addInitScript((a) => {
    window.linearCalls = [];
    let real = window.fetch;
    Object.defineProperty(window, 'fetch', { configurable: true, get: () => (url, opts) => {
      const u = String(url && url.url || url);
      if (/\/(linear|jira)(\/open)?\?/.test(u)) {
        window.linearCalls.push((opts && opts.method || 'GET') + ' ' + u.slice(u.search(/\/(linear|jira)/)));
        if (a) return Promise.resolve(new Response(JSON.stringify(window.nextAnswer || a), { headers: { 'Content-Type': 'application/json' } }));
      }
      return real(url, opts);
    }, set: (f) => { real = f; } });
  }, answer || null);
  await page.reload();
  return page.locator('.w-trello');
}

test('the issues come with their identifier, status and priority, and a tap does nothing by default', async ({ page }) => {
  const box = await show(page, config());
  const rows = box.locator('.tb-row');
  await expect(rows.locator('.tb-where')).toHaveText(['ENG-81 · In Progress · Urgent', 'ENG-93 · Todo · Medium', 'DES-12 · Backlog']);
  await expect(rows.nth(0)).toHaveClass(/tb-overdue/);
  await expect(rows.nth(1)).toHaveClass(/tb-today/);
  await expect(box.locator('button')).toHaveCount(0);
});

test('a tap sends the identifier only, to Linear\'s own path, with the option on', async ({ page }) => {
  const box = await show(page, config({ openIssue: true }));
  await box.getByRole('button', { name: /Plan the next cycle/ }).click();
  await expect(page.locator('#toast')).toContainText('Opening on the PC');
  const calls = await page.evaluate(() => window.linearCalls);
  expect(calls.filter((c) => c.startsWith('POST'))).toEqual(['POST /linear/open?widget=one%2Ftb&key=ENG-93&list=demo']);
  expect(calls.filter((c) => c.includes('/jira'))).toEqual([]);
});

for (const [name, enabled, errorKind, language, text] of [
  ['Linear is off', false, null, 'en', 'Turn on Linear in Settings › General'],
  ['the key was refused', true, 'refused', 'de', 'Linear hat den API-Schlüssel abgelehnt'],
  ['the key is missing', true, 'setup', 'en', 'Enter an API key in Settings › General › Linear'],
  ['Linear does not answer', true, 'failed', 'en', 'Linear does not answer'],
]) {
  test('the widget says it when ' + name, async ({ page }) => {
    const box = await show(page, config({}, language), { enabled, canOpen: false, snapshot: { connected: false, errorKind, issues: [] } });
    await expect(box.locator('.empty')).toContainText(text);
  });
}

test('the focus stays on an issue while the list is read again, but not on the same identifier of another account', async ({ page }) => {
  await page.clock.install();
  const answer = (list, summary) => ({ enabled: true, canOpen: true, list, snapshot: { connected: true, errorKind: null, updated: 1, issues: [{ key: 'ENG-1', summary, status: 'Todo', priority: null, due: null }] } });
  const box = await show(page, config({ openIssue: true }), answer('first', 'Mine'));
  const issue = box.locator('button.tb-row');
  await expect(issue).toContainText('Mine');
  await issue.focus();
  const next = async (a) => { await page.evaluate((x) => { window.nextAnswer = x; }, a); await page.clock.runFor(65_000); };
  await next(answer('first', 'Mine, renamed'));
  await expect(issue).toContainText('renamed');
  await expect(issue).toBeFocused();
  await next(answer('second', 'Of another workspace'));
  await expect(issue).toContainText('another workspace');
  await expect(issue).not.toBeFocused();
});

test('an empty key from Apply JSON stays a removal without "apiKeySet" too', async ({ page }) => {
  await page.goto('/settings/');
  await page.waitForFunction(() => typeof cfg === 'object' && cfg && typeof renderLinear === 'function');
  expect(await page.evaluate(() => {
    const c = JSON.parse(JSON.stringify(cfg));
    c.linear = { enabled: true, apiKey: '' };
    document.getElementById('json').value = JSON.stringify(c);
    document.getElementById('applyJson').click();
    for (const v of ['typed', '']) { $('linearKey').value = v; $('linearKey').dispatchEvent(new Event('input')); }
    return cfg.linear.apiKey;
  })).toBe('');
});

test('the option to open issues shows for Jira and Linear only, and the key is write-only', async ({ page }) => {
  await page.goto('/settings/');
  await page.waitForFunction(() => typeof cfg === 'object' && cfg && typeof renderLinear === 'function');
  expect(await page.evaluate(() => {
    const d = widgetDef('trello'), o = d.options.find((x) => x.key === 'openIssue');
    return ['trello', 'github', 'todo', 'jira', 'linear'].filter((source) => optionShown({ options: { source } }, d, o));
  })).toEqual(['jira', 'linear']);
  await page.evaluate(() => { cfg.linear = { enabled: true, apiKeySet: true }; renderLinear(); });
  await expect(page.locator('#linearKey')).toHaveValue('');
  await expect(page.locator('#linearKey')).toHaveAttribute('placeholder', '••••••••');
  await page.locator('#linearKeyRemove').evaluate((b) => b.click());
  expect(await page.evaluate(() => cfg.linear.apiKey)).toBe('');
});
