import { store, wallNow, hour12, clockPeriod, clockWeather, LOCALE, cfg } from '../main.js';

const names = [
  'Original',
  'Split flap',
  'Studio',
  'Circuit',
  'Railway',
  'Paper',
  'Orbit',
  'Matrix',
  'Sunset',
  'Arcade',
  'Chronograph',
  'Bauhaus',
  'Blueprint',
  'Midnight',
  'Ribbon',
  'Binary',
  'Vinyl',
  'Terminal',
  'Horizon',
  'Polar',
  'Calendar',
];
const collections = [
  ['Dials', 'Espresso|Compass|Marine|Petal|Radar|Roman|Pendulum|Eclipse|Turbine|Observatory'],
  ['Digital', 'Quartz|Scoreboard|Neon|Stencil|Blocks|Cassette|Monitor|Ticker|Scanner|Retro LCD'],
  ['Type', 'Gazette|Monument|Italic|Slash|Outline|Vertical|Mirror|Duet|Postcard|Ticket'],
  ['Landscapes', 'Dawn|Dunes|Tide|Alpine|Aurora|Rain|City lights|Forest|Planet|Snowfall'],
  ['Motion', 'Halo|Equalizer|Hourglass|Satellite|Steps|Wave|Target|Ribbon reel|Spark|Timeline'],
];
for (const [, list] of collections) names.push(...list.split('|'));
const pad = (n) => String(n).padStart(2, '0');
const range = (n, fn) => Array.from({ length: n }, (_, i) => fn(i)).join('');
const esc = (s) => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
const paper = '#f5efdd',
  white = '#f4f7ff',
  mint = '#68f4c0',
  gold = '#ffca70',
  coral = '#ff695a';
const rect = (x, y, w, h, c, r = 0) => `<rect x="${x}" y="${y}" width="${w}" height="${h}" fill="${c}" rx="${r}"/>`;
const circle = (x, y, r, c) => `<circle cx="${x}" cy="${y}" r="${r}" fill="${c}"/>`;
const ring = (x, y, r, w, c, f = 1) =>
  `<circle cx="${x}" cy="${y}" r="${r}" fill="none" stroke="${c}" stroke-width="${w}" pathLength="100" stroke-dasharray="${100 * f} 101" transform="rotate(-90 ${x} ${y})"/>`;
const txt = (x, y, s, size, c = white, weight = 650, font = 'sans-serif') =>
  `<text x="${x}" y="${y}" font-size="${size}" font-family="${font}" font-weight="${weight}" text-anchor="middle" fill="${c}">${esc(s)}</text>`;
const turn = (angle, body) => `<g transform="rotate(${angle})">${body}</g>`;
const at = (x, y, body) => `<g transform="translate(${x} ${y})">${body}</g>`;
const digits = [
  '111101101101111',
  '010110010010111',
  '111001111100111',
  '111001111001111',
  '101101111001001',
  '111100111001111',
  '111100111101111',
  '111001001001001',
  '111101111101111',
  '111101111001111',
];

