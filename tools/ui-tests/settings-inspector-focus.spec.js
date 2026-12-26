const { test, expect } = require('@playwright/test');

async function openInspector(page, type, options) {
  await page.setViewportSize({ width: 1280, height: 860 });
  await page.goto('/panel/style.css');
  await page.evaluate(({ type, options }) => localStorage.setItem('pb-demo-config', JSON.stringify({
    display: { language: 'en' }, rules: [], shortcuts: [],
    pages: [{ id: 'focus', title: 'Focus', enabled: true, widgets: [
      { id: 'test', type, x: 0, y: 0, w: 6, h: 4, options },
    ] }],
  })), { type, options });
  await page.goto('/settings/#pages');
  await expect(page.locator('#ver')).toHaveText(/^v\d/);
  await page.waitForFunction(() => cfg?.pages?.[0]?.id === 'focus');
  await page.evaluate(() => {
    selWidget = 0;
    renderInspector();
    window.reportedInfo = { os: 'windows' };
    const read = window.fetch;
    window.fetch = async (url, ...args) => {
      const response = await read(url, ...args);
      if (url !== '/api/info') return response;
      return Response.json({ ...await response.json(), ...window.reportedInfo });
    };
  });
  return page.locator('#inspector');
}

const reportInfo = (page, os, sensors = {}) => page.evaluate(async info => {
  window.reportedInfo = info;
  await loadInfo();
}, { os, sensors });

test('an OS update keeps the text selection and typing in the same widget field', async ({ page }) => {
  const inspector = await openInspector(page, 'batteries', { title: 'My devices' });
  const title = inspector.getByRole('textbox');
  await title.focus();
  await title.evaluate(el => el.setSelectionRange(3, 10, 'backward'));
  await reportInfo(page, 'linux');
  await expect(title).toBeFocused();
  expect(await title.evaluate(el => el.selectionDirection)).toBe('backward');
  await page.keyboard.type('gear');
  await expect(title).toHaveValue('My gear');
});

test('a Linux-only option appearing above a pending numeric edit keeps its value and focus', async ({ page }) => {
  const inspector = await openInspector(page, 'media', { listen: true });
  const silence = inspector.getByRole('checkbox', { name: "Silence the computer's speakers while listening" });
  const width = inspector.getByRole('spinbutton', { name: 'Width' });
  await expect(silence).toHaveCount(0);
  await width.fill('7');
  await reportInfo(page, 'linux');
  await expect(silence).toBeVisible();
  await expect(width).toBeFocused();
  await expect(width).toHaveValue('7');
  expect(await page.evaluate(() => cfg.pages[0].widgets[0].w)).toBe(7);

  // If the focused option goes away, don't land on the next checkbox.
  await silence.focus();
  await reportInfo(page, 'windows');
  await expect(silence).toHaveCount(0);
  await expect(inspector.locator(':focus')).toHaveCount(0);
});

test('an OS update follows the same Smart Stack option without stealing focus from the palette', async ({ page }) => {
  const inspector = await openInspector(page, 'stack', {
    widgets: [{ id: 'player', type: 'media', enabled: true, options: { listen: true } }],
  });
  await inspector.locator('.stack-row').click();
  const skip = inspector.getByRole('checkbox', { name: 'Skip buttons', exact: true });
  const silence = inspector.getByRole('checkbox', { name: "Silence the computer's speakers while listening" });
  await skip.focus();
  await reportInfo(page, 'linux');
  await expect(silence).toBeVisible();
  await expect(skip).toBeFocused();

  const search = page.locator('#palSearch');
  await search.focus();
  await reportInfo(page, 'windows');
  await expect(silence).toHaveCount(0);
  await expect(search).toBeFocused();
});

test('a CPU power permission update on the same OS keeps focus when the hint appears', async ({ page }) => {
  const inspector = await openInspector(page, 'stat', { metric: 'cpupower' });
  await reportInfo(page, 'linux', { rapl: 'available' });
  const width = inspector.getByRole('spinbutton', { name: 'Width' });
  await width.focus();
  await reportInfo(page, 'linux', { rapl: 'permission' });
  const hint = inspector.locator('#linuxRaplHint');
  await expect(hint).toBeVisible();
  await expect(width).toBeFocused();

  await hint.getByRole('button').focus();
  await reportInfo(page, 'linux', { rapl: 'available' });
  await expect(hint).toHaveCount(0);
  await expect(inspector.locator(':focus')).toHaveCount(0);
});
