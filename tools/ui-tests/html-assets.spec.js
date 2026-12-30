const { test, expect } = require('@playwright/test');

const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=', 'base64');
const id = 'a'.repeat(64);

test('Settings uploads images separately and inserts a filename at the cursor', async ({ page }) => {
  await page.goto('/settings/#pages');
  await page.waitForFunction(() => typeof cfg === 'object' && cfg && widgetDef('html'));
  await page.evaluate(() => {
    const w = window.testCard = { id: 'cat', type: 'html', options: { html: '<div></div>' }, x: 0, y: 0, w: 3, h: 2 };
    curPage().widgets.push(w);
    const field = optionField(w, widgetDef(w.type).options.find(o => o.key === 'html'));
    field.id = 'asset-field';
    document.body.prepend(field);
  });
  await page.evaluate(id => {
    const original = window.fetch;
    window.fetch = (url, init) => url === '/api/settings/html-asset' && init.method === 'POST' && init.body.type === 'image/png'
      ? Promise.resolve(new Response(JSON.stringify({ id }))) : original(url, init);
  }, id);
  const field = page.locator('#asset-field');
  const picker = field.locator('input[type=file]');
  expect((await picker.getAttribute('accept')).split(',')).toEqual(expect.arrayContaining(['image/png', 'image/webp', '.png', '.webp']));
  await picker.setInputFiles([
    { name: 'cat.png', mimeType: 'application/octet-stream', buffer: png },
    { name: 'dog.png', mimeType: 'image/png', buffer: png },
  ]);
  await expect(field.locator('select option')).toHaveCount(2);
  await field.locator('textarea').evaluate(el => el.setSelectionRange(5, 5));
  await field.getByRole('button', { name: '+ <img>' }).click();
  expect(await page.evaluate(() => window.testCard.options)).toEqual({
    assets: { 'cat.png': id, 'dog.png': id }, html: '<div><img data-pb-asset="cat.png" alt=""></div>',
  });
  await page.evaluate(() => forgetDeckPics());
  await field.locator('select').dispatchEvent('change');
  await expect(field.locator('img')).toHaveAttribute('src', '/api/settings/html-asset/' + id);
  await field.getByRole('button', { name: 'Remove' }).click();
  expect(await page.evaluate(() => window.testCard.options.assets)).toEqual({ 'dog.png': id });
});

test('sandboxed images load on demand and survive a fresh panel load without another transfer', async ({ page }) => {
  const requests = [];
  await page.route('**/widget/**/asset/*', route => {
    requests.push(new URL(route.request().url()).pathname);
    return route.fulfill({ contentType: 'image/png', body: png, headers: { 'Cache-Control': 'no-store' } });
  });
  await page.addInitScript(id => {
    if (window !== top) return;
    id = sessionStorage.getItem('replace') || id;
    const options = { html: '<img data-pb-asset="cat.png">', assets: { 'cat.png': id, 'unused.png': 'b'.repeat(64) } };
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [],
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 'h', type: 'html', x: 0, y: 0, w: 6, h: 4, options }] }] }));
  }, id);
  await page.goto('/panel/');
  const iframe = page.locator('iframe.html-frame');
  await expect(iframe).toHaveAttribute('sandbox', 'allow-scripts');
  for (let i = 0; i < 2; i++) {
    if (i) await page.reload();
    const img = iframe.contentFrame().locator('img');
    await expect(img).toHaveJSProperty('naturalWidth', 1);
    expect(await img.evaluate(async el => (await phonebox.asset('cat.png')) === el.src)).toBe(true);
    expect(await img.evaluate(() => phonebox.asset('../secret.png'))).toBeNull();
  }
  expect(requests).toEqual(['/agent/api/widget/one/h/asset/' + id]);
  await page.evaluate(() => sessionStorage.setItem('replace', 'c'.repeat(64)));
  await page.reload();
  await expect(iframe.contentFrame().locator('img')).toHaveJSProperty('naturalWidth', 1);
  expect(requests).toEqual(['/agent/api/widget/one/h/asset/' + id, '/agent/api/widget/one/h/asset/' + 'c'.repeat(64)]);
});

test('without storage an asset can retry after a failed request and is scoped to the frame', async ({ page }) => {
  let attempts = 0;
  await page.route('**/widget/one/h/asset/*', route => ++attempts === 1 ? route.fulfill({ status: 404 })
    : route.fulfill({ contentType: 'image/png', body: png }));
  await page.addInitScript(id => {
    if (window !== top) return;
    const original = window.fetch;
    let stall = true;
    window.fetch = (url, init) => {
      if (stall && String(url).includes('/widget/one/h/asset/')) {
        stall = false;
        return Promise.resolve({ ok: true, blob: () => new Promise((_, reject) => {
          window.bodyPending = true;
          init.signal.addEventListener('abort', () => reject(new Error('aborted')), { once: true });
        }) });
      }
      return original(url, init);
    };
    Object.defineProperty(window, 'indexedDB', { get() { throw new Error('disabled'); } });
    const widgets = ['h', 'other'].map((name, i) => ({ id: name, type: 'html', x: i * 6, y: 0, w: 6, h: 4,
      options: { html: '<img>', assets: i ? {} : { 'cat.png': id } } }));
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [],
      pages: [{ id: 'one', title: 'One', widgets }] }));
  }, id);
  await page.goto('/panel/');
  await page.clock.install();
  const picture = name => page.locator('[data-wid="' + name + '"] iframe').contentFrame().locator('img');
  expect(await picture('other').evaluate(() => phonebox.asset('cat.png'))).toBeNull();
  await picture('h').evaluate(() => { window.stalled = phonebox.asset('cat.png'); });
  await page.waitForFunction(() => window.bodyPending);
  await page.clock.fastForward(16000);
  expect(await picture('h').evaluate(() => window.stalled)).toBeNull();
  expect(await picture('h').evaluate(() => phonebox.asset('cat.png'))).toBeNull();
  await picture('h').evaluate(async img => { img.src = await phonebox.asset('cat.png'); });
  await expect(picture('h')).toHaveJSProperty('naturalWidth', 1);
  expect(attempts).toBe(2);
});
