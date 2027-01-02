import { D, LOCALE, h, icon, t, weatherCity } from '../main.js';

const HOUR = 3600000;
const clock = stamp => new Date(stamp).toISOString().slice(11, 16);
const dateLabel = (stamp, options) => new Date(stamp).toLocaleDateString(LOCALE, { timeZone: 'UTC', ...options });
const word = key => t('w.stars.' + key);
const percent = n => Number.isFinite(n) && n >= 0 && n <= 100 ? n : null;

// Use the city's clock for display and for grouping hours into nights.
function localClock(weather) {
  if (weather.timezone) {
    try {
      const fmt = new Intl.DateTimeFormat('en-GB', { timeZone: weather.timezone, year: 'numeric', month: '2-digit',
        day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });
      return ms => {
        const p = {};
        for (const part of fmt.formatToParts(ms)) p[part.type] = Number(part.value);
        return Date.UTC(p.year, p.month - 1, p.day, p.hour % 24, p.minute);
      };
    } catch (_) { /* Older WebViews may not know this zone. */ }
  }
  return null;
}

// Open-Meteo uses the same UTC offset for every ISO timestamp in a response, even across a clock change.
// If the field is absent, use the original fetch time even when redrawing a cached forecast.
function forecastOffset(weather, local, receivedAt) {
  if (Number.isFinite(weather.utc_offset_seconds)) return weather.utc_offset_seconds * 1000;
  const minute = Math.floor(receivedAt / 60000) * 60000;
  if (local) return local(minute) - minute;
  // Open-Meteo's current conditions are sampled every 15 minutes.
  const interval = HOUR / 4;
  return Date.parse(weather.current?.time + 'Z') - Math.floor(minute / interval) * interval;
}

export function nights(weather, receivedAt = Date.now()) {
  const hr = weather.hourly;
  if (!Array.isArray(hr?.time) || !hr.time.length) return [];
  const city = localClock(weather), offset = forecastOffset(weather, city, receivedAt);
  const local = city || (ms => ms + offset);
  const rows = new Map(), groups = new Map();
  hr.time.forEach((time, i) => rows.set(Date.parse(time + 'Z') - offset, i));
  const first = Date.parse(hr.time[0] + 'Z') - offset;
  const end = Date.parse(hr.time[hr.time.length - 1] + 'Z') - offset;
  if (![first, end].every(Number.isFinite)) return [];

  // Step along the actual forecast grid. A skipped row breaks a run just like a null percentage.
  const start = first + Math.floor((Date.now() - first) / HOUR) * HOUR;
  for (let ms = Math.max(start, first); ms <= end && ms < start + (7 * 24 + 1) * HOUR; ms += HOUR) {
    const next = ms + HOUR, stamp = local(ms), i = rows.get(ms);
    if (hr.is_day?.[i] === 1) continue;
    const key = Math.floor((stamp - 12 * HOUR) / (24 * HOUR)) * 24 * HOUR;
    const cloud = percent(hr.cloud_cover?.[i]), rain = percent(hr.precipitation_probability?.[i]);
    const missing = hr.is_day?.[i] !== 0 || cloud == null || rain == null;
    const until = local(next);
    const good = !missing && cloud <= 30 && rain <= 20;
    if (!groups.has(key)) groups.set(key, { key, hours: [], best: [], missing: false });
    const night = groups.get(key);
    night.hours.push({ ms, next, stamp, until, cloud, rain, missing, good });
    if (missing) night.missing = true;
  }
  for (const night of groups.values()) {
    let run = [], longest = 0;
    for (const hour of night.hours) {
      if (!hour.good || (run.length && run[run.length - 1].next !== hour.ms)) run = [];
      if (hour.good) run.push(hour);
      if (run.length && hour.next - run[0].ms > longest) {
        longest = hour.next - run[0].ms;
        night.best = run;
      }
    }
  }
  return [...groups.values()];
}

function button(cls, label, action, ...kids) {
  const el = h('button', cls, kids);
  el.setAttribute('aria-label', label);
  el.onclick = action;
  return el;
}

