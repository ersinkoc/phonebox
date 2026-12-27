const { test, expect } = require('@playwright/test');

// The panel's wallpaper layer, against the demo (which passes a config's wallpaperRev through; the picture is mocked).
const PNG = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==', 'base64');

async function show(page, config = {}) {
  await page.goto('/panel/style.css');
  await page.evaluate((config) => {
    localStorage.clear();
    localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, shortcuts: [],
      pages: [{ id: 'p', title: 'P', widgets: [{ id: 'note', type: 'note', x: 0, y: 0, w: 6, h: 6, options: { text: 'Wallpaper sample' } }] }],
      ...config, display: { idleReturnSec: 0, ...(config.display || {}) } }));
  }, config);
  await page.goto('/panel/');
  await expect(page.locator(config.pages ? '.w' : '.w-note').first()).toBeVisible();
}

test('without a wallpaper there is no layer and the album glow stays', async ({ page }) => {
  await show(page);
  await expect(page.locator('#wallpaper')).toHaveCount(0);
  await expect(page.locator('body')).not.toHaveClass(/has-wallpaper/);
});

test('a wallpaper is drawn behind the pages with its revision, darkening and blur', async ({ page }) => {
  const asked = [];
  await page.route('**/agent/api/wallpaper*', (route) => { asked.push(route.request().url()); route.fulfill({ body: PNG, contentType: 'image/png' }); });
  // a revision past 2^53: as a JavaScript number its last digits would be lost and two pictures could share a URL
  await show(page, { wallpaperRev: '9019088123725100162', display: { wallpaper: { dim: 60, blur: 4 } } });
  const layer = page.locator('#wallpaper');
  await expect(layer).toHaveCount(1);
  await expect(page.locator('body')).toHaveClass(/has-wallpaper/);
  await expect.poll(() => layer.evaluate((el) => el.style.backgroundImage)).toContain('/agent/api/wallpaper?v=9019088123725100162');
  expect(await layer.evaluate((el) => el.style.getPropertyValue('--wp-dim'))).toBe('0.6');
  expect(await layer.evaluate((el) => el.style.getPropertyValue('--wp-blur'))).toBe('4px');
  await expect.poll(() => asked.length).toBeGreaterThan(0);
  // the layer sits under the pages and takes no taps
  expect(await layer.evaluate((el) => getComputedStyle(el).pointerEvents)).toBe('none');
});

test('a folder wallpaper changes to another image each hour', async ({ page }) => {
  await page.clock.install();
  await page.route('**/agent/api/wallpaper*', (route) => route.fulfill({ body: PNG, contentType: 'image/png' }));
  await show(page, { wallpaperRev: 'folder', wallpaperFolder: [
    { id: 'first.png', rev: 'first' }, { id: 'second.png', rev: 'second' },
  ] });
  const layer = page.locator('#wallpaper');
  await expect.poll(() => layer.evaluate(el => el.style.backgroundImage)).toContain('file=');
  const before = await layer.evaluate(el => new URL(el.style.backgroundImage.slice(5, -2), location.href).searchParams.get('file'));
  await page.clock.fastForward(60 * 60 * 1000);
  await expect.poll(() => layer.evaluate(el => new URL(el.style.backgroundImage.slice(5, -2), location.href).searchParams.get('file'))).toBe(before === 'first.png' ? 'second.png' : 'first.png');
});

test('out-of-range darkening and blur are clamped', async ({ page }) => {
  await page.route('**/agent/api/wallpaper*', (route) => route.fulfill({ body: PNG, contentType: 'image/png' }));
  await show(page, { wallpaperRev: '1', display: { wallpaper: { dim: 500, blur: -3 } } });
  const layer = page.locator('#wallpaper');
  await expect(layer).toHaveCount(1);
  expect(await layer.evaluate((el) => el.style.getPropertyValue('--wp-dim'))).toBe('0.9');
  expect(await layer.evaluate((el) => el.style.getPropertyValue('--wp-blur'))).toBe('0px');
});

