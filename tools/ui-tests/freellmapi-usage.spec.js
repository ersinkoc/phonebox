const { test, expect } = require('@playwright/test');
const { readFile } = require('node:fs/promises');

test('FreeLLMAPI shows exact monthly totals and a reset date without a quota ring', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: {}, rules: [], shortcuts: [], display: { language: 'en', idleReturnSec: 0 },
      codexBar: { providers: ['freellmapi'] },
      pages: [{ id: 'p', title: 'Panel', widgets: [{ id: 'q', type: 'quotas', x: 0, y: 0, w: 12, h: 6 }] }],
    }));
  });
  await page.goto('/panel/');
  await expect(page.locator('.w-quotas')).toHaveCount(1);
  await page.evaluate(async () => {
    const { D, emit } = await import('/panel/main.js');
    const resetsAt = new Date(2027, 0, 1, 12).getTime();
    D.quotas = { providers: [{ id: 'freellmapi', name: 'FreeLLMAPI', plan: '2026-12', limits: [],
      monthlyUsage: { month: '2026-12', resetsAt, tokens: '9007199254740993', requests: '0' } }] };
    emit('quotas');
  });
  const card = page.locator('.w-quotas .q-card');
  await expect(card).toContainText('FreeLLMAPI');
  await expect(card).toContainText('2026-12');
  await expect(card.getByText('9,007,199,254,740,993')).toBeVisible();
  await expect(card.getByText('0', { exact: true })).toBeVisible();
  await expect(card.locator('.q-detail').filter({ hasText: 'Resets' })).toContainText(/(?:Jan 1|1 Jan),? 2027/);
  await expect(card.locator('.q-ring')).toHaveCount(0);
});

test('FreeLLMAPI is an opt-in provider and a stored key can be removed', async ({ page }) => {
  await page.goto('/settings/');
  await page.waitForFunction(() => typeof cfg === 'object' && !!cfg);
  const provider = page.locator('#cb_freellmapi');
  await expect(provider).not.toBeChecked();
  await provider.evaluate((el) => { el.checked = true; el.dispatchEvent(new Event('change')); });
  expect(await page.evaluate(() => cfg.codexBar.providers)).toContain('freellmapi');

  const key = page.locator('#freeLlmApiKey');
  await page.evaluate(() => { cfg.freeLlmApi.apiKeySet = true; renderFreeLlmApiKey(); });
  await expect(key).toHaveValue('');
  await expect(key).toHaveAttribute('placeholder', '••••••••');
  await page.locator('#freeLlmApiKeyRemove').evaluate((el) => el.click());
  expect(await page.evaluate(() => cfg.freeLlmApi.apiKey)).toBeUndefined();
  expect(await page.evaluate(() => save())).toBe(true);
  await expect(key).toHaveAttribute('placeholder', '');
});

test('FreeLLMAPI key drafts stay out of the preview and demo storage', async ({ page }) => {
  await page.goto('/settings/');
  await page.waitForFunction(() => typeof cfg === 'object' && !!cfg);
  await page.locator('#freeLlmApiKey').evaluate((el) => {
    el.value = 'test-only-key-draft';
    el.dispatchEvent(new Event('input'));
  });
  const preview = await page.evaluate(() => {
    let message;
    const frame = appearancePreviewFrame, ready = appearancePreviewReady;
    try {
      appearancePreviewFrame = { contentWindow: { postMessage: (m) => { message = m; } } };
      appearancePreviewReady = true;
      sendPreview();
      return message.config;
    } finally {
      appearancePreviewFrame = frame;
      appearancePreviewReady = ready;
    }
  });
  expect(preview).not.toHaveProperty('freeLlmApi');
  expect(await page.evaluate(() => save())).toBe(true);
  const stored = await page.evaluate(() => JSON.parse(localStorage.getItem('pb-demo-config')).freeLlmApi);
  expect(stored).not.toHaveProperty('apiKey');
  expect(stored.apiKeySet).toBe(true);
  await expect(page.locator('#freeLlmApiKey')).toHaveValue('');
});

test('FreeLLMAPI key drafts stay out of settings JSON and survive unrelated advanced edits', async ({ page }) => {
  await page.goto('/settings/#s/ai/quotas');
  await expect(page.locator('#crumb')).toContainText('AI quotas & CodexBar');
  const key = page.locator('#freeLlmApiKey');
  await key.evaluate((el) => { el.value = 'test-only-draft'; el.dispatchEvent(new Event('input')); });
  await expect(page.locator('#save')).toBeEnabled();
  const editable = await page.locator('#json').inputValue();
  expect(JSON.parse(editable).freeLlmApi).not.toHaveProperty('apiKey');

  const downloaded = page.waitForEvent('download');
  await page.locator('#downloadJson').evaluate((el) => el.click());
  const download = await downloaded;
  const exported = JSON.parse(await readFile(await download.path(), 'utf8'));
  expect(exported.freeLlmApi).not.toHaveProperty('apiKey');

  await page.evaluate(() => {
    const editor = document.getElementById('json');
    const edited = JSON.parse(editor.value);
    edited.night.enabled = !edited.night.enabled;
    editor.value = JSON.stringify(edited);
    document.getElementById('applyJson').click();
  });
  await expect(key).toHaveValue('test-only-draft');
  expect(await page.evaluate(() => save())).toBe(true);
  await expect(key).toHaveValue('');
  await expect(key).toHaveAttribute('placeholder', '••••••••');

  await page.evaluate(() => {
    const editor = document.getElementById('json');
    const edited = JSON.parse(editor.value);
    edited.FreeLlmApi = { ...edited.freeLlmApi, ApiKey: 'test-only-imported-key' };
    delete edited.freeLlmApi;
    editor.value = JSON.stringify(edited);
    document.getElementById('applyJson').click();
  });
  await expect(key).toHaveValue('test-only-imported-key');
  const imported = JSON.parse(await page.locator('#json').inputValue());
  expect(imported).not.toHaveProperty('FreeLlmApi');
  expect(imported.freeLlmApi).not.toHaveProperty('ApiKey');
  await page.locator('#revert').evaluate((el) => el.click());
  await expect(key).toHaveValue('');
  await expect(page.locator('#save')).toBeDisabled();
});