export function stargazing(box) {
  box.classList.add('fc-stars');
  const head = h('div', 'w-title'), nav = h('div', 'stars-nav');
  const summary = h('div', 'stars-summary'), chart = h('div', 'stars-chart');
  box.append(head, nav, summary, chart);
  let selected, nightsHere = [];
  summary.setAttribute('aria-live', 'polite');

  function draw(night) {
    const focusIndex = Array.from(nav.children).indexOf(document.activeElement);
    selected = night.key;
    const at = nightsHere.indexOf(night);
    const day = n => dateLabel(n.key, { weekday: 'short', day: 'numeric', month: 'short' });
    const step = delta => {
      const dest = nightsHere[(at + delta + nightsHere.length) % nightsHere.length];
      const arrow = button('stars-step', day(dest), () => draw(dest), delta < 0 ? '‹' : '›');
      arrow.disabled = nightsHere.length === 1;
      return arrow;
    };
    nav.replaceChildren(step(-1), h('b', 'stars-date', day(night)), ...nightsHere.map(n => {
      const chip = button('stars-night', day(n), () => draw(n),
        dateLabel(n.key, { weekday: 'short', day: 'numeric' }));
      chip.setAttribute('aria-pressed', String(n === night));
      chip.classList.toggle('has-window', n.best.length > 0);
      return chip;
    }), step(1));
    if (focusIndex >= 0) nav.children[focusIndex]?.focus({ preventScroll: true });
    const { hours, best } = night;
    // Distinguish the two occurrences even when a window starts and ends at the same clock time.
    const timeLabel = (stamp, ms) => {
      if (!hours.some(other => other.stamp === stamp && other.ms !== ms)) return clock(stamp);
      return clock(stamp) + ' (UTC' + (stamp >= ms ? '+' : '') + (stamp - ms) / HOUR + ')';
    };
    const value = n => n == null ? '—' : n + '%';
    const details = (cloud, rain, limit) => {
      const mark = limit ? ' ≤ ' : ' ';
      return word('cloud') + mark + value(cloud) + ' · ' + word('rain') + mark + value(rain);
    };
    let picked;
    function describe(hour) {
      if (picked) picked.setAttribute('aria-pressed', 'false');
      picked = null;
      let label, reason;
      if (hour) {
        label = dateLabel(hour.stamp, { day: 'numeric', month: 'short' }) + ' · ' + timeLabel(hour.stamp, hour.ms);
        reason = hour.missing ? word('missing') : details(hour.cloud, hour.rain, false);
      } else if (best.length) {
        const last = best[best.length - 1];
        label = timeLabel(best[0].stamp, best[0].ms) + '–' + timeLabel(last.until, last.next);
        reason = details(Math.max(...best.map(s => s.cloud)), Math.max(...best.map(s => s.rain)), true);
      } else {
        label = word(night.missing ? 'missing' : 'poor');
      }
      summary.replaceChildren(h('strong', '', label), h('span', hour?.missing ? 'stars-alert' : '', reason));
      summary.classList.toggle('suggested', !hour && !!best.length);
    }
    describe();
    const columns = hours.map(hour => {
      const time = clock(hour.stamp);
      const label = dateLabel(hour.stamp, { weekday: 'long', day: 'numeric', month: 'long' }) + ' ' + timeLabel(hour.stamp, hour.ms) + ' · ' +
        (hour.missing ? word('missing') : details(hour.cloud, hour.rain, false));
      const fill = h('i');
      if (!hour.missing) fill.style.height = hour.cloud + '%';
      const cell = button('stars-hour', label, () => {
        if (picked === cell) { describe(); return; }
        describe(hour);
        picked = cell;
        cell.setAttribute('aria-pressed', 'true');
      }, h('b', '', time), h('div', 'stars-bar', hour.missing ? null : fill),
        h('span', '', icon('cloudy'), value(hour.cloud)), h('span', 'stars-rain', icon('droplet'), value(hour.rain)));
      cell.title = label;
      cell.classList.toggle('in-window', best.includes(hour));
      cell.classList.toggle('unknown', hour.missing);
      cell.setAttribute('aria-pressed', 'false');
      return cell;
    });
    chart.replaceChildren(...columns);
    // Keep the suggested hours in view even on a narrow card.
    const focus = chart.querySelector('.in-window');
    chart.scrollLeft = focus ? Math.max(0, focus.offsetLeft - chart.clientWidth / 3) : 0;
    chart.scrollTop = focus ? Math.max(0, focus.offsetTop - chart.clientHeight / 3) : 0;
  }
  return {
    needs: ['weather', 'cloudCover'],
    update(kind) {
      if (kind === 'cloudCover') return;
      const w = D.weather;
      head.replaceChildren(icon('moon'), word('title'), h('span', 'w-sub', weatherCity()));
      nightsHere = w ? nights(w, D.weatherAt) : [];
      if (nightsHere.length) draw(nightsHere.find(n => n.key === selected) || nightsHere[0]);
      else {
        nav.replaceChildren();
        chart.replaceChildren();
        const flags = w?.hourly?.is_day;
        const daylight = flags?.length && flags.length === w.hourly.time?.length && flags.every(v => v === 1);
        summary.replaceChildren(w ? word(daylight ? 'daylight' : 'missing')
          : t(w === null ? 'w.loading' : 'w.weatherUnavailable'));
      }
    },
  };
}
