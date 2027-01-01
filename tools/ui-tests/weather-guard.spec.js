const fs = require('fs');
const path = require('path');
const { test, expect } = require('@playwright/test');

// The real Open-Meteo turned the CI machines away three times (429), and each time a spec that allows no console errors
// failed for it. Such a spec answers the weather itself: fakeWeather in weather.js, or a route of its own.
test('a spec that counts console errors does not ask the real weather', () => {
  const asks = fs.readdirSync(__dirname).filter((f) => f.endsWith('.spec.js')).filter((f) => {
    const src = fs.readFileSync(path.join(__dirname, f), 'utf8');
    return /\.type\(\) === 'error'/.test(src) && !/fakeWeather\(|open-meteo/.test(src);
  });
  expect(asks, "add test.beforeEach(({ page }) => fakeWeather(page)) from './weather'").toEqual([]);
});
