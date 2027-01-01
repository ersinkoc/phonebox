// The shipped panel still targets Chromium 80. Check a fresh optional build so CI
// catches a broken transform even when there is no dist/ in the checkout.
const { test, expect } = require('@playwright/test');
const { execFileSync } = require('child_process');
const acorn = require('acorn');
const fs = require('fs');
const path = require('path');

const root = path.resolve(__dirname, '../..');
const www = path.join(root, 'android/app/src/main/assets/www');
const legacy = path.join(root, 'dist/www-legacy');

test.beforeAll(() => {
  test.setTimeout(120_000); // npx may need to download esbuild the first time
  execFileSync('bash', ['scripts/build-legacy-panel.sh'], { cwd: root });
});

test('the legacy panel parses as ES2018 and keeps every import and non-script asset', () => {
  // compat.js runs as a classic script even in a checkout with no build step.
  acorn.parse(fs.readFileSync(path.join(www, 'compat.js'), 'utf8'), { ecmaVersion: 2018 });
  const files = dir => fs.readdirSync(dir, { recursive: true }).sort();
  const inputs = files(www);
  expect(files(legacy)).toEqual(inputs);
  const imports = (file, ecmaVersion) => {
    const src = fs.readFileSync(file, 'utf8');
    const ast = acorn.parse(src, { ecmaVersion, sourceType: 'module', sourceFile: file });
    return ast.body.filter(node => node.source).map(node => node.source.value);
  };
  for (const name of inputs) {
    const src = path.join(www, name), out = path.join(legacy, name);
    if (name.endsWith('.js')) {
      expect(imports(out, 2018), name).toEqual(imports(src, 'latest'));
    } else if (fs.statSync(src).isFile()) {
      expect(fs.readFileSync(out).equals(fs.readFileSync(src)), name).toBe(true);
    }
  }
});

function removeModernAPIs() {
  delete window.ResizeObserver;
  delete window.globalThis;
  delete window.queueMicrotask;
  delete String.prototype.matchAll;
  delete String.prototype.at;
  delete String.prototype.replaceAll;
  delete Array.prototype.at;
  delete Object.fromEntries;
  delete Promise.allSettled;
  delete Promise.any;
  delete window.AggregateError;
  delete Element.prototype.animate;
  delete Element.prototype.replaceChildren;
}

test('compat leaves native browser APIs alone', async ({ page }) => {
  const snapshot = () => {
    const current = [ResizeObserver, globalThis, queueMicrotask, String.prototype.matchAll, String.prototype.at,
      Object.fromEntries, Promise.allSettled, Promise.any, Element.prototype.animate];
    if (!window.originals) window.originals = current;
    return current.every((value, i) => value === window.originals[i]);
  };
  await page.evaluate(snapshot);
  await page.addScriptTag({ path: path.join(www, 'compat.js') });
  expect(await page.evaluate(snapshot)).toBe(true);
});

test('missing APIs still resize widgets, read matches and settle transitions and promises', async ({ page }) => {
  await page.evaluate(removeModernAPIs);
  await page.addScriptTag({ path: path.join(legacy, 'compat.js') });
  const result = await page.evaluate(async () => {
    const re = /(ab)/g;
    re.lastIndex = 1;
    const matches = [...'abab'.matchAll(re)].map(m => [m[1], m.index]);
    const obj = Object.fromEntries(new Map([['__proto__', 5], ['key', 'value']]));
    const events = [];
    const el = document.createElement('div');
    const a = el.animate([]), b = el.animate([]);
    a.pause();
    a.onfinish = () => events.push('finish');
    b.onfinish = () => events.push('unexpected');
    b.oncancel = () => events.push('cancel');
    b.cancel();
    queueMicrotask(() => events.push('queued'));
    events.push('sync');
    await a.finished;
    events.push('done');
    const width = await new Promise(resolve => {
      const observer = new ResizeObserver(([entry]) => {
        if (entry.contentRect.width === 30) el.style.width = '50px';
        else { observer.disconnect(); resolve(entry.contentRect.width); }
      });
      el.style.cssText = 'height:10px;width:30px';
      document.body.append(el);
      observer.observe(el);
    });
    return {
      matches, lastIndex: re.lastIndex, empty: [...'🌍'.matchAll(/(?:)/gu)].map(m => m.index),
      at: 'abc'.at(-2), proto: obj.__proto__, value: obj.key, events, width,
      settled: await Promise.allSettled([1, Promise.reject('failed')]),
      first: await Promise.any(new Set([Promise.reject(1), 2])),
      failed: await Promise.any([Promise.reject(1), Promise.reject(2)]).catch(e => [e.name, e.errors]),
      emptyAny: await Promise.any([]).catch(e => e.errors),
    };
  });
  expect(result).toEqual({
    matches: [['ab', 2]], lastIndex: 1, empty: [0, 2], at: 'b', proto: 5, value: 'value',
    events: ['cancel', 'sync', 'finish', 'queued', 'done'], width: 50,
    settled: [{ status: 'fulfilled', value: 1 }, { status: 'rejected', reason: 'failed' }],
    first: 2, failed: ['AggregateError', [1, 2]], emptyAny: [],
  });
});

test('the legacy browser panel reaches pairing and renders a widget without the newer APIs', async ({ page }) => {
  const errors = [];
  page.on('pageerror', e => errors.push(e.message));
  await page.addInitScript(removeModernAPIs);
  await page.addInitScript(() => {
    // Make index.html's Chromium 80 probe fail, as on Safari 12.
    window.Function = new Proxy(window.Function, {
      construct(target, args) {
        if (String(args[0]).includes('?.')) throw new SyntaxError("Unexpected token '?'");
        return Reflect.construct(target, args);
      },
    });
    const supports = CSS.supports.bind(CSS);
    CSS.supports = (...args) => !args.join(' ').includes('cqw') && supports(...args);
  });
  await page.route('**/panel/**', route => {
    const file = new URL(route.request().url()).pathname.slice('/panel/'.length) || 'index.html';
    return route.fulfill({ path: path.join(legacy, file) });
  });
  let paired = false;
  await page.route('**/agent/api/**', route => {
    const endpoint = new URL(route.request().url()).pathname.slice('/agent/api'.length);
    if (endpoint === '/browser/session' && !paired) return route.fulfill({ status: 401 });
    if (endpoint === '/pair/browser') paired = route.request().postDataJSON().code === 'ABCD-EFGH';
    if (endpoint === '/state') return route.fulfill({ json: { ts: Date.now() } });
    if (endpoint === '/config') return route.fulfill({ json: { version: '1', config: {
      night: { enabled: false }, pages: [{ id: 'legacy', title: 'Desk', enabled: true,
        widgets: [{ id: 'time', type: 'clock', x: 0, y: 0, w: 6, h: 6, options: {} }] }],
    } } });
    return route.fulfill({ json: {} });
  });
  await page.goto('/panel/');
  await expect(page.locator('#browserPair')).toBeVisible();
  await expect(page.locator('#webviewWarn')).toBeHidden();
  await page.locator('#bpCode').fill('ABCD-EFGH');
  await page.locator('#browserPair button[type="submit"]').click();
  await expect(page.locator('#browserPair')).toHaveCount(0);
  expect(paired).toBe(true);
  await expect(page.locator('[data-id="legacy"] .w-clock')).toBeVisible();
  await expect(page.locator('#jsfail')).toBeHidden();
  expect(await page.evaluate(() => window.__pbUp)).toBe(true);
  expect(errors).toEqual([]);
});
