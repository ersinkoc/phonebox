// Fixed Friday evening in Berlin. The browser is still on Friday when the chosen hour falls on Saturday.
const { test, expect } = require('@playwright/test');

function forecast() {
  const hourly = { time: [], cloud_cover: [], precipitation_probability: [], is_day: [], temperature_2m: [], weather_code: [] };
  for (let i = 0; i < 7 * 24; i++) {
    const hour = i % 24, day = Math.floor(i / 24);
    hourly.time.push(new Date(Date.UTC(2027, 0, 1, i)).toISOString().slice(0, 16));
    hourly.is_day.push(hour >= 7 && hour < 18 ? 1 : 0);
    hourly.cloud_cover.push([26, 10, 5, 15, 41, 58, 65, 77, 80, 90, 90, 90,
      90, 90, 90, 80, 75, 73, 78, 60, 53, 38, 22, 16][hour] + day * 4);
    hourly.precipitation_probability.push(hour >= 21 || hour < 4 ? 5 : 35);
    hourly.temperature_2m.push(8);
    hourly.weather_code.push(3);
  }
  return { timezone: 'Europe/Berlin', utc_offset_seconds: 3600, current: { time: '2027-01-01T17:00', is_day: 1, temperature_2m: 8, weather_code: 3 },
    hourly, daily: { time: ['2027-01-01'], weather_code: [3], temperature_2m_max: [14], temperature_2m_min: [2] } };
}

async function open(page, { w = 12, h = 6, data = forecast(), mode = 'stargazing', stack = false, twoPages = false, now = '2027-01-01T16:00:00Z' } = {}) {
  const asked = [];
  await page.clock.setFixedTime(new Date(now));
  await page.route('https://api.open-meteo.com/**', route => {
    asked.push(new URL(route.request().url()).searchParams.get('hourly').split(','));
    const hourly = { ...data.hourly };
    if (!asked[asked.length - 1].includes('cloud_cover')) delete hourly.cloud_cover;
    return route.fulfill({ json: { ...data, hourly } });
  });
  await page.goto('/panel/style.css');
  await page.evaluate(({ w, h, mode, stack, twoPages }) => {
    localStorage.clear();
    const card = { type: 'forecast', options: { mode } };
    const widget = stack ? { type: 'stack', options: { widgets: [card] } } : card;
    localStorage.setItem('pb-demo-config', JSON.stringify({
      night: { enabled: false }, rules: [], shortcuts: [], display: { idleReturnSec: 0, language: 'en' },
      weather: { city: 'Berlin', lat: 52.52, lon: 13.41, unit: 'celsius', model: '' },
      pages: [{ id: 'one', title: 'One', widgets: [{ id: 'fc', x: 0, y: 0, w, h, ...widget }] },
        { id: 'hidden', enabled: twoPages, widgets: [{ id: 'off', type: 'forecast', options: { mode: 'stargazing' }, x: 0, y: 0, w, h }] }],
    }));
  }, { w, h, mode, stack, twoPages });
  await page.goto('/panel/');
  const box = page.locator('.w-forecast').first();
  await expect.poll(() => asked.length).toBeGreaterThan(0);
  await expect(box).toBeVisible();
  return { box, asked };
}

test('a night spans midnight in the forecast city and a tap gives the actual date', async ({ page }) => {
  const { box, asked } = await open(page);
  await expect(box.locator('.stars-hour')).toHaveCount(13);
  expect(asked).toHaveLength(1);
  expect(asked[0]).toContain('cloud_cover');
  const summary = box.locator('.stars-summary');
  await expect(summary).toContainText('22:00–04:00');
  await expect(summary).toContainText('Cloud cover ≤ 30%');
  await expect(box.locator('.in-window')).toHaveCount(6);
  const hour = box.locator('.stars-hour').filter({ hasText: '01:00' });
  await hour.click();
  await expect(summary).toContainText(/2 Jan|Jan 2/);
  await expect(summary).toContainText('Cloud cover 14%');
  await hour.click();
  await expect(summary).toContainText('22:00–04:00');
  await box.locator('.stars-night').nth(1).click();
  await expect(summary).toContainText('01:00–04:00');
});

