// The Synced lyrics widget's word helpers: how a line is cut into the words that light one by one, in every script, and how long
// each is sung. Pure functions, read from the module in the web demo.
const { test, expect } = require('@playwright/test');

async function helpers(page, fn, arg) {
  await page.goto('/panel/');
  return page.evaluate(async ({ src, arg }) => {
    const m = await import('./widgets/lyrics.js');
    return new Function('m', 'arg', `return (${src})(m, arg);`)(m, arg);
  }, { src: fn.toString(), arg });
}

test('a line with spaces is cut at the spaces, a script without them into letters or syllables that are never torn apart', async ({ page }) => {
  const out = await helpers(page, (m) => {
    const sw = (t) => m.splitWords(t).map((w) => w.text + (w.glue ? '~' : ''));
    return {
      en: sw('Hello world, tonight'),
      hi: sw('तेरे बिना जिया जाए ना'), // Devanagari has spaces: a conjunct such as क्ष stays whole
      ja: sw('君の名前を呼ぶ'),
      zh: sw('我爱你，中国。'), // the comma and the full stop go with the letter before them
      mixed: sw('Hello世界, ok'),
      emoji: sw('😀 hi 👨‍👩‍👧'), // a family is one picture, not three
      clusters: [m.clusters('क्षमा').length, m.clusters('เรา').length, m.clusters('e\u0301a').length, m.clusters('👨‍👩‍👧').length],
    };
  });
  expect(out.en).toEqual(['Hello', 'world,', 'tonight']);
  expect(out.hi).toEqual(['तेरे', 'बिना', 'जिया', 'जाए', 'ना']);
  expect(out.ja).toEqual(['君~', 'の~', '名~', '前~', 'を~', '呼~', 'ぶ']); // ~ marks "no space after this one"
  expect(out.zh).toEqual(['我~', '爱~', '你，~', '中~', '国。']);
  expect(out.mixed).toEqual(['Hello~', '世~', '界,', 'ok']);
  expect(out.emoji).toEqual(['😀', 'hi', '👨‍👩‍👧']);
  expect(out.clusters).toEqual([2, 2, 2, 1]);
});

test('Thai, Lao, Khmer and Myanmar lines are cut in pieces that join back into the line and never start with a mark', async ({ page }) => {
  const out = await helpers(page, (m) => {
    const lines = ['ฉันรักเธอมากเลยนะ ที่รัก', 'မင်္ဂလာပါ ကျေးဇူးတင်ပါတယ်', 'សួស្តីពិភពលោក', 'ສະບາຍດີທຸກຄົນ'];
    return lines.map((l) => {
      const ws = m.splitWords(l);
      const rebuilt = ws.map((w, i) => w.text + (i < ws.length - 1 && !w.glue ? ' ' : '')).join('');
      return { same: rebuilt === l, marks: ws.filter((w) => /^\p{M}/u.test(w.text)).length, n: ws.length };
    });
  });
  for (const r of out) { expect(r.same).toBe(true); expect(r.marks).toBe(0); expect(r.n).toBeGreaterThanOrEqual(1); }
});

test('a line says whether it reads from the right and whether its script needs gentler type', async ({ page }) => {
  const out = await helpers(page, (m) => ['أحبك كثيرا', 'אני אוהב', 'hello', 'ฉันรัก', 'तेरे बिना', '사랑해'].map((t) => m.scriptOf(t)));
  expect(out).toEqual([
    { rtl: true, complex: true }, { rtl: true, complex: true }, { rtl: false, complex: false },
    { rtl: false, complex: true }, { rtl: false, complex: true }, { rtl: false, complex: false },
  ]);
});

test('the words of a line light one after the other, a longer word taking longer, and a line is sung inside its gap', async ({ page }) => {
  const out = await helpers(page, (m) => ({
    at: m.lineWords('one two three four').map((w) => w.at),
    none: m.lineWords('   '),
    open: m.lineSpanMs([{ ms: 0, text: 'hello there my friend' }, { ms: 20000, text: 'x' }], 0),
    tight: m.lineSpanMs([{ ms: 0, text: 'hello there my friend' }, { ms: 1000, text: 'x' }], 0),
    last: m.lineSpanMs([{ ms: 0, text: 'hello' }], 0),
    long: m.lineSpanMs([{ ms: 0, text: 'la '.repeat(200) }, { ms: 60000, text: 'x' }], 0),
  }));
  expect(out.at[0]).toBe(0);
  for (let i = 1; i < out.at.length; i++) expect(out.at[i]).toBeGreaterThan(out.at[i - 1]);
  expect(out.at[out.at.length - 1]).toBeLessThan(1);
  expect(out.at[3] - out.at[2]).toBeGreaterThan(out.at[2] - out.at[1]); // "three" is sung longer than "two"
  expect(out.none).toEqual([]);
  expect(out.open).toBeGreaterThan(1500); // a guess from the letters: well over a second for four words
  expect(out.tight).toBeLessThanOrEqual(900); // never past 90% of the gap to the next line
  expect(out.last).toBeGreaterThan(500);
  expect(out.long).toBeLessThanOrEqual(7000); // a very long line is not stretched over the whole break
});