test('the settings live preview shows the wallpaper with the darkening being edited', async ({ page }) => {
  // the demo has no picture: the preview's CSS loads it over the network, the settings page through the demo's fetch
  await page.route('**/api/wallpaper*', (route) => route.fulfill({ body: PNG, contentType: 'image/png' }));
  await page.goto('/settings/#general');
  await expect(page.locator('#save')).toBeVisible();
  await page.evaluate((b64) => {
    const original = window.fetch;
    const bytes = Uint8Array.from(atob(b64), (c) => c.charCodeAt(0));
    window.fetch = (url, options) => String(url).startsWith('/api/wallpaper')
      ? Promise.resolve(new Response(bytes, { headers: { 'Content-Type': 'image/png' } })) : original(url, options);
    return refreshWallpaper();
  }, PNG.toString('base64'));
  await expect(page.locator('#wallpaperPreview')).toHaveAttribute('src', /^blob:/);
  await page.locator('#appearanceSettings').getByRole('button', { name: 'Show live appearance preview', exact: true }).click();
  const frame = page.frameLocator('iframe[title="Live appearance preview"]');
  await expect(frame.locator('#wallpaper')).toHaveCount(1);
  await page.locator('[data-bind="display.wallpaper.dim"]').fill('20');
  await page.locator('[data-bind="display.wallpaper.dim"]').dispatchEvent('input');
  await expect.poll(() => frame.locator('#wallpaper').evaluate((el) => el.style.getPropertyValue('--wp-dim'))).toBe('0.2');
});

// #1266: the phone started before it could reach the computer, so the first load of the picture failed. The panel
// tries again rather than staying black until the picture changes.
test('a wallpaper that could not be loaded at first is loaded again later', async ({ page }) => {
  await page.clock.install();
  let fail = true, asked = 0;
  await page.route('**/agent/api/wallpaper*', (route) => {
    asked++;
    return fail ? route.abort('internetdisconnected') : route.fulfill({ body: PNG, contentType: 'image/png' });
  });
  await show(page, { wallpaperRev: '42' });
  const layer = page.locator('#wallpaper');
  await expect(layer).toHaveCount(1);
  await expect.poll(() => asked).toBeGreaterThan(0);
  expect(await layer.evaluate((el) => el.style.backgroundImage)).toBe('');
  fail = false;
  // step the clock until the retry has loaded it: the failed load's handler may arm the 5 s retry a moment later
  for (let t = 0; t < 30_000 && !(await layer.evaluate((el) => el.style.backgroundImage)); t += 1000) {
    await page.clock.fastForward(1000);
    await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => r())));
  }
  expect(await layer.evaluate((el) => el.style.backgroundImage)).toContain('/agent/api/wallpaper?v=42');
});

test('going back to the picture on screen drops a load still on its way', async ({ page }) => {
  // the browser keeps 250 entries unless told otherwise, and the panel's scripts alone come close to that
  await page.addInitScript(() => performance.setResourceTimingBufferSize(2000));
  let hold = null;
  await page.route('**/agent/api/wallpaper*', (route) => {
    if (route.request().url().includes('v=2')) { hold = route; return; } // Y never answers until released
    return route.fulfill({ body: PNG, contentType: 'image/png' });
  });
  await show(page, { wallpaperRev: '1' });
  const layer = page.locator('#wallpaper');
  await expect.poll(() => layer.evaluate((el) => el.style.backgroundImage)).toContain('v=1');
  await page.evaluate(async () => {
    const m = await import('/panel/main.js');
    m.cfg.wallpaperRev = '2'; m.applyDisplay();
    m.cfg.wallpaperRev = '1'; m.applyDisplay();
  });
  await expect.poll(() => hold !== null).toBe(true);
  await hold.fulfill({ body: PNG, contentType: 'image/png' });
  // the dropped picture has arrived (its resource entry is there) and its load handler has had its turn
  await expect.poll(() => page.evaluate(() => performance.getEntriesByType('resource').some((e) => e.name.includes('wallpaper?v=2')))).toBe(true);
  await page.evaluate(() => new Promise((r) => setTimeout(r, 100)));
  expect(await layer.evaluate((el) => el.style.backgroundImage)).toContain('v=1');
});

