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