export function face(id, now, twelve, seconds, dateOn) {
  const H = now.getHours(),
    M = now.getMinutes(),
    S = now.getSeconds();
  const h = pad(twelve ? H % 12 || 12 : H),
    m = pad(M),
    s = pad(S),
    time = h + ':' + m,
    four = h + m;
  const day = now.toLocaleDateString(LOCALE, { weekday: 'short' }).toUpperCase();
  const date = dateOn ? now.toLocaleDateString(LOCALE, { day: 'numeric', month: 'short' }) : '';
  const period = twelve ? (H < 12 ? 'AM' : 'PM') : '';
  const dial = (ink, accent, style = 0) =>
    range(60, (i) => turn(i * 6, rect(-1, -52, i % 5 ? 1 : 2.5, i % 5 ? 3 : 8, i % 5 ? ink + '55' : ink))) +
    (style === 1 ? range(12, (i) => turn(i * 30, at(0, -36, turn(-i * 30, txt(0, 4, i || 12, 11, ink))))) : '') +
    turn(30 * H + M / 2, rect(-3, -27, 6, 33, ink, 3)) +
    turn(6 * M, rect(-2, -42, 4, 49, ink, 2)) +
    (seconds ? turn(6 * S, rect(-0.8, -46, 1.6, 56, accent)) : '') +
    circle(0, 0, 4, accent);
  let bg = '#141b29',
    ink = white,
    a = mint,
    art = '';
  const big = (color = ink, x = 160, size = 78, font = 'sans-serif', weight = 700) =>
    txt(x, 89, time, size, color, weight, font);
  switch (id) {
    case 0:
      bg = '#101620';
      art = big() + txt(160, 119, date, 17);
      break;
    case 1:
      bg = '#101115';
      art =
        range(4, (i) => {
          const x = 13 + 71 * i + (i > 1 ? 11 : 0);
          return (
            rect(x, 14, 69, 99, '#303038', 9) +
            rect(x, 63, 69, 50, '#24252b', 8) +
            txt(x + 34, 95, four[i], 86, paper, 750) +
            rect(x, 62, 69, 3, bg)
          );
        }) +
        circle(160, 49, 3, paper) +
        circle(160, 76, 3, paper);
      break;
    case 2:
      bg = '#eae7dd';
      ink = '#242622';
      a = '#b44521';
      art = at(68, 64, dial(ink, a)) + txt(220, 75, time, 50, ink, 400, 'serif') + txt(220, 99, date, 16, a);
      break;
    case 3:
      bg = '#051c1b';
      art =
        range(19, (i) => rect(12 + i * 16, 15, 10, 3, i <= (M * 18) / 60 ? mint : '#284543')) +
        big(mint, 160, 80, 'monospace') +
        txt(160, 114, seconds ? 'SEC  /  ' + s : 'LOCAL TIME', 15, mint, 500, 'monospace');
      break;
    case 4:
      bg = '#111d32';
      a = '#ff8475';
      art =
        rect(0, 0, 92, 128, '#cc4239') +
        txt(46, 51, dateOn ? day : 'LOCAL', 20) +
        txt(46, 96, dateOn ? now.getDate() : period, 44) +
        big(white, 205, 66, 'monospace') +
        range(30, (i) => rect(103 + 7 * i, 104, 3, i % 5 ? 5 : 11, '#8090a8'));
      break;
    case 5:
      bg = '#f5e9d3';
      ink = '#41281f';
      a = '#ac402e';
      art =
        txt(96, 88, h, 94, ink, 400, 'serif') +
        txt(225, 88, m, 94, a, 400, 'serif') +
        turn(0, rect(159, 15, 1, 98, ink)) +
        txt(94, 112, 'HOURS', 12, ink) +
        txt(225, 112, 'MINUTES', 12, a);
      break;
    case 6:
      bg = '#121325';
      a = '#bea3ff';
      art =
        at(
          68,
          64,
          range(
            3,
            (i) =>
              ring(0, 0, 52 - i * 13, 8, '#303148') +
              ring(
                0,
                0,
                52 - i * 13,
                8,
                [a, mint, gold][i],
                [((H % 12) + M / 60) / 12, M / 60, seconds ? S / 60 : H / 24][i]
              )
          )
        ) +
        big(white, 219, 53) +
        txt(219, 47, dateOn ? day : 'LOCAL', 16, a);
      break;
    case 7:
      bg = '#0e190c';
      a = '#c8f85a';
      art =
        range(4, (i) =>
          at(
            22 + 69 * i + (i > 1 ? 12 : 0),
            19,
            range(15, (k) =>
              circle((k % 3) * 21 + 7, Math.floor(k / 3) * 19 + 7, 7, digits[four[i]][k] === '1' ? a : '#25321a')
            )
          )
        ) +
        circle(160, 44, 5, a) +
        circle(160, 82, 5, a);
      break;
    case 8:
      bg = '#2c1642';
      a = '#ffae90';
      art =
        circle(160, 79, 72, '#f37e76') +
        range(9, (i) => rect(0, 68 + 7 * i, 320, 1 + i * 0.7, bg)) +
        rect(0, 105, 320, 23, bg) +
        txt(160, 91, time, 82, '#431931', 900) +
        txt(160, 87, time, 82, paper, 900);
      break;
    case 9:
      bg = '#140d2a';
      a = '#72edff';
      art =
        txt(166, 95, time, 84, '#ed4596', 900, 'monospace') +
        txt(157, 86, time, 84, a, 900, 'monospace') +
        range(12, (i) => rect(21 + i * 24, 109, 15, 4, i % 2 ? a : '#ed4596'));
      break;
    case 10:
      bg = '#191b1f';
      a = gold;
      art =
        at(68, 64, dial(paper, gold, 1)) +
        ring(68, 64, 57, 2, '#83693e') +
        big(gold, 219, 51, 'monospace') +
        txt(219, 47, seconds ? s + ' SEC' : date, 16, paper);
      break;
    case 11:
      bg = '#f2dfaf';
      ink = '#15213b';
      a = '#be3923';
      art =
        circle(21, 20, 38, '#ea4c30') +
        rect(268, 66, 52, 62, '#2e68ac') +
        circle(246, 107, 20, '#f4b012') +
        big(ink, 156, 79, 'sans-serif', 900);
      break;
    case 12:
      bg = '#103e70';
      a = '#a6e4ff';
      art =
        range(17, (i) => rect(i * 20, 0, 0.7, 128, '#ffffff22')) +
        range(7, (i) => rect(0, i * 20, 320, 0.7, '#ffffff22')) +
        rect(30, 18, 260, 90, '#103e7099') +
        big(white, 160, 76, 'monospace', 400) +
        range(4, (i) => at(i % 2 ? 290 : 30, i < 2 ? 18 : 108, rect(-6, 0, 12, 1, a) + rect(0, -6, 1, 12, a)));
      break;
    case 13:
      bg = '#0b1228';
      a = '#b1c1ff';
      art =
        range(26, (i) => circle((i * 71) % 317, (i * i * 19) % 125, i % 3 ? 0.9 : 1.8, '#ffffff88')) +
        circle(62, 59, 39, paper) +
        circle(79, 45, 37, bg) +
        big(a, 206, 63, 'serif', 400);
      break;
    case 14:
      bg = '#21222b';
      a = '#ffd565';
      art =
        range(
          2,
          (i) =>
            rect(18, 22 + i * 58, 284, 27, '#383946', 9) +
            rect(18, 22 + i * 58, Math.max(2, 284 * (i ? M / 60 : H / 24)), 27, i ? a : '#8e83ff', 8)
        ) +
        rect(104, 0, 112, 128, bg, 12) +
        txt(160, 51, h, 50) +
        txt(160, 108, m, 50, a);
      break;
    case 15:
      bg = '#0b2129';
      a = '#63edf2';
      art =
        range(4, (i) =>
          at(
            48 + 72 * i + (i >= 2 ? 8 : 0),
            0,
            txt(0, 110, four[i], 31, i < 2 ? white : a) +
              range(4, (b) =>
                rect(-21, 6 + b * 18, 42, 13, Number(four[i]) & (8 >> b) ? (i < 2 ? white : a) : '#24434a', 4)
              )
          )
        ) + rect(159, 8, 1, 103, '#48727b');
      break;
    case 16:
      bg = '#24151e';
      a = '#ff92af';
      art =
        circle(67, 64, 58, '#09090e') +
        range(9, (i) => ring(67, 64, 27 + i * 3.5, 1, '#ffffff25')) +
        circle(67, 64, 24, a) +
        circle(67, 64, 5, bg) +
        at(67, 64, turn(M * 6, circle(0, -43, 4, paper))) +
        big(paper, 221, 54) +
        txt(221, 46, date, 16, a);
      break;
    case 17:
      bg = '#101915';
      a = '#69ee86';
      art =
        txt(160, 28, '> LOCAL_TIME', 18, a, 600, 'monospace') +
        txt(160, 87, time + (seconds ? ':' + s : ''), seconds ? 53 : 72, a, 600, 'monospace') +
        rect(25, 106, 270, 2, '#275035') +
        rect(25, 104, (270 * M) / 60, 5, a);
      break;
    case 18:
      bg = '#192c39';
      a = '#ffc96b';
      art =
        circle(28 + (264 * H) / 24, 93 - Math.sin((Math.PI * H) / 24) * 74, 16, a) +
        '<path d="M0 103L60 64 119 97 223 55 320 97V128H0Z" fill="#416876"/><path d="M0 121L90 89 164 115 268 80 320 105V128H0Z" fill="#0d4147"/>' +
        big(paper, 160, 78);
      break;
    case 19:
      bg = '#071f2f';
      a = '#67ddfa';
      art =
        at(
          160,
          65,
          range(60, (i) => turn(i * 6, rect(-1, -59, 2, i % 5 ? 5 : 10, i <= M ? a : '#295466'))) +
            circle(0, 0, 45, '#123145') +
            dial(white, a)
        ) +
        txt(52, 82, h, 45, white, 300) +
        txt(267, 82, m, 45, a, 300);
      break;
    case 20:
      bg = '#242125';
      a = '#ff9577';
      art =
        rect(12, 15, 93, 98, paper, 10) +
        rect(12, 15, 93, 27, coral, 6) +
        txt(59, 35, dateOn ? day : 'HOUR', 17, '#271918') +
        txt(59, 96, dateOn ? now.getDate() : h, 55, '#302529') +
        big(paper, 212, 64) +
        txt(211, 110, date, 16, a);
      break;
    default: {
      const n = id - 21,
        k = n % 10;
      [bg, ink, a] = [
        ['#291b17', '#ffeacf', '#ffab68'],
        ['#09232b', '#e5fff8', '#51e9cc'],
        ['#0a1a44', '#f1f6ff', '#73cfff'],
        ['#361a30', '#fff0f5', '#ff8ba5'],
        ['#071d17', '#deffe4', '#88fa70'],
        ['#f6eddb', '#29211b', '#b24524'],
        ['#19162c', '#f6f0ff', '#c0a2ff'],
        ['#251811', '#fff2dd', '#ffd25c'],
        ['#171b23', '#eaf6ff', '#ff634c'],
        ['#c4d1ad', '#172c24', '#45624a'],
      ][k];
      const dim = ink + '32',
        mono = 'monospace',
        serif = 'serif';
      const path = (d, c, w = 0) =>
        '<path d="' +
        d +
        '" ' +
        (w ? 'stroke="' + c + '" stroke-width="' + w + '" fill="none"' : 'fill="' + c + '"') +
        '/>';
      const group = (attr, body) => '<g ' + attr + '>' + body + '</g>';
      const pair = (x, y, size, font, weight) =>
        txt(x, y, h, size, ink, weight, font) + txt(320 - x, y, m, size, a, weight, font);
      const ticks = (count, r, w, l, c) =>
        range(count, (i) => turn((360 * i) / count, rect(-w / 2, -r, w, l, c, w / 2)));
      const p = (M + (seconds ? S / 60 : 0)) / 60,
        q = ((H % 12) + p) / 12,
        t = seconds ? S / 60 : p;
      const centered = (body) => at(160, 64, body);
      const bars = (count, fn) => range(count, (i) => fn(i, 320 / count));
      const label = (x, y, v) => txt(x, y, v, 12, a, 650, mono);
      const digital = big(ink, 160, 74, mono);
      if (n < 10) {
        const x = [68, 160, 247, 160, 70, 160, 160, 160, 250, 160][k];
        const roman = ['XII', 'I', 'II', 'III', 'IV', 'V', 'VI', 'VII', 'VIII', 'IX', 'X', 'XI'];
        const surround = [
          () => ring(0, 0, 56, 3, a) + circle(0, 0, 47, dim),
          () => ticks(4, 63, 4, 22, a) + ring(0, 0, 56, 1, ink) + ticks(8, 60, 2, 6, a),
          () => ring(0, 0, 56, 9, ink) + ticks(12, 60, 5, 7, a),
          () => range(12, (i) => turn(i * 30, circle(0, -44, 16, i % 2 ? dim : a + '55'))),
          () => range(4, (i) => ring(0, 0, 14 * (i + 1), 1, dim)) + turn(360 * t, path('M0 0V-54L39 -38Z', a + '66')),
          () => range(12, (i) => turn(i * 30, at(0, -39, turn(-i * 30, txt(0, 4, roman[i], 10, ink, 600, serif))))),
          () =>
            ring(0, 0, 58, 2, a) +
            turn(180 + 20 * Math.sin(2 * Math.PI * t), rect(-1, 0, 2, 42, a) + circle(0, -40, 9, a)),
          () => circle(-12, 0, 51, a) + circle(0, -5, 49, bg),
          () => range(24, (i) => turn(i * 15, path('M0 -60L12 -41L4 -45Z', i % 2 ? a : dim))),
          () => ring(0, 0, 60, 1, ink) + turn(t * 360, circle(0, -59, 4, a)) + ticks(12, 40, 4, 4, a),
        ][k]();
        art = at(x, 64, surround + dial(ink, a, k === 0 || k === 2 ? 1 : 0));
        if (x === 160) art += pair(48, 80, 46, k === 5 ? serif : mono, 500);
        else
          art +=
            big(ink, x < 100 ? 222 : 93, 54, k === 0 ? serif : mono) +
            label(x < 100 ? 222 : 93, 37, seconds ? 'SEC ' + s : period);
      } else if (n < 20) {
        const cells = (fn) =>
          range(4, (i) => at(16 + i * 71 + (i > 1 ? 12 : 0), 14, fn(i, four[i]))) +
          circle(160, 47, 4, a) +
          circle(160, 80, 4, a);
        const seg = ['abcdef', 'bc', 'abdeg', 'abcdg', 'bcfg', 'acdfg', 'acdefg', 'abc', 'abcdefg', 'abcdfg'];
        const lcd = cells((i, v) =>
          range(7, (j) => {
            const [x, y, w, l] = [
              [8, 0, 40, 7],
              [49, 7, 7, 39],
              [49, 53, 7, 39],
              [8, 93, 40, 7],
              [0, 53, 7, 39],
              [0, 7, 7, 39],
              [8, 46, 40, 7],
            ][j];
            return rect(x, y, w, l, seg[v].includes('abcdefg'[j]) ? (k === 9 ? ink : a) : dim, 3);
          })
        );
        art = [
          () => lcd,
          () =>
            cells(
              (i, v) =>
                rect(0, 0, 62, 100, dim, 6) +
                txt(31, 79, v, 78, i < 2 ? ink : a, 900, mono) +
                range(5, (j) => circle(11 + j * 10, 92, 2, a))
            ),
          () =>
            range(5, (i) => group('stroke="' + a + '" opacity=".17" stroke-width="' + i * 4 + '"', digital)) + digital,
          () => digital + range(3, (i) => rect(0, 45 + i * 16, 320, 3, bg)),
          () =>
            cells((i, v) =>
              range(15, (j) => rect((j % 3) * 20, Math.floor(j / 3) * 20, 17, 17, digits[v][j] === '1' ? a : dim, 2))
            ),
          () =>
            rect(10, 10, 300, 108, dim, 16) +
            range(
              2,
              (i) =>
                circle(48 + 224 * i, 64, 32, bg) + at(48 + 224 * i, 64, turn((i ? p : q) * 360, ticks(8, 26, 6, 12, a)))
            ) +
            big(ink, 160, 48, mono),
          () =>
            range(32, (i) => rect(0, i * 4, 320, 1, dim)) +
            rect(18, 12, 284, 104, bg, 12) +
            digital +
            rect(35, 104, 250 * t, 3, a),
          () =>
            cells(
              (i, v) =>
                txt(30, 10, (+v + 9) % 10, 26, dim) + txt(30, 74, v, 65, ink) + txt(30, 110, (+v + 1) % 10, 26, dim)
            ) +
            rect(0, 27, 320, 2, a) +
            rect(0, 100, 320, 2, a),
          () =>
            digital + rect(0, 118 - 110 * t, 320, 5, a) + bars(40, (i, w) => rect(i * w, 0, 2, i % 5 ? 6 : 14, ink)),
          () => rect(5, 5, 310, 118, dim, 5) + lcd + range(32, (i) => rect(i * 10, 0, 320, 1, dim)),
        ][k]();
      } else if (n < 30) {
        art = [
          () =>
            rect(20, 15, 280, 2, a) +
            big(ink, 160, 92, serif, 400) +
            rect(20, 107, 280, 2, a) +
            rect(20, 112, 280, 1, a),
          () => pair(83, 101, 108, 'sans-serif', 950),
          () => group('transform="translate(15) skewX(-14)"', big(a, 160, 94, serif, 800)),
          () => pair(84, 95, 87, mono, 500) + path('M145 114L175 14', a, 5),
          () => group('stroke="' + a + '" stroke-width="2"', big(bg, 160, 89, 'sans-serif', 950)),
          () =>
            rect(110, 0, 100, 128, dim) +
            txt(160, 58, h, 64, ink, 900) +
            txt(160, 118, m, 64, a, 300) +
            label(62, 67, 'HOURS') +
            label(259, 67, 'MINUTES'),
          () =>
            txt(160, 74, time, 76, ink, 800, serif) +
            group('opacity=".24" transform="translate(0 132) scale(1 -.7)"', txt(160, 74, time, 76, a, 800, serif)),
          () => rect(0, 0, 160, 128, a) + txt(80, 95, h, 94, bg, 900) + txt(240, 95, m, 94, a, 300, serif),
          () =>
            rect(16, 10, 288, 108, ink, 3) +
            txt(130, 91, time, 74, bg, 600, serif) +
            rect(234, 24, 1, 80, bg) +
            range(8, (i) => rect(246, 33 + i * 9, 42, 2, bg)),
          () =>
            rect(5, 12, 310, 104, ink, 10) +
            txt(123, 91, time, 75, bg, 800, mono) +
            range(12, (i) => circle(244, 15 + i * 9, 2, bg)) +
            range(15, (i) => rect(255 + i * 3, 26, i % 3 ? 1 : 2, 76, bg)),
        ][k]();
      } else if (n < 40) {
        bg = [
          '#562743',
          '#482b26',
          '#073357',
          '#222a46',
          '#07322f',
          '#182f45',
          '#211533',
          '#102f2d',
          '#131426',
          '#384764',
        ][k];
        ink = white;
        const stars = range(38, (i) => circle((17 * i) % 319, (i * i * 11) % 128, 1 + (i % 3) * 0.45, white + '88'));
        const wave = (y, b, c) =>
          path('M0 128' + range(65, (i) => 'L' + i * 5 + ' ' + (y + 8 * Math.sin(i / 7 + b))) + 'V128Z', c);
        art =
          [
            () =>
              circle(160, 95, 74, '#ff966248') +
              circle(160, 95, 58, '#ff7649') +
              range(7, (i) => rect(0, 86 + i * 7, 320, i + 1, bg)),
            () =>
              circle(245, 30, 21, gold) + wave(92, 1, '#bf643b') + wave(104, 4, '#ec9952') + wave(119, 6, '#7f3f35'),
            () => range(6, (i) => wave(81 + i * 9, i + 2 * t, i % 2 ? '#2688ae' : '#1d537a')),
            () =>
              stars +
              path('M0 99L58 34L119 98L222 23L320 106V128H0Z', '#687ca6') +
              path('M0 108L76 74L149 116L246 73L320 102V128H0Z', '#111e39'),
            () =>
              bars(80, (i, w) =>
                rect(i * w, 0, w, 50 + 36 * Math.sin(i / 12 + t * 6), i % 3 ? '#3deac843' : '#8bf39855')
              ) + stars,
            () =>
              range(65, (i) =>
                at((i * 47) % 330, (i * 13 + 128 * t) % 128, turn(22, rect(0, -15, 1, 23, '#beeaff65')))
              ),
            () =>
              stars +
              bars(20, (i, w) =>
                at(
                  i * w,
                  71 + ((i * 37) % 45),
                  rect(0, 0, 15, 60, '#0e0b1b') +
                    range(6, (j) => rect(3 + (j % 2) * 6, 4 + Math.floor(j / 2) * 8, 3, 4, (i + j) % 3 ? gold : dim))
                )
              ),
            () =>
              circle(242, 38, 25, paper) +
              bars(24, (i, w) =>
                at(i * w, 70 + ((i * 13) % 43), path('M-21 60L0 0L21 60Z', i % 2 ? '#081b1d' : '#21504a'))
              ),
            () =>
              stars +
              circle(160, 122, 96, '#85483f') +
              circle(160, 134, 94, '#472a3c') +
              turn(-9, rect(14, 105, 290, 4, gold)),
            () =>
              wave(109, 3, '#d4e6ff') +
              range(65, (i) => circle((i * 37) % 320, (i * 19 + t * 128) % 128, 1 + (i % 3), white + '88')),
          ][k]() +
          txt(160, 86, time, 78, '#00000070', 800) +
          txt(160, 83, time, 78, ink, 800);
      } else {
        const progress = (x, f, text) => ring(x, 64, 53, 6, dim) + ring(x, 64, 53, 6, a, f) + txt(x, 84, text, 62, ink);
        art = [
          () => progress(87, q, h) + progress(233, p, m),
          () =>
            bars(40, (i, w) => {
              const y = 15 + 26 * Math.abs(Math.sin(i * 0.7 + t * 6));
              return rect(i * w, 128 - y, w - 2, y, a, 2);
            }) + big(ink, 160, 68, mono),
          () =>
            pair(68, 88, 74, mono, 800) +
            path('M132 14H188L132 114H188Z', dim) +
            path('M160 64L' + (160 - 28 * (1 - p)) + ' ' + (14 + 50 * p) + 'h' + 56 * (1 - p) + 'Z', a) +
            rect(132, 114 - 20 * p, 56, 20 * p, a),
          () =>
            centered(range(3, (i) => turn(120 * i + t * 360, ring(0, -21, 39, 1, a) + circle(0, -60, 4, a)))) +
            pair(49, 83, 49, mono, 600),
          () =>
            bars(24, (i, w) => rect(i * w, 103 - (i % 6) * 3, w - 2, 24 + (i % 6) * 3, i <= H ? a : dim)) +
            big(ink, 160, 69),
          () =>
            range(9, (i) =>
              path(
                'M0 64' + range(81, (j) => 'L' + j * 4 + ' ' + (64 + Math.sin(j / 8 + t * 6 + i * 0.2) * (20 + i * 4))),
                dim,
                2
              )
            ) + digital,
          () =>
            centered(
              range(6, (i) => ring(0, 0, 12 + i * 10, 3, dim) + ring(0, 0, 12 + i * 10, 3, a, [p, q, t][i % 3]))
            ) + pair(55, 85, 58, mono, 700),
          () =>
            range(2, (i) =>
              at(80 + 160 * i, 64, turn(360 * (i ? p : q), ticks(30, 60, 5, 10, a) + circle(0, -45, 3, ink)))
            ) + pair(80, 84, 57, mono, 700),
          () => range(2, (i) => at(i * 320, 64, turn(t * 90, ticks(24, 85, 4, 55, a)))) + big(ink, 160, 62, mono),
          () =>
            range(60, (i) => rect(10 + i * 5, 99, 3, i % 5 ? 9 : 18, i <= M ? ink : dim)) +
            circle(11 + 5 * M, 96, 5, a) +
            big(ink, 160, 72, serif, 400),
        ][k]();
      }
    }
  }
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 320 128" style="display:block;width:100%;height:100%;background:${bg};border-radius:12px" aria-label="${time} ${period}">${art}${period ? txt(298, 122, period, 12, ink) : ''}</svg>`;
}

