import { cfg, en, fmtHM, h, tp } from '../main.js';
import { W } from '../registry.js';

// ---------------------------------------------------------------- prayer times
// Offline astronomical calculation of the five daily Islamic prayer times.
// Formulas follow standard solar-position equations (USNO / PrayTimes) with no network calls or dependencies.

/**
 * Standard calculation methods.
 * `fajr` / `isha` are solar depression angles in degrees below the horizon.
 * `ishaMin` is a fixed interval in minutes after Maghrib (used by Umm al-Qura).
 * Diyanet publishes its own locally adjusted tables; this preset is an angle-based approximation.
 */
export const PRAYER_METHODS = {
  mwl: { name: 'Muslim World League', fajr: 18.0, isha: 17.0 },
  isna: { name: 'ISNA', fajr: 15.0, isha: 15.0 },
  egypt: { name: 'Egyptian General Authority', fajr: 19.5, isha: 17.5 },
  makkah: { name: 'Umm al-Qura', fajr: 18.5, ishaMin: 90 },
  diyanet: { name: 'Diyanet (approximate)', fajr: 18.0, isha: 17.0 },
  karachi: { name: 'Karachi', fajr: 18.0, isha: 18.0 },
};

const D2R = Math.PI / 180;
const R2D = 180 / Math.PI;
const sinD = (d) => Math.sin(d * D2R);
const cosD = (d) => Math.cos(d * D2R);
const tanD = (d) => Math.tan(d * D2R);
const asinD = (x) => Math.asin(x) * R2D;
const acosD = (x) => Math.acos(x) * R2D;
const atan2D = (y, x) => Math.atan2(y, x) * R2D;
const acotD = (x) => Math.atan(1 / x) * R2D;
const fixAngle = (a) => a - 360 * Math.floor(a / 360);
const fixHour = (hr) => hr - 24 * Math.floor(hr / 24);

function julianDate(year, month, day) {
  let y = year;
  let m = month;
  if (m <= 2) { y -= 1; m += 12; }
  const a = Math.floor(y / 100);
  const b = 2 - a + Math.floor(a / 4);
  return Math.floor(365.25 * (y + 4716)) + Math.floor(30.6001 * (m + 1)) + day + b - 1524.5;
}

function sunPosition(jd) {
  const d = jd - 2451545.0;
  const g = fixAngle(357.529 + 0.98560028 * d);
  const q = fixAngle(280.459 + 0.98564736 * d);
  const l = fixAngle(q + 1.915 * sinD(g) + 0.020 * sinD(2 * g));
  const e = 23.439 - 0.00000036 * d;
  const ra = atan2D(cosD(e) * sinD(l), cosD(l)) / 15;
  const decl = asinD(sinD(e) * sinD(l));
  const eqt = q / 15 - fixHour(ra);
  return { decl, eqt };
}

function parseCoord(value, min, max) {
  if (value === null || value === undefined) return null;
  if (typeof value === 'number') {
    return Number.isFinite(value) && value >= min && value <= max ? value : null;
  }
  const s = String(value).trim();
  if (s === '') return null;
  const n = Number(s);
  return Number.isFinite(n) && n >= min && n <= max ? n : null;
}

/**
 * Resolve and range-check coordinates. Uses per-widget override if either override field is supplied
 * (invalid overrides fail rather than silently falling back), otherwise uses `weather.lat`/`weather.lon`.
 */
export function resolveCoords(opts, weather) {
  const o = opts || {};
  const hasOverride = (o.lat !== undefined && o.lat !== null && String(o.lat).trim() !== '')
    || (o.lon !== undefined && o.lon !== null && String(o.lon).trim() !== '');
  if (hasOverride) {
    const lat = parseCoord(o.lat, -90, 90);
    const lon = parseCoord(o.lon, -180, 180);
    return lat !== null && lon !== null ? { lat, lon } : null;
  }
  const w = weather || {};
  const lat = parseCoord(w.lat, -90, 90);
  const lon = parseCoord(w.lon, -180, 180);
  return lat !== null && lon !== null ? { lat, lon } : null;
}

function highLatPortion(rule, angle) {
  return rule === 'midnight' ? 0.5 : angle / 60;
}

/**
 * Compute local prayer times for a calendar date at `(lat, lon)`.
 * `tzHours` defaults to the panel's local timezone offset for `date`.
 * Returns `{ fajr, sunrise, dhuhr, asr, maghrib, isha }` as local `Date` objects.
 */
