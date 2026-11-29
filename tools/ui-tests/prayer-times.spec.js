// Offline Prayer times widget: astronomical accuracy across cities/dates (including high latitudes),
// countdown across midnight, location validation, Sunrise toggle and 12h/24h formatting.
const { test, expect } = require('@playwright/test');

async function showPage(page, widgets, { display = {}, weather } = {}) {
  await page.goto('/panel/');
  await page.evaluate(({ widgets, display, weather }) => {
    const cfg = JSON.parse(localStorage.getItem('pb-demo-config') || 'null') || {};
    const next = {
      ...cfg,
      display: { ...(cfg.display || {}), ...display },
      pages: [{ id: 'test', title: 'Test', icon: '', enabled: true, widgets }],
      shortcuts: cfg.shortcuts || [],
    };
    if (weather !== undefined) next.weather = weather;
    localStorage.setItem('pb-demo-config', JSON.stringify(next));
  }, { widgets, display, weather });
  await page.reload();
}

function toMinutes(d) {
  return d.getHours() * 60 + d.getMinutes();
}

test('computed prayer times match published tables for Cairo, Mecca, New York and high-latitude Oslo', async ({ page }) => {
  await page.goto('/panel/');
  const results = await page.evaluate(async () => {
    const { computePrayerTimes, PRAYER_METHODS } = await import('./widgets/prayer-times.js');
    const mins = (d) => d.getHours() * 60 + d.getMinutes();
    const pack = (t) => ({
      fajr: mins(t.fajr),
      sunrise: mins(t.sunrise),
      dhuhr: mins(t.dhuhr),
      asr: mins(t.asr),
      maghrib: mins(t.maghrib),
      isha: mins(t.isha),
    });

    // Cairo, Egypt — 2026-03-21 (equinox), UTC+2, Egyptian General Authority (19.5° / 17.5°)
    const cairo = pack(computePrayerTimes(new Date(2026, 2, 21, 12, 0, 0), 30.0444, 31.2357, {
      method: 'egypt', asr: 'standard', tzHours: 2,
    }));

    // Mecca, Saudi Arabia — 2026-06-21 (summer solstice), UTC+3, Umm al-Qura (18.5° / +90 min)
    const mecca = pack(computePrayerTimes(new Date(2026, 5, 21, 12, 0, 0), 21.4225, 39.8262, {
      method: 'makkah', asr: 'standard', tzHours: 3,
    }));

    // New York, USA — 2026-01-15 (winter), UTC-5, ISNA (15° / 15°), Standard vs Hanafi Asr
    const nyStd = pack(computePrayerTimes(new Date(2026, 0, 15, 12, 0, 0), 40.7128, -74.0060, {
      method: 'isna', asr: 'standard', tzHours: -5,
    }));
    const nyHanafi = pack(computePrayerTimes(new Date(2026, 0, 15, 12, 0, 0), 40.7128, -74.0060, {
      method: 'isna', asr: 'hanafi', tzHours: -5,
    }));

    // Oslo, Norway — 2026-06-21 (high latitude summer, sun never dips 18° below horizon), UTC+2, MWL
    const osloAngle = pack(computePrayerTimes(new Date(2026, 5, 21, 12, 0, 0), 59.9139, 10.7522, {
      method: 'mwl', asr: 'standard', highLat: 'angle', tzHours: 2,
    }));
    const osloMid = pack(computePrayerTimes(new Date(2026, 5, 21, 12, 0, 0), 59.9139, 10.7522, {
      method: 'mwl', asr: 'standard', highLat: 'midnight', tzHours: 2,
    }));

    // Tromsø, Norway — 2026-06-21 (polar midnight sun), must never produce NaN
    const tromso = computePrayerTimes(new Date(2026, 5, 21, 12, 0, 0), 69.6492, 18.9553, {
      method: 'mwl', highLat: 'angle', tzHours: 2,
    });
    const tromsoFinite = Object.values(tromso).every((d) => Number.isFinite(d.getTime()));

    return {
      methods: Object.keys(PRAYER_METHODS),
      diyanetName: PRAYER_METHODS.diyanet.name,
      cairo,
      mecca,
      nyStd,
      nyHanafi,
      osloAngle,
      osloMid,
      tromsoFinite,
    };
  });

  expect(results.diyanetName).toBe('Diyanet (approximate)');
  expect(results.methods).toEqual(expect.arrayContaining(['mwl', 'isna', 'egypt', 'makkah', 'diyanet', 'karachi']));

  // Helper: within ±2 minutes of published reference time (HH*60 + MM)
  const near = (actual, h, m) => expect(Math.abs(actual - (h * 60 + m))).toBeLessThanOrEqual(2);

  // Published Cairo 2026-03-21 (Egypt 19.5/17.5): Fajr 04:31, Sunrise 05:58, Dhuhr 12:02, Asr 15:30, Maghrib 18:07, Isha 19:24
  near(results.cairo.fajr, 4, 31);
  near(results.cairo.sunrise, 5, 58);
  near(results.cairo.dhuhr, 12, 2);
  near(results.cairo.asr, 15, 30);
  near(results.cairo.maghrib, 18, 7);
  near(results.cairo.isha, 19, 24);

  // Published Mecca 2026-06-21 (Umm al-Qura 18.5 / +90m): Fajr 04:11, Sunrise 05:39, Dhuhr 12:22, Asr 15:42, Maghrib 19:06, Isha 20:36
  near(results.mecca.fajr, 4, 11);
  near(results.mecca.sunrise, 5, 39);
  near(results.mecca.dhuhr, 12, 22);
  near(results.mecca.asr, 15, 42);
  near(results.mecca.maghrib, 19, 6);
  expect(results.mecca.isha - results.mecca.maghrib).toBe(90);

  // Published New York 2026-01-15 (ISNA 15/15): Fajr 05:57, Sunrise 07:19, Dhuhr 12:05, Asr 14:32 (Hanafi ~15:09), Maghrib 16:52, Isha 18:14
  near(results.nyStd.fajr, 5, 57);
  near(results.nyStd.sunrise, 7, 19);
  near(results.nyStd.dhuhr, 12, 5);
  near(results.nyStd.asr, 14, 32);
  near(results.nyStd.maghrib, 16, 52);
  near(results.nyStd.isha, 18, 14);
  expect(results.nyHanafi.asr).toBeGreaterThan(results.nyStd.asr + 25);

  // Oslo 2026-06-21: Sunrise ~03:54, Dhuhr ~13:19, Maghrib ~22:43 (night ≈ 5h 11m = 311m)
  // Angle-based (MWL 18/60 = 0.3 of night ≈ 93m before sunrise -> ~02:21; 17/60 ≈ 88m after sunset -> ~00:11 next day or 24:11)
  near(results.osloAngle.sunrise, 3, 54);
  near(results.osloAngle.dhuhr, 13, 19);
  near(results.osloAngle.maghrib, 22, 43);
  expect(Number.isFinite(results.osloAngle.fajr)).toBe(true);
  expect(Number.isFinite(results.osloAngle.isha)).toBe(true);
  expect(results.osloAngle.fajr).toBeLessThan(results.osloAngle.sunrise);

  // Middle-of-the-night places Fajr at half the night before sunrise (~01:18)
  expect(results.osloMid.fajr).toBeLessThan(results.osloAngle.fajr);
  expect(results.tromsoFinite).toBe(true);
});