test('the 3 × 2 card keeps night navigation, hour details and missing values', async ({ page }) => {
  const data = forecast();
  data.hourly.cloud_cover[24] = null;
  const { box } = await open(page, { w: 3, h: 2, data });
  await expect(box.locator('.stars-summary')).toContainText('01:00–04:00');
  await expect(box.locator('.stars-chart')).toBeVisible();
  const gap = box.locator('.stars-hour.unknown');
  await expect(gap).toHaveAccessibleName(/00:00.*Missing data/);
  await gap.click();
  await expect(box.locator('.stars-summary')).toContainText('00:00');
  await expect(box.locator('.stars-alert')).toBeVisible();
  await box.locator('.stars-step').last().click();
  await expect(box.locator('.stars-date')).toContainText(/2 Jan|Jan 2/);
  expect(await box.evaluate(el => el.scrollHeight <= el.clientHeight + 1)).toBe(true);
});

test('a missing timestamp and unknown rain risk both break a window', async ({ page }) => {
  const data = forecast();
  data.hourly.precipitation_probability[26] = null;
  for (const values of Object.values(data.hourly)) values.splice(24, 1);
  const { box } = await open(page, { data });
  await expect(box.locator('.unknown')).toHaveCount(2);
  await expect(box.locator('.stars-summary')).toContainText('22:00–00:00');
});

for (const mode of ['hourly', 'daily']) {
  test(mode + ' and a disabled night view leave the hourly request alone', async ({ page }) => {
    const { asked, box } = await open(page, { mode });
    await expect(box.locator('.fc-i').first()).toBeVisible();
    for (const fields of asked) expect(fields).not.toContain('cloud_cover');
  });
}

test('a Smart Stack forwards the need for cloud cover', async ({ page }) => {
  const { asked } = await open(page, { stack: true });
  expect(asked[0]).toContain('cloud_cover');
});

for (const [field, value, message] of [
  ['cloud_cover', null, 'Missing data'], ['is_day', 1, 'No night hours'], ['precipitation_probability', 80, 'Poor conditions'],
]) {
  test(message, async ({ page }) => {
    const data = forecast();
    data.hourly[field].fill(value);
    const { box } = await open(page, { data });
    await expect(box.locator('.stars-summary')).toHaveText(message);
    await expect(box.locator('.in-window')).toHaveCount(0);
  });
}

test('after midnight the first night still belongs to yesterday evening', async ({ page }) => {
  const { box } = await open(page);
  await page.clock.setFixedTime(new Date('2027-01-02T00:15:00Z'));
  await page.reload();
  await expect(box.locator('.stars-night').first()).toHaveAccessibleName(/Fri.*1 Jan/);
  await expect(box.locator('.stars-hour').first()).toContainText('01:00');
  await expect(box.locator('.stars-summary')).toContainText('01:00–04:00');
});

test('switching from an ordinary cached forecast requests the new field immediately', async ({ page }) => {
  const { asked, box } = await open(page, { mode: 'hourly' });
  await expect(box.locator('.fc-i').first()).toBeVisible();
  await page.evaluate(() => {
    const config = JSON.parse(localStorage.getItem('pb-demo-config'));
    config.pages[0].widgets[0].options.mode = 'stargazing';
    localStorage.setItem('pb-demo-config', JSON.stringify(config));
  });
  await page.reload();
  await expect(box.locator('.stars-hour')).toHaveCount(13);
  expect(asked[0]).not.toContain('cloud_cover');
  expect(asked[asked.length - 1]).toContain('cloud_cover');
});

test('scrolling an overflowing hours chart does not wrap the pager', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  const { box } = await open(page, { w: 6, h: 3, twoPages: true });
  const chart = box.locator('.stars-chart');
  await expect.poll(() => chart.evaluate(el => el.scrollWidth > el.clientWidth)).toBe(true);
  const swipe = target => target.evaluate(el => {
    const finger = x => new Touch({ identifier: 1, target: el, clientX: x, clientY: 100 });
    el.dispatchEvent(new TouchEvent('touchstart', { bubbles: true, touches: [finger(100)] }));
    el.dispatchEvent(new TouchEvent('touchend', { bubbles: true, changedTouches: [finger(180)] }));
    return document.getElementById('pager').scrollLeft;
  });
  expect(await swipe(chart.locator('.stars-hour').first())).toBe(0);
  expect(await swipe(box.locator('.stars-summary'))).toBeGreaterThan(0);
});

