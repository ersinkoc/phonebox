// Settings modal cleanup and Wi-Fi pairing deadline checks (#1656 / #1699 follow-ups).
const { test, expect } = require('@playwright/test');

async function open(page) {
  await page.goto('/settings/#pages');
  await expect(page.locator('#pageTabs')).toBeVisible();
}

test('opening templates runs the displaced dialog cleanup (#1656 review note)', async ({ page }) => {
  await open(page);
  const cleaned = await page.evaluate(() => {
    let called = 0;
    onModalClose = () => { called++; };
    openTemplates(null);
    return called;
  });
  expect(cleaned).toBe(1);
});

test('Wi-Fi pairing expiry stops polling even when /api/pair/status is slow (#1699 follow-up)', async ({ page }) => {
  await open(page);
  await page.evaluate(() => {
    window.__statusCalls = 0;
    const real = window.fetch.bind(window);
    window.fetch = (url, init) => {
      const u = String(url);
      if (u === '/api/pair/start') {
        return Promise.resolve(new Response(JSON.stringify({
          enabled: true, pc: 'Desk', qr: '<svg></svg>', appQr: '<svg></svg>', check: '42',
          hosts: ['192.0.2.1'], port: 8767, link: 'phonebox://pair', attempt: 1, claims: 0,
          expiresAt: Date.now() + 900,
        }), { headers: { 'Content-Type': 'application/json' } }));
      }
      if (u === '/api/pair/status') {
        window.__statusCalls++;
        return new Promise(() => {}); // hang longer than the pairing code lives
      }
      return real(url, init);
    };
    pairOverWifi();
  });
  await expect(page.locator('.pair-qr.expired')).toBeVisible({ timeout: 4000 });
  await page.waitForTimeout(1200);
  // only the single initial poll ever ran: no overlapping requests while hung, and none after expiry
  expect(await page.evaluate(() => window.__statusCalls)).toBe(1);
});