test('countdown crosses midnight to tomorrow Fajr and location validation rejects invalid coordinates', async ({ page }) => {
  await page.goto('/panel/');
  const out = await page.evaluate(async () => {
    const { nextPrayer, formatCountdown, resolveCoords } = await import('./widgets/prayer-times.js');
    // 23:30:00 in Cairo (after Isha) -> must target tomorrow's Fajr
    const late = new Date(2026, 2, 21, 23, 30, 0);
    const np = nextPrayer(late, 30.0444, 31.2357, { method: 'egypt', tzHours: 2 });
    const diffMs = np.time.getTime() - late.getTime();
    // 00:05 in Oslo summer -> previous day's post-midnight Isha (~00:11) must be selected before today's Fajr
    const osloAfterMidnight = new Date(2026, 5, 22, 0, 5, 0);
    const osloNext = nextPrayer(osloAfterMidnight, 59.9139, 10.7522, { method: 'mwl', highLat: 'angle', tzHours: 2 });
    // Extreme longitude/timezone mismatch (e.g. lon=180 while panel is UTC-10): must still return a strictly future prayer
    const honoluluLate = new Date(2026, 5, 22, 23, 30, 0);
    const farNext = nextPrayer(honoluluLate, 21.3069, 180, { method: 'mwl', tzHours: -10 });
    return {
      key: np.key,
      tomorrow: np.tomorrow,
      nextDay: np.time.getDate(),
      countdown: formatCountdown(diffMs),
      diffHours: diffMs / 3600000,
      osloNextKey: osloNext.key,
      osloNextTomorrow: osloNext.tomorrow,
      farNextAfterNow: farNext.time.getTime() > honoluluLate.getTime(),
      coordsWeather: resolveCoords({}, { lat: 30.0444, lon: 31.2357 }),
      coordsOverride: resolveCoords({ lat: '21.4225', lon: '39.8262' }, { lat: 30.0444, lon: 31.2357 }),
      coordsZero: resolveCoords({ lat: '0', lon: '0' }, {}),
      coordsWhitespace: resolveCoords({ lat: '30', lon: '   ' }, { lat: 30.0444, lon: 31.2357 }),
      coordsOutOfRange: resolveCoords({ lat: '95', lon: '10' }, { lat: 30.0444, lon: 31.2357 }),
      coordsPartial: resolveCoords({ lat: '30', lon: '' }, { lat: 30.0444, lon: 31.2357 }),
      coordsMissing: resolveCoords({}, {}),
    };
  });

  expect(out.key).toBe('fajr');
  expect(out.tomorrow).toBe(true);
  expect(out.nextDay).toBe(22);
  expect(out.diffHours).toBeGreaterThan(4.5);
  expect(out.diffHours).toBeLessThan(5.5);
  expect(out.countdown).toMatch(/^0[45]:\d{2}:\d{2}$/);
  expect(out.osloNextKey).toBe('isha');
  expect(out.osloNextTomorrow).toBe(false);
  expect(out.farNextAfterNow).toBe(true);
  expect(out.coordsWeather).toEqual({ lat: 30.0444, lon: 31.2357 });
  expect(out.coordsOverride).toEqual({ lat: 21.4225, lon: 39.8262 });
  expect(out.coordsZero).toEqual({ lat: 0, lon: 0 });
  expect(out.coordsWhitespace).toBeNull();
  expect(out.coordsOutOfRange).toBeNull();
  expect(out.coordsPartial).toBeNull();
  expect(out.coordsMissing).toBeNull();
});