test('word times from a file place the words: whole words, syllables, several at once, and Japanese letters', async ({ page }) => {
  const out = await helpers(page, (m) => {
    const line = (text, pieces, next) => {
      const lines = m.addWordTimes(m.parseLrc(`[00:10.00]${text}${next ? `\n[00:${next}.00]next` : ''}`), [{ at: 10000, pieces: pieces.map(([at, t]) => ({ at, text: t })) }]);
      const w = m.timedWords(lines, 0);
      return w && w.ws.map((x) => [x.text, Math.round(10000 + x.at * w.span)]).concat([['end', 10000 + w.span]]);
    };
    return {
      words: line('One more time', [[10000, 'One '], [10500, 'more '], [12000, 'time'], [13000, '']], 20),
      syllables: line('Hello you', [[10200, 'Hel'], [10600, 'lo '], [11000, 'you'], [11500, '']], 20),
      together: line('la di da', [[10000, 'la di '], [12000, 'da'], [12500, '']], 20), // "di" is half-way through its piece
      japanese: line('君の名前', [[10000, '君の'], [11000, '名前'], [12000, '']], 20),
      open: line('One more', [[10000, 'One '], [10500, 'more']], 11), // no end of its own: never past the next line
      other: line('One more', [[10000, 'Two '], [10500, 'more']], 20), // not this line's words
      missing: line('One more', [], 20),
    };
  });
  expect(out.words).toEqual([['One', 10000], ['more', 10500], ['time', 12000], ['end', 13000]]);
  expect(out.syllables).toEqual([['Hello', 10200], ['you', 11000], ['end', 11500]]);
  expect(out.together).toEqual([['la', 10000], ['di', 11000], ['da', 12000], ['end', 12500]]);
  expect(out.japanese).toEqual([['君', 10000], ['の', 10500], ['名', 11000], ['前', 11500], ['end', 12000]]);
  expect(out.open.slice(0, 2)).toEqual([['One', 10000], ['more', 10500]]);
  expect(out.open[2][1]).toBeLessThanOrEqual(11000);
  expect(out.other).toBe(null);
  expect(out.missing).toBe(null);
});

test('lines that start together each get their own word times', async ({ page }) => {
  await page.goto('/panel/');
  const out = await page.evaluate(async () => {
    const m = await import('/panel/widgets/lyrics.js');
    const words = ['One', 'Two', 'One'].map((text, i) => ({ at: 1000, pieces: [{ at: 1000 + i, text }] }));
    const lines = m.addWordTimes(m.parseLrc('[00:01.00]Two\n[00:01.00]One\n[00:01.00]Three'), words);
    return Object.fromEntries(lines.map((l) => [l.text, l.pieces ? l.pieces[0].at : null]));
  });
  expect(out).toEqual({ One: 1000, Two: 1001, Three: null });
});

test('lines with the same start and text are estimated, and the same text at another start is not', async ({ page }) => {
  await page.goto('/panel/');
  const out = await page.evaluate(async () => {
    const m = await import('/panel/widgets/lyrics.js');
    const words = [1000, 4000].map((at) => ({ at, pieces: [{ at, text: 'One ' }, { at: at + 1800, text: 'two' }] }));
    return m.addWordTimes(m.parseLrc('[00:01.00]One two\n[00:01.00]One two\n[00:04.00]One two'), words).map((l) => [l.ms, !!l.pieces]);
  });
  expect(out).toEqual([[1000, false], [1000, false], [4000, true]]);
});

test('a long text that thousands of lines share is not copied for each of them', async ({ page }) => {
  await page.goto('/panel/');
  const out = await page.evaluate(async () => {
    const m = await import('/panel/widgets/lyrics.js');
    const text = 'One' + ' '.repeat(200_000) + 'two';
    const lines = m.parseLrc(Array.from({ length: 400 }, (_, i) => `[${String(Math.floor(i / 60)).padStart(2, '0')}:${String(i % 60).padStart(2, '0')}.00]`).join('') + text);
    const real = Map.prototype.set; // counts the letters of every key that is not the line's own text
    let letters = 0;
    Map.prototype.set = function (k, v) { if (typeof k === 'string' && k !== lines[0].text) letters += k.length; return real.call(this, k, v); };
    try { m.addWordTimes(lines, [{ at: 1000, pieces: [{ at: 1000, text: 'One' + ' '.repeat(200_000) }, { at: 1100, text: 'two' }] }]); } finally { Map.prototype.set = real; }
    return { lines: lines.length, timed: lines.filter((l) => l.pieces).map((l) => l.ms), letters };
  });
  expect(out).toEqual({ lines: 400, timed: [1000], letters: 0 });
});

test('a style lights the words by the times from the file, and by the estimate without them', async ({ page }) => {
  // one line from the start of the song, whose second word comes only after ten minutes
  const show = async (words) => {
    await page.unrouteAll();
    await page.route('**/demo.js*', async (route) => {
      const res = await route.fetch();
      const answer = JSON.stringify({ status: 'ok', synced: '[00:00.00]Wait forever', source: 'file', words });
      const body = (await res.text()).replace("if (path === '/api/lyrics') {", `if (path === '/api/lyrics') { return json(${answer});`);
      await route.fulfill({ response: res, body });
    });
    await page.addInitScript(() => {
      localStorage.setItem('pb.hw', '1');
      localStorage.setItem('pb-demo-config', JSON.stringify({ night: { enabled: false }, rules: [], shortcuts: [], display: { language: 'en' }, lyrics: { folder: '/music' },
        pages: [{ id: 'p', title: 'P', enabled: true, widgets: [{ id: 'l', type: 'lyrics', x: 0, y: 0, w: 12, h: 6, options: { style: 'sing' } }] }] }));
    });
    await page.goto('/panel/');
    await expect(page.locator('.w-lyrics .st')).toHaveCount(1);
  };
  const now = page.locator('.w-lyrics .st .now');
  await show([{ at: 0, pieces: [{ at: 0, text: 'Wait ' }, { at: 600000, text: 'forever' }] }]);
  await expect(now).toContainText('Wait');
  await show(null);
  await expect(now).toContainText('forever');
});