test('night buttons keep keyboard focus after activation', async ({ page }) => {
  const { box } = await open(page);
  const second = box.locator('.stars-night').nth(1);
  await second.press('Enter');
  await expect(second).toBeFocused();
  await expect(second).toHaveAttribute('aria-pressed', 'true');
});

test('the compact next arrow works twice without refocusing', async ({ page }) => {
  const { box } = await open(page, { w: 3, h: 2 });
  const next = box.locator('.stars-step').last();
  await next.press('Enter');
  await expect(next).toBeFocused();
  await page.keyboard.press('Space');
  await expect(box.locator('.stars-date')).toContainText(/3 Jan|Jan 3/);
});

function clearNights(timezone, date, offset) {
  const data = forecast();
  data.timezone = timezone;
  data.utc_offset_seconds = offset;
  data.hourly.time = data.hourly.time.map((_, i) => new Date(Date.parse(date) + i * 3600000).toISOString().slice(0, 16));
  data.hourly.cloud_cover.fill(0);
  data.hourly.precipitation_probability.fill(0);
  return data;
}

test('both 02:00 readings count on the Berlin autumn night', async ({ page }) => {
  const data = clearNights('Europe/Berlin', '2027-10-30', 7200);
  data.hourly.is_day[31] = 0; // 07:00 on the fixed summer offset is 06:00 local after the change.
  const { box } = await open(page, { data, now: '2027-10-30T16:00:00Z' });
  await expect(box.locator('.stars-summary')).toContainText('18:00–07:00');
  await expect(box.locator('.in-window')).toHaveCount(14);
  await expect(box.locator('.stars-hour[aria-label*="02:00"]')).toHaveCount(2);
});

test('the 02:00 forecast row in spring belongs to 03:00 in Berlin', async ({ page }) => {
  const data = clearNights('Europe/Berlin', '2027-03-27', 3600);
  data.hourly.cloud_cover[26] = 87;
  const { box } = await open(page, { data, now: '2027-03-27T17:00Z' });
  await expect(box.locator('.stars-hour').nth(8)).toContainText('03:00');
  await expect(box.locator('.stars-hour').nth(8)).toContainText('87%');
  await expect(box.locator('.unknown')).toHaveCount(0);
});

for (const [date, now, offset, end] of [
  ['2027-04-03', '2027-04-03T07:00Z', 39600, '06:30'],
  ['2027-10-02', '2027-10-02T07:30Z', 37800, '07:30'],
]) {
  test('Lord Howe keeps hourly readings across the half-hour change on ' + date, async ({ page }) => {
    const data = clearNights('Australia/Lord_Howe', date, offset);
    const { box } = await open(page, { data, now });
    await expect(box.locator('.stars-summary')).toContainText('18:00–' + end);
    await expect(box.locator('.unknown')).toHaveCount(0);
    await box.locator('.stars-night').nth(1).click();
    await expect(box.locator('.in-window')).toHaveCount(13);
    await expect(box.locator('.unknown')).toHaveCount(0);
  });
}

for (const hasOffset of [true, false]) {
  test('an unknown zone advances with cached data ' + (hasOffset ? 'with' : 'without') + ' an offset', async ({ page }) => {
    const data = forecast();
    data.timezone = 'Unknown/City';
    data.current.time = '2027-01-01T18:45';
    if (!hasOffset) delete data.utc_offset_seconds;
    const { box, asked } = await open(page, { data, now: '2027-01-01T17:50Z' });
    await expect(box.locator('.stars-hour').first()).toContainText('18:00');
    await page.clock.setFixedTime(new Date('2027-01-01T18:01Z'));
    await page.reload();
    await expect(box.locator('.stars-hour').first()).toContainText('19:00');
    expect(asked).toHaveLength(1);
  });
}

test('a single clear repeated hour has distinct start and end labels', async ({ page }) => {
  const data = clearNights('Europe/Berlin', '2027-10-30', 7200);
  data.hourly.cloud_cover.fill(90);
  data.hourly.cloud_cover[26] = 0;
  const { box } = await open(page, { data, now: '2027-10-30T16:03:17.456Z' });
  await expect(box.locator('.stars-summary')).toContainText('02:00 (UTC+2)–02:00 (UTC+1)');
});
