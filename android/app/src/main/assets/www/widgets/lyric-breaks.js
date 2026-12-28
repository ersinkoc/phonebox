// Prefer explicit gap markers and timed word endings. Estimate only when a long break is left.
export function hasWords(line) {
  return !!line?.text?.trim() && !/^(?:[♪♫♬\s]+|\[(?:instrumental|music|interlude|solo)\])$/i.test(line.text.trim());
}

export function breakContext({ lines = [], at = -1 }) {
  function nearest(i, step) {
    while (i >= 0 && i < lines.length) {
      if (hasWords(lines[i])) return lines[i].text.trim();
      i += step;
    }
    return '';
  }
  return [nearest(at, -1), nearest(at + 1, 1)];
}

export function instrumentalGap(state) {
  if (!state) return false;
  if (state.instrumental) return true;
  const { line, pos, next, cues } = state;
  if (!Number.isFinite(pos)) return false;
  // Treat consecutive markers as one rest. Don't flash a visualizer for a short pickup.
  if (!hasWords(line)) {
    const { lines = [], at = -1 } = state;
    let first = at, after = at + 1;
    while (first > 0 && !hasWords(lines[first - 1])) first--;
    while (after < lines.length && !hasWords(lines[after])) after++;
    const start = lines[first]?.ms ?? 0;
    const finish = lines[after]?.ms ?? next;
    return pos >= start && (!Number.isFinite(finish) || finish <= 0 || (pos < finish && finish - start >= 1100));
  }
  if (!Number.isFinite(next) || pos >= next) return false;
  const pieces = line.pieces || cues;
  const last = pieces?.[pieces.length - 1];
  const end = last?.at ?? last?.ms;
  if (Number.isFinite(end) && end >= line.ms) {
    const boundary = end + (last.text?.trim() ? 1300 : 0);
    return pos >= boundary && next - boundary >= 1100;
  }
  const hold = Math.max(4800, Math.min(14000, line.text.trim().split(/\s+/).length * 560 + 1300));
  return next - line.ms >= hold + 2400 && pos - line.ms >= hold;
}