export function computePrayerTimes(date, lat, lon, options) {
  const o = options || {};
  const method = PRAYER_METHODS[o.method] || PRAYER_METHODS.mwl;
  const asrFactor = o.asr === 'hanafi' ? 2 : 1;
  const highLat = o.highLat === 'midnight' ? 'midnight' : 'angle';
  const y = date.getFullYear();
  const m = date.getMonth() + 1;
  const d = date.getDate();
  const tzHours = typeof o.tzHours === 'number' && Number.isFinite(o.tzHours)
    ? o.tzHours
    : -new Date(y, m - 1, d, 12, 0, 0).getTimezoneOffset() / 60;

  const jd = julianDate(y, m, d) - lon / 360;
  const midDay = (t) => fixHour(12 - sunPosition(jd + t).eqt);

  // Returns NaN when the sun never reaches `angle` degrees below the horizon at this latitude/date.
  const sunAngleTime = (angle, t, ccw) => {
    const decl = sunPosition(jd + t).decl;
    const noon = midDay(t);
    const cosH = (-sinD(angle) - sinD(decl) * sinD(lat)) / (cosD(decl) * cosD(lat));
    if (cosH < -1 || cosH > 1) return NaN;
    const dt = acosD(cosH) / 15;
    return noon + (ccw ? -dt : dt);
  };

  // Iterative pass: start from typical day fractions, then refine using the first-pass times.
  const pass = (t) => {
    const dhuhr = midDay(t.dhuhr);
    const sunrise = sunAngleTime(0.833, t.sunrise, true);
    const sunset = sunAngleTime(0.833, t.sunset, false);
    const declAsr = sunPosition(jd + t.asr).decl;
    const asrAngle = -acotD(asrFactor + tanD(Math.abs(lat - declAsr)));
    const asr = sunAngleTime(asrAngle, t.asr, false);
    const fajr = sunAngleTime(method.fajr, t.fajr, true);
    const isha = method.ishaMin != null
      ? sunset + method.ishaMin / 60
      : sunAngleTime(method.isha, t.isha, false);
    return { fajr, sunrise, dhuhr, asr, sunset, isha };
  };

  let times = pass({ fajr: 5 / 24, sunrise: 6 / 24, dhuhr: 12 / 24, asr: 13 / 24, sunset: 18 / 24, isha: 18 / 24 });
  times = pass({
    fajr: Number.isFinite(times.fajr) ? times.fajr / 24 : 5 / 24,
    sunrise: Number.isFinite(times.sunrise) ? times.sunrise / 24 : 6 / 24,
    dhuhr: Number.isFinite(times.dhuhr) ? times.dhuhr / 24 : 12 / 24,
    asr: Number.isFinite(times.asr) ? times.asr / 24 : 13 / 24,
    sunset: Number.isFinite(times.sunset) ? times.sunset / 24 : 18 / 24,
    isha: Number.isFinite(times.isha) ? times.isha / 24 : 18 / 24,
  });

  // Polar-day / polar-night fallback for sunrise/sunset/asr so downstream high-latitude rules never see NaN.
  const noon = times.dhuhr;
  if (!Number.isFinite(times.sunrise)) times.sunrise = noon - 6;
  if (!Number.isFinite(times.sunset)) times.sunset = noon + 6;
  if (!Number.isFinite(times.asr)) times.asr = (noon + times.sunset) / 2;

  // High-latitude adjustment for Fajr and Isha when twilight does not end (or exceeds the rule's night fraction).
  const night = fixHour(times.sunrise - times.sunset);
  const fajrLimit = highLatPortion(highLat, method.fajr) * night;
  if (!Number.isFinite(times.fajr) || fixHour(times.sunrise - times.fajr) > fajrLimit) {
    times.fajr = times.sunrise - fajrLimit;
  }
  if (method.ishaMin != null) {
    times.isha = times.sunset + method.ishaMin / 60;
  } else {
    const ishaLimit = highLatPortion(highLat, method.isha) * night;
    if (!Number.isFinite(times.isha) || fixHour(times.isha - times.sunset) > ishaLimit) {
      times.isha = times.sunset + ishaLimit;
    }
  }

  const offset = tzHours - lon / 15;
  const toDate = (hr) => new Date(y, m - 1, d, 0, Math.round((hr + offset) * 60), 0);

  return {
    fajr: toDate(times.fajr),
    sunrise: toDate(times.sunrise),
    dhuhr: toDate(times.dhuhr),
    asr: toDate(times.asr),
    maghrib: toDate(times.sunset),
    isha: toDate(times.isha),
  };
}

const PRAYER_KEYS = [
  ['fajr', 'Fajr'],
  ['dhuhr', 'Dhuhr'],
  ['asr', 'Asr'],
  ['maghrib', 'Maghrib'],
  ['isha', 'Isha'],
];

const ALL_KEYS = [
  ['fajr', 'Fajr'],
  ['sunrise', 'Sunrise'],
  ['dhuhr', 'Dhuhr'],
  ['asr', 'Asr'],
  ['maghrib', 'Maghrib'],
  ['isha', 'Isha'],
];