test('widget renders schedule, optional Sunrise, 12h format and missing-location notice', async ({ page }) => {
  const errors = [];
  page.on('pageerror', (e) => errors.push(String(e)));

  // Default 5 rows (no Sunrise), 24h format
  await showPage(page, [{ id: 'p', type: 'prayer-times', x: 0, y: 0, w: 4, h: 3, options: { method: 'egypt' } }], {
    display: { hour12: false },
    weather: { city: 'Cairo', lat: 30.0444, lon: 31.2357 },
  });
  const w = page.locator('.w-prayer-times');
  await expect(w.locator('.w-title')).toHaveText('Prayer times');
  await expect(w.locator('.pt-row')).toHaveCount(5);
  await expect(w.locator('.pt-cd')).toHaveText(/^\d{2}:\d{2}:\d{2}$/);
  await expect(w.locator('.pt-note')).toBeHidden();

  // With Sunrise enabled + 12h format
  await showPage(page, [{ id: 'p', type: 'prayer-times', x: 0, y: 0, w: 4, h: 3, options: { method: 'egypt', sunrise: true } }], {
    display: { hour12: true },
    weather: { city: 'Cairo', lat: 30.0444, lon: 31.2357 },
  });
  await expect(w.locator('.pt-row')).toHaveCount(6);
  await expect(w.locator('.pt-v').first()).toHaveText(/\b(?:AM|PM)\b/i);

  // Missing location shows clear notice instead of guessing
  await showPage(page, [{ id: 'p', type: 'prayer-times', x: 0, y: 0, w: 4, h: 3, options: {} }], {
    weather: { city: '', lat: null, lon: null },
  });
  await expect(w.locator('.pt-note')).toBeVisible();
  await expect(w.locator('.pt-note')).toHaveText('Set a location in Weather or widget options');
  await expect(w.locator('.pt-list')).toBeHidden();
  expect(errors).toEqual([]);
});
