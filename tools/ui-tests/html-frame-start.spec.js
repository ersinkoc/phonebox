const { test, expect } = require('@playwright/test');

// Before its document is there a frame is an empty page with the light color scheme. In a dark panel WebView paints such a
// frame solid white, for seconds while the app starts. No desktop Chromium shows that, so this looks at the cause.
test('a Custom HTML frame has the color scheme of an empty page until its own page is there', async ({ page }) => {
  await page.goto('/panel/style.css');
  await page.evaluate(() => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [], display: { idleReturnSec: 0 },
      pages: [{ id: 'p', title: 'P', widgets: [{ id: 'own', type: 'html', x: 0, y: 0, w: 6, h: 6, options: { html: '<p>Hello</p>' } }] }] }));
  });
  await page.addInitScript(() => {
    if (window !== top) return;
    window.atFirst = [];
    new MutationObserver((changes) => {
      for (const { addedNodes } of changes) for (const node of addedNodes) {
        const frame = node.matches?.('.html-frame') ? node : node.querySelector?.('.html-frame');
        if (frame) window.atFirst.push(getComputedStyle(frame).colorScheme);
      }
    }).observe(document, { childList: true, subtree: true });
  });
  await page.goto('/panel/');
  await expect(page.frameLocator('.html-frame').getByText('Hello')).toBeVisible();
  expect(await page.evaluate(() => window.atFirst)).toEqual(['light']);
  // the page is dark, and only a dark frame lets it be see-through
  await expect(page.locator('.html-frame')).toHaveCSS('color-scheme', 'dark');
});