test('the crop places and zooms the wallpaper, and the zoom leaves the blur as it is', async ({ page }) => {
  await page.route('**/agent/api/wallpaper*', (route) => route.fulfill({ body: PNG, contentType: 'image/png' }));
  await show(page, { wallpaperRev: '1', display: { wallpaper: { blur: 6, cropX: 20, cropY: 500, cropZoom: 200 } } });
  expect(await page.locator('#wallpaper').evaluate((n) => { const s = getComputedStyle(n); return [s.backgroundPosition, s.backgroundSize, s.transform, s.filter]; }))
    .toEqual(['20% 100%', 'cover', 'matrix(2, 0, 0, 2, 0, 0)', 'blur(3px)']);
});

test('settings: clicking the wallpaper thumbnail opens the crop; Revert and another picture undo it', async ({ page }) => {
  await page.goto('/settings/#general');
  await expect(page.locator('#save')).toBeVisible();
  await expect(page.locator('#wallpaperCrop')).toBeHidden(); // no wallpaper yet
  await page.evaluate(() => {
    const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="1200" height="400"><rect width="1200" height="400" fill="teal"/></svg>';
    const original = window.fetch;
    window.fetch = async (url, options) => String(url).startsWith('/api/wallpaper') ? new Response(new Blob([svg], { type: 'image/svg+xml' }))
      : String(url) === '/api/settings/wallpaper' ? Response.json({}) : original(url, options);
    return refreshWallpaper();
  });
  const zoomIn = async () => {
    await page.locator('#wallpaperCrop').click();
    await page.locator('#modalBody input[type="range"]').fill('200');
    await page.locator('#picCrop').press('ArrowLeft');
    await page.locator('#picCropApply').click();
  };
  const zoom = () => page.evaluate(() => cfg.display.wallpaper.cropZoom ?? 100);
  const thumb = () => page.locator('#wallpaperPreview').evaluate((n) => n.style.transform);
  await zoomIn();
  expect(await zoom()).toBe(200);
  expect(await page.evaluate(() => cfg.display.wallpaper.cropX)).toBeLessThan(50);
  expect(await thumb()).toBe('scale(2)');
  await page.locator('#revert').click();
  expect(await zoom()).toBe(100);
  expect(await thumb()).toBe('scale(1)');
  await zoomIn();
  await page.locator('#wallpaperFile').setInputFiles({ name: 'new.png', mimeType: 'image/png', buffer: PNG });
  await expect.poll(zoom).toBe(100);
  await expect.poll(thumb).toBe('scale(1)');
});

test('settings: choosing a folder sends all its files to the folder upload endpoint', async ({ page }, testInfo) => {
  await page.goto('/settings/#general');
  await expect(page.locator('#save')).toBeVisible();
  await page.evaluate((b64) => {
    window.__folderUploads = [];
    const bytes = Uint8Array.from(atob(b64), (c) => c.charCodeAt(0));
    const original = window.fetch;
    window.fetch = async (url, options = {}) => {
      if (String(url) === '/api/settings/wallpaper-folder') {
        window.__folderUploads.push({ method: options.method, files: [...options.body.values()].map((f) => f.name) });
        return Response.json({ version: 'folder-saved' });
      }
      if (String(url).startsWith('/api/wallpaper')) return new Response(bytes, { headers: { 'Content-Type': 'image/png' } });
      return original(url, options);
    };
    return refreshWallpaper();
  }, PNG.toString('base64'));
  await expect(page.locator('#wallpaperFolderFile')).toHaveAttribute('webkitdirectory', '');
  const chooserPromise = page.waitForEvent('filechooser');
  await page.locator('#wallpaperFolderUpload').click();
  const chooser = await chooserPromise;
  expect(chooser.isMultiple()).toBe(true);
  const fs = require('node:fs/promises');
  const folder = testInfo.outputPath('wallpapers');
  await fs.mkdir(folder, { recursive: true });
  for (const name of ['one.png', 'two.jpg']) await fs.writeFile(testInfo.outputPath('wallpapers', name), PNG);
  await chooser.setFiles(folder);
  await expect.poll(() => page.evaluate(() => window.__folderUploads.length)).toBe(1);
  expect(await page.evaluate(() => window.__folderUploads[0])).toEqual({ method: 'POST', files: ['one.png', 'two.jpg'] });
});

