// Which OBS mixer inputs a widget shows (#2685). It lives here, with no imports, so it can be tested
// on its own. Nothing here changes OBS: a hidden input keeps its volume and mute, it is only left
// out of this widget.

/**
 * The inputs to draw, in the order to draw them.
 * With no `shown` (or an empty one) every input is returned in OBS's own order, which is what a
 * saved layout does. With `shown`, only those names are returned, in the order they were picked,
 * and a picked name OBS does not have right now is skipped.
 * Matching is by the input's name, trimmed, because that is the stable thing a person picks; the
 * input's id is what the volume and mute commands send, and it is left untouched.
 */
export function visibleObsInputs(inputs, shown) {
  const list = Array.isArray(inputs) ? inputs.filter(input => input && input.name) : [];
  const want = Array.isArray(shown) ? shown.map(name => String(name).trim()).filter(Boolean) : [];
  if (!want.length) return list;
  const byName = new Map();
  for (const input of list) if (!byName.has(input.name)) byName.set(input.name, input);
  const seen = new Set();
  const out = [];
  for (const name of want) {
    const input = byName.get(name);
    if (!input || seen.has(name)) continue; // a repeated name is the same input, shown once
    seen.add(name);
    out.push(input);
  }
  return out;
}
