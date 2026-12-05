const { test, expect } = require('@playwright/test');
const PAGES = [{ id: 'gh', title: 'GitHub', icon: '', enabled: true, widgets: [{ id: 'g', type: 'github', x: 0, y: 0, w: 12, h: 8 }] }];
async function open(page) {
  await page.goto('/panel/');
  await page.evaluate((pages) => {
    const cfg = JSON.parse(localStorage.getItem('pb-demo-config') || 'null') || {};
    localStorage.setItem('pb-demo-config', JSON.stringify({ ...cfg, pages, rules: [], shortcuts: cfg.shortcuts || [] }));
  }, PAGES);
  await page.reload();
  await expect(page.locator('.gh-pr .rp').first()).toBeVisible();
  await page.evaluate(() => {
    window.__githubRequests = [];
    const fetchDemo = window.fetch;
    window.fetch = (input, init) => {
      const url = new URL(typeof input === 'string' ? input : input.url, location.href);
      if (url.pathname.endsWith('/api/github/open')) window.__githubRequests.push([url.searchParams.get('repo'), url.searchParams.get('number')]);
      return fetchDemo(input, init);
    };
  });
}
test('pull requests open on the computer from a browser panel', async ({ page }) => {
  await open(page);
  await page.locator('.gh-pr', { hasText: 'api#412' }).click();
  await page.locator('.gh-pr', { hasText: 'web#1281' }).click();
  await expect.poll(() => page.evaluate(() => window.__githubRequests.length)).toBe(2);
  expect(await page.evaluate(() => window.__githubRequests)).toEqual([['acme/api', '412'], ['acme/web', '1281']]);
});
test('a pull request row can be opened from the keyboard', async ({ page }) => {
  await open(page);
  const row = page.locator('.gh-pr', { hasText: 'api#412' });
  await expect(row).toHaveAttribute('role', 'button');
  await row.focus();
  await page.keyboard.press('Enter');
  await page.keyboard.press(' ');
  await expect.poll(() => page.evaluate(() => window.__githubRequests.length)).toBe(2);
});
