const { test, expect } = require('@playwright/test');

async function openWithoutAgent(page) {
  await page.clock.install({ time: new Date('2026-01-01T12:00:00') });
  await page.route('**/demo.js', (route) => route.fulfill({ contentType: 'application/javascript', body: '' }));
  await page.route('**/agent/**', (route) => route.fulfill({ status: 503 }));
  await page.goto('/panel/');
  await page.locator('#travelOffline').click();
  const dialog = page.getByRole('dialog', { name: 'Travel Mode' });
  await expect(dialog).toBeVisible();
  return dialog;
}

test('a panel with no agent saves a repository and an offline task across reloads', async ({ page, context }) => {
  await page.setViewportSize({ width: 360, height: 700 });
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  await openWithoutAgent(page);
  await expect(page.getByRole('link', { name: 'Open Codex Cloud' })).toHaveAttribute('href', 'https://chatgpt.com/codex');
  const repo = page.getByLabel('GitHub repository');
  await repo.fill('https://github.com/Acme/mobile-app.git');
  await repo.press('Enter');
  await expect(page.getByRole('link', { name: 'Edit & push' })).toHaveAttribute('href', 'https://github.dev/Acme/mobile-app');
  await expect(page.getByRole('link', { name: 'Open Codespace' })).toHaveAttribute('href', 'https://codespaces.new/Acme/mobile-app?quickstart=1');
  await expect(page.getByRole('link', { name: 'Pull requests' })).toHaveAttribute('href', 'https://github.com/Acme/mobile-app/pulls');
  await expect(page.getByRole('link', { name: 'Builds & checks' })).toHaveAttribute('href', 'https://github.com/Acme/mobile-app/actions');

  const draft = page.getByLabel('Offline task draft');
  await draft.fill('Fix the layout\nRun its tests.');
  await page.reload();
  await page.locator('#travelOffline').click();
  await expect(repo).toHaveValue('Acme/mobile-app');
  await expect(draft).toHaveValue('Fix the layout\nRun its tests.');
  await page.getByRole('button', { name: 'Copy draft' }).click();
  await expect(page.getByText('Draft copied.')).toBeVisible();
  const copied = await page.evaluate(() => navigator.clipboard.readText());
  expect(copied.replace(/\r\n/g, '\n')).toBe('Fix the layout\nRun its tests.');
  await page.keyboard.press('Escape');
  await expect(page.locator('#travel')).toBeHidden();
  await expect(page.locator('#travelOffline')).toBeFocused();
});

test('Android hands approved destinations to the native browser and rejects a pasted unrelated URL', async ({ page }) => {
  await page.addInitScript(() => {
    window.__phoneboxKey = 'panel-key';
    window.travelLinks = [];
    window.Android = {
      openTravelLink: (...args) => { window.travelLinks.push(args); return true; },
    };
  });
  await openWithoutAgent(page);
  const repo = page.getByLabel('GitHub repository');
  await repo.fill('https://github.com.example.com/owner/repo');
  await repo.press('Enter');
  await expect(repo).toHaveAttribute('aria-invalid', 'true');
  await expect(page.getByRole('link', { name: 'Edit & push' })).toBeHidden();
  await repo.fill('owner/repo');
  await repo.press('Enter');
  await page.getByRole('link', { name: 'Open Codex Cloud' }).click();
  await page.getByRole('link', { name: 'Edit & push' }).click();
  expect(await page.evaluate(() => window.travelLinks)).toEqual([
    ['panel-key', 'codex', ''],
    ['panel-key', 'editor', 'owner/repo'],
  ]);
  await repo.fill('');
  await repo.press('Enter');
  await expect(page.getByRole('link', { name: 'Open Codespace' })).toBeHidden();
  await page.evaluate(() => window.onAndroidBack());
  await expect(page.locator('#travel')).toBeHidden();
});