// The panel's picture reaches past the screen by twice the blur: the crop dialog must show the same part of it.
test('settings: the crop dialog frames a blurred wallpaper like the panel does', async ({ page }) => {
  await page.route('**/agent/api/wallpaper*', (route) => route.fulfill({ body: PNG, contentType: 'image/png' }));
  const wallpaper = { dim: 45, blur: 20, cropX: 0, cropY: 50, cropZoom: 200 };
  // where the picture's box is on the screen, in parts of the screen's size
  const box = (img, frame) => img.evaluate((n, sel) => {
    const b = n.getBoundingClientRect(), f = sel ? document.querySelector(sel).getBoundingClientRect() : { left: 0, top: 0, width: innerWidth, height: innerHeight };
    return [(b.left - f.left) / f.width, (b.top - f.top) / f.height, b.width / f.width, b.height / f.height];
  }, frame);
  await page.setViewportSize({ width: 780, height: 360 });
  await show(page, { wallpaperRev: '1', display: { wallpaper } });
  const panel = await box(page.locator('#wallpaper'), null);
  await page.setViewportSize({ width: 1280, height: 900 });
  await page.goto('/settings/#general');
  await expect(page.locator('#save')).toBeVisible();
  await page.evaluate((b64) => {
    const bytes = Uint8Array.from(atob(b64), (c) => c.charCodeAt(0));
    const original = window.fetch;
    window.fetch = async (url, options) => String(url).startsWith('/api/wallpaper') ? new Response(new Blob([bytes], { type: 'image/png' })) : original(url, options);
    previewPhones = []; // the frame stands for the 780 x 360 phone above
    return refreshWallpaper();
  }, PNG.toString('base64'));
  await page.locator('#wallpaperCrop').click();
  // the dialog opens with a short zoom animation
  await page.locator('.modal-box').evaluate((n) => Promise.all(n.getAnimations().map((a) => a.finished)));
  const dialog = await box(page.locator('#picCrop img'), '#picCrop');
  panel.forEach((v, i) => expect(dialog[i]).toBeCloseTo(v, 2));
});

for (const [name, left, right, ink] of [
  ['light', '#fff', '#fff', 'black'],
  ['dark', '#111', '#111', 'white'],
  ['split', '#111', '#fff', 'black'],
]) test('wallpaper contrast on ' + name + ' backgrounds', async ({ page }) => {
  await page.route('**/agent/api/wallpaper*', route => route.fulfill({
    contentType:'image/svg+xml',
    body:'<svg xmlns="http://www.w3.org/2000/svg" width="800" height="400"><rect width="400" height="400" fill="'+left+'"/><rect x="400" width="400" height="400" fill="'+right+'"/></svg>'
  }));
  await show(page, { wallpaperRev: name, display: {appearance:{style:'glass'}, wallpaper:{dim: 45}},
    pages:[{id:'p',title:'Shortcuts',widgets:[{id:'keys',type:'shortcuts',x:0,y:0,w:12,h:6,options:{}}]}],
    shortcuts:[{id:'calc',label:'Calculator',cmd:'calc.exe'}] });
  await expect(page.locator('body')).toHaveAttribute('data-wall-ink',ink);
  await expect(page.locator('.k-label').first()).toHaveCSS('color',ink==='black'?'rgb(0, 0, 0)':'rgb(255, 255, 255)');
  if(name==='split') expect(await page.evaluate(()=>document.body.style.getPropertyValue('--wall-guard'))).not.toBe('transparent');
});