/**
 * Find the earliest upcoming prayer strictly after `now`, checking surrounding calculation dates
 * (`-2..+2`, and further ahead if a mismatched longitude/timezone shifts times by more than a day)
 * so post-midnight Isha, after-Isha rollover, and extreme longitude overrides all return a future prayer.
 */
export function nextPrayer(now, lat, lon, options) {
  const today = computePrayerTimes(now, lat, lon, options);
  const nowMs = now.getTime();
  let best = null;

  const consider = (times, isFutureDay) => {
    for (let i = 0; i < PRAYER_KEYS.length; i++) {
      const key = PRAYER_KEYS[i][0];
      const label = PRAYER_KEYS[i][1];
      const t = times[key];
      const ms = t.getTime();
      if (ms > nowMs && (!best || ms < best.time.getTime())) {
        best = { key, label, time: t, today, tomorrow: isFutureDay };
      }
    }
  };

  for (let offset = -2; offset <= 2; offset++) {
    const times = offset === 0
      ? today
      : computePrayerTimes(new Date(now.getFullYear(), now.getMonth(), now.getDate() + offset, 12, 0, 0), lat, lon, options);
    consider(times, offset > 0);
  }

  for (let offset = 3; !best && offset <= 7; offset++) {
    const times = computePrayerTimes(new Date(now.getFullYear(), now.getMonth(), now.getDate() + offset, 12, 0, 0), lat, lon, options);
    consider(times, true);
  }

  return best;
}

export function formatCountdown(ms) {
  const sec = Math.max(0, Math.floor(ms / 1000));
  const hh = Math.floor(sec / 3600);
  const mm = Math.floor((sec % 3600) / 60);
  const ss = sec % 60;
  const pad2 = (n) => (n < 10 ? '0' + n : String(n));
  return pad2(hh) + ':' + pad2(mm) + ':' + pad2(ss);
}

function prayerLabel(key) {
  switch (key) {
    case 'fajr': return tp('Fajr');
    case 'sunrise': return tp('Sunrise');
    case 'dhuhr': return tp('Dhuhr');
    case 'asr': return tp('Asr');
    case 'maghrib': return tp('Maghrib');
    case 'isha': return tp('Isha');
    default: return key;
  }
}

W['prayer-times'] = {
  needs: ['tick'],
  create(box, { o }) {
    const opts = o || {};
    const title = h('div', 'w-title', en('Prayer times'));
    const nextRow = h('div', 'pt-next');
    const nextName = h('span', 'pt-next-name');
    const nextCd = h('span', 'pt-cd');
    nextRow.append(nextName, nextCd);
    const list = h('div', 'pt-list');
    const note = h('div', 'pt-note');
    note.hidden = true;
    box.append(title, nextRow, list, note);

    const rows = {};
    const keys = opts && opts.sunrise ? ALL_KEYS : PRAYER_KEYS;
    for (let i = 0; i < keys.length; i++) {
      const key = keys[i][0];
      const nameEl = h('span', 'pt-k', prayerLabel(key));
      const timeEl = h('span', 'pt-v');
      const row = h('div', key === 'sunrise' ? 'pt-row pt-sub' : 'pt-row', nameEl, timeEl);
      list.append(row);
      rows[key] = { row, timeEl };
    }

    let lastDayKey = '';
    let cachedTimes = null;

    return {
      update() {
        const coords = resolveCoords(opts, cfg.weather);
        if (!coords) {
          nextRow.hidden = true;
          list.hidden = true;
          note.hidden = false;
          note.textContent = tp('Set a location in Weather or widget options');
          return;
        }
        nextRow.hidden = false;
        list.hidden = false;
        note.hidden = true;

        const now = new Date();
        const calcOpts = {
          method: (opts && opts.method) || 'mwl',
          asr: (opts && opts.asr) || 'standard',
          highLat: (opts && opts.highLat) || 'angle',
        };
        const dayKey = [
          now.getFullYear(), now.getMonth(), now.getDate(),
          coords.lat, coords.lon, calcOpts.method, calcOpts.asr, calcOpts.highLat,
          cfg.display && cfg.display.hour12 ? '12' : '24',
        ].join(':');

        const info = nextPrayer(now, coords.lat, coords.lon, calcOpts);
        if (dayKey !== lastDayKey || !cachedTimes) {
          lastDayKey = dayKey;
          cachedTimes = info.today;
          for (let i = 0; i < keys.length; i++) {
            const key = keys[i][0];
            rows[key].timeEl.textContent = fmtHM(info.today[key]);
          }
        }

        nextName.textContent = prayerLabel(info.key);
        nextCd.textContent = formatCountdown(info.time.getTime() - now.getTime());

        for (let i = 0; i < keys.length; i++) {
          const key = keys[i][0];
          rows[key].row.classList.toggle('now', key === info.key);
        }
      },
    };
  },
};
