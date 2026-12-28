/** Timed lyrics in LRC form ("[01:02.50] words") as [{ ms, text }] in time order; lines without a time are left out. */
export function parseLrc(text) {
  const lines = [];
  for (const raw of String(text || '').split(/\r?\n/)) {
    const lead = raw.match(/^\s*(?:\[\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?\]\s*)+/);
    if (!lead) continue;
    const stamps = [...lead[0].matchAll(/\[(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)\]/g)];
    const words = raw.slice(lead[0].length).trim();
    // a line sung twice carries two times: "[00:10.00][01:20.00] chorus"
    for (const m of stamps) lines.push({ ms: Math.round((+m[1] * 60 + parseFloat(m[2].replace(':', '.'))) * 1000), text: words });
  }
  return lines.sort((a, b) => a.ms - b.ms);
}

/** The index of the line being sung at `ms` (the last one that has started), or -1 before the first. */
export function lyricAt(lines, ms) {
  let lo = 0, hi = lines.length - 1, at = -1;
  while (lo <= hi) {
    const mid = (lo + hi) >> 1;
    if (lines[mid].ms <= ms) { at = mid; lo = mid + 1; } else hi = mid - 1;
  }
  return at;
}

/**
 * Gives the timed lines the word times that came with them (the agent's `words`), each by its start and text. Lines alike in
 * both can't be told apart, and the agent may have left one of them out, so they are estimated.
 */
export function addWordTimes(lines, words) {
  if (!Array.isArray(words)) return lines;
  // by start, then by text: a long text that many lines share is not copied for each
  const rows = new Map();
  const row = (ms, text) => {
    let texts = rows.get(ms);
    if (!texts) rows.set(ms, texts = new Map());
    let r = texts.get(text);
    if (!r) texts.set(text, r = { count: 0, pieces: undefined });
    return r;
  };
  for (const l of lines) row(l.ms, l.text).count++;
  for (const w of words) if (w && Array.isArray(w.pieces)) {
    const r = row(w.at, w.pieces.map((p) => p.text).join('').trim());
    if (!r.pieces) r.pieces = w.pieces;
  }
  for (const l of lines) { const r = row(l.ms, l.text); l.pieces = r.count === 1 ? r.pieces : undefined; }
  return lines;
}

/** Per-player timing offsets from lines like "Apple Music=1000" (ms) as a Map of lower-case player name → clamped ms. */
export function parsePlayerOffsets(list) {
  const map = new Map();
  for (const raw of Array.isArray(list) ? list : []) {
    const at = String(raw).lastIndexOf('=');
    const value = String(raw).slice(at + 1).trim();
    const ms = Number(value);
    // "Spotify=" (no value) is skipped, not read as 0: Number('') is 0 and would replace the general offset
    if (at < 1 || value === '' || !Number.isFinite(ms)) continue;
    map.set(String(raw).slice(0, at).trim().toLowerCase(), Math.max(-5000, Math.min(5000, Math.round(ms))));
  }
  return map;
}

export function offsetFor(perPlayer, app, general) {
  const own = perPlayer.get(String(app || '').trim().toLowerCase());
  return own === undefined ? general : own;
}