test('only the five home meters have a hairline outline', async ({page}) => {
  const stats = ['cpu','cputemp','gpu','ram','net'].map((metric,i)=>({
    id:'home-'+metric, type:metric==='gpu'?'gpu':'stat', x:[0,2,4,8,10][i], y:4, w:i===2?4:2, h:2, options:{metric}
  }));
  await show(page,{display:{appearance:{style:'glass'}},pages:[
    {id:'home',title:'Home',widgets:[{id:'clock',type:'clock',x:0,y:0,w:6,h:4,options:{}},
      {id:'media',type:'media',x:6,y:0,w:6,h:4,options:{}},...stats]},
    {id:'system',title:'System',widgets:stats}
  ]});
  await expect(page.locator('.home-meter')).toHaveCount(5);
  const widths = await page.locator('.grid > .w').evaluateAll(nodes=>nodes.map(n=>getComputedStyle(n).outlineWidth));
  expect(widths.filter(w=>w==='1px')).toHaveLength(5);
  await expect(page.locator('.w-media')).toHaveCSS('outline-style','none');
  await expect(page.locator('.w-media')).not.toHaveClass(/home-meter/);
});

test('settings: oversized wallpaper folders never start a transfer', async ({page}) => {
  await page.goto('/settings/#general');
  await expect(page.locator('#save')).toBeVisible();
  const requests = await page.evaluate(async () => {
    let count=0;
    const original=window.fetch;
    window.fetch=(url,options)=>{
      if(String(url).includes('wallpaper-folder')) count++;
      return original(url,options);
    };
    const image={ name:'image.jpg', size:4*1024*1024 };
    await sendWallpaperFolder(Array(7).fill(image));
    await sendWallpaperFolder([{...image, size:image.size+1}]);
    await sendWallpaperFolder(Array(101).fill({...image,size:10}));
    return count;
  });
  expect(requests).toBe(0);
});

test('folder upload resizes large images without changing the originals', async ({page}) => {
  await page.goto('/settings/#general');
  await expect(page.locator('#save')).toBeVisible();
  const result = await page.evaluate(async () => {
    const canvas = document.createElement('canvas');
    canvas.width = 3600;
    canvas.height = 1800;
    const png = await new Promise(resolve => canvas.toBlob(resolve));
    const original = new File([png, new Uint8Array(5 * 1024 * 1024)], 'big.png', {type:'image/png'});
    const fetchOriginal = window.fetch;
    let sizes;
    window.fetch = async (url, opts) => {
      if (!String(url).includes('wallpaper-folder')) return fetchOriginal(url, opts);
      const files = opts.body.getAll('files');
      const photo = await createImageBitmap(files[0]);
      sizes = [files.length, photo.width, photo.height, files.every(f => f.size <= 4 * 1024 * 1024),
        files.reduce((sum,f) => sum + f.size, 0) <= 24 * 1024 * 1024];
      photo.close();
      return new Response('{}');
    };
    await sendWallpaperFolder(Array.from({length:5}, () => new File([original], 'big.png', {type:'image/png'})));
    return [sizes, original.size > 4 * 1024 * 1024];
  });
  expect(result).toEqual([[5,2880,1440,true,true], true]);
});

test('wallpaper gallery shows the current and next photos and opens a keyboard preview', async ({page}) => {
  await page.route('**/api/wallpaper?file=*', route => route.fulfill({body:PNG,contentType:'image/png'}));
  await page.goto('/settings/#general');
  await expect(page.locator('#save')).toBeVisible();
  await page.evaluate(() => {
    const original = window.fetch;
    window.fetch = async (url, options) => url === '/api/settings/wallpaper-gallery'
      ? Response.json({ ids:['a.png','b.png','c.png'], current:'b.png', next:'c.png', changeAt:Date.now()+300000 })
      : original(url, options);
    return refreshWallpaper();
  });
  const photos = page.locator('#wallPhotos button');
  await expect(photos).toHaveCount(3);
  await expect(photos.nth(1)).toHaveText('Now');
  await expect(photos.nth(2)).toHaveText('Next');
  await photos.nth(1).click();
  await expect(page.locator('#wallViewer')).toBeVisible();
  await page.keyboard.press('ArrowRight');
  await expect(page.locator('#wallFull')).toHaveAttribute('src', /c\.png$/);
  await page.keyboard.press('Escape');
  await expect(page.locator('#wallViewer')).toBeHidden();
});