export function mountFaces(box, page, widget, options) {
  const key = 'face.' + page + '.' + widget;
  let selected = store.get(key, 0);
  if (!Number.isInteger(selected) || !names[selected]) selected = 0;
  let menu,
    last = '';
  const layer = document.createElement('div');
  layer.className = 'travel-face';
  layer.style.cssText = 'flex:1;display:flex;flex-direction:column;min-height:0;gap:3px;cursor:pointer';
  const dial = document.createElement('div'),
    details = document.createElement('div');
  dial.style.cssText = 'flex:1;min-height:0';
  details.style.cssText =
    'flex:none;font:550 clamp(13px,7cqmin,20px) system-ui;text-align:center;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;color:var(--fg,white)';
  layer.append(dial, details);
  box.append(layer);

  const draw = (id, now) => face(id, now, hour12(), cfg.display?.showSeconds !== false, options.date !== false);
  // The dashboard and lock dialog can request the same SVG during a tick.
  let lastKey, lastSvg;
  function selectedFace(now) {
    const seconds = cfg.display?.showSeconds !== false;
    const ticking =
      seconds &&
      ([2, 3, 6, 10, 17, 19].includes(selected) ||
        (selected >= 21 && selected <= 30) ||
        [37, 38, 39, 53, 55, 56, 60].includes(selected) ||
        selected >= 61);
    const key = [selected, hour12(), seconds, Math.floor(now.getTime() / (ticking ? 1000 : 60000))].join('|');
    if (key !== lastKey) {
      lastSvg = draw(selected, now);
      lastKey = key;
    }
    return lastSvg;
  }
  layer.clockPage = page;
  layer.showWeather = options.weather !== false;
  // Keep the lock clock ticking even if another dashboard page is active.
  layer.lockFace = (now) => {
    if (selected) return selectedFace(now);
    const H = now.getHours(),
      sec = now.getSeconds();
    const dim = options.blinkColon !== false && sec % 2 === 1;
    return (
      '<span class="clock"><span class="hh">' +
      (hour12() ? H % 12 || 12 : pad(H)) +
      '</span><span class="colon' +
      (dim ? ' dim' : '') +
      '">:</span><span class="mm">' +
      pad(now.getMinutes()) +
      '</span><span class="sec">' +
      (cfg.display?.showSeconds === false ? '' : pad(sec)) +
      '</span><span class="ap">' +
      (hour12() ? esc(clockPeriod(now)) : '') +
      '</span></span>'
    );
  };
  function update() {
    box.classList.toggle('travel-active', !!selected);
    if (!selected) return;
    const now = wallNow(),
      weather = options.weather === false ? '' : clockWeather();
    const svg = selectedFace(now);
    if (svg === last && weather === details.dataset.weather && details.dataset.day === String(now.getDate())) return;
    if (svg !== last) dial.innerHTML = last = svg;
    details.dataset.weather = weather;
    details.dataset.day = String(now.getDate());
    const date =
      options.date === false
        ? ''
        : now.toLocaleDateString(LOCALE, { weekday: 'short', month: 'short', day: 'numeric' });
    details.textContent = [weather, date].filter(Boolean).join('   ·   ');
    details.hidden = !details.textContent;
  }
  function close() {
    menu?.remove();
    menu = null;
    document.removeEventListener('keydown', escape, true);
  }
  function escape(e) {
    if (e.key === 'Escape') {
      e.stopPropagation();
      close();
    }
  }
  function open(e) {
    if (menu || e.target.closest('button,a,input,.status')) return;
    e.stopPropagation();
    menu = document.createElement('div');
    menu.setAttribute('role', 'dialog');
    menu.setAttribute('aria-label', 'Clock faces');
    menu.style.cssText =
      'position:fixed;inset:0;z-index:2147483600;background:#090f19;color:#f7f9ff;padding:2vh 3vw;display:flex;flex-direction:column;font-family:system-ui;direction:ltr';
    menu.innerHTML = `<div class="face-top"><b>Clock faces <span>${names.length - 1}</span></b><button type="button">Original</button><button type="button">Close</button></div><div class="face-tabs"></div><div class="face-grid"></div>`;
    const choose = (id) => {
      selected = id;
      store.set(key, id);
      last = '';
      close();
      update();
      window.dispatchEvent(new Event('resize'));
    };
    const [reset, cancel] = menu.querySelectorAll('button');
    reset.onclick = () => choose(0);
    cancel.onclick = close;
    if (!selected) reset.className = 'face-chosen';
    const now = wallNow();
    for (let i = 1; i < names.length; i++) {
      const btn = document.createElement('button');
      btn.setAttribute('aria-label', names[i]);
      btn.innerHTML = '<div>' + draw(i, now) + '</div>' + names[i];
      if (i === selected) btn.className = 'face-chosen';
      btn.onclick = () => choose(i);
      menu.querySelector('.face-grid').append(btn);
    }
    const grid = menu.querySelector('.face-grid'),
      tabs = menu.querySelector('.face-tabs');
    ['All', 'Classic', ...collections.map((c) => c[0])].forEach((title, index) => {
      const tab = document.createElement('button');
      tab.type = 'button';
      tab.textContent = title;
      tab.setAttribute('aria-pressed', String(index === 0));
      tab.onclick = () => {
        for (const item of tabs.children) item.setAttribute('aria-pressed', String(item === tab));
        Array.from(grid.children).forEach((button, i) => {
          button.hidden = index !== 0 && (i < 20 ? 1 : 2 + Math.floor((i - 20) / 10)) !== index;
        });
        grid.scrollTop = 0;
      };
      tabs.append(tab);
    });
    for (const event of ['pointerdown', 'touchstart', 'click'])
      menu.addEventListener(event, (ev) => ev.stopPropagation());
    document.body.append(menu);
    grid.querySelector('.face-chosen')?.scrollIntoView({ block: 'nearest' });
    document.addEventListener('keydown', escape, true);
  }
  box.addEventListener('click', open);
  update();
  return {
    update,
    destroy() {
      close();
      box.removeEventListener('click', open);
      box.classList.remove('travel-active');
      layer.remove();
    },
  };
}
