// A small Markdown renderer for chat messages. Builds DOM nodes only, never innerHTML.
const el = (tag, ...kids) => { const e = document.createElement(tag); e.append(...kids); return e; };

function inline(text) {
  const out = [];
  const re = /`([^`\n]+)`|\*\*(.+?)\*\*|\*([^*\s](?:[^*\n]*[^*\s])?)\*|\[([^[\]\n]+)\]\([^()\s]+\)/g;
  let at = 0;
  for (const m of text.matchAll(re)) {
    if (m[3] != null) {
      const before = text[m.index - 1] || '', after = text[m.index + m[0].length] || '';
      if (/[\w*]/.test(before) || /[\w*]/.test(after)) continue;
    }
    if (m.index > at) out.push(text.slice(at, m.index));
    if (m[1] != null) out.push(el('code', m[1]));
    else if (m[2] != null) out.push(el('strong', ...inline(m[2])));
    else if (m[3] != null) out.push(el('em', ...inline(m[3])));
    else out.push(el('u', m[4]));
    at = m.index + m[0].length;
  }
  if (at < text.length) out.push(text.slice(at));
  return out;
}

const LIST = /^\s*([-*+]|\d+[.)])\s+(.*)$/;
const FENCE = /^\s*(`{3,})[^`]*$/;
const BLOCK = /^\s*(`{3,}[^`]*$|#{1,6}\s|>|\||[-*+]\s|\d+[.)]\s)/;
const isRule = (l) => /^\s*\|[\s|:-]*$/.test(l) && l.includes('-'); // the row between a table's head and its body
// "\|" is a pipe inside a cell, not the end of it; after "\\" the pipe ends the cell
const cells = (row) => row.trim().replace(/\\[\\|]/g, (m) => m === '\\|' ? '\0' : m).replace(/^\||\|$/g, '').split('|').map((c) => c.trim().replace(/\0/g, '|'));

export function markdown(src) {
  const lines = String(src ?? '').replace(/\r/g, '').split('\n');
  const out = [];
  let i = 0;
  const take = (test) => { const got = []; while (i < lines.length && test(lines[i])) got.push(lines[i++]); return got; };

  while (i < lines.length) {
    const line = lines[i];
    let m;
    if (!line.trim()) { i++; continue; }
    if ((m = line.match(FENCE))) {
      i++;
      // only a run at least as long as the opening one, with nothing after it, closes the block
      const long = m[1].length, closes = (l) => { const c = l.match(/^\s*(`{3,})\s*$/); return !!c && c[1].length >= long; };
      const code = take((l) => !closes(l));
      i++;
      out.push(el('pre', el('code', code.join('\n'))));
    } else if ((m = line.match(/^\s*#{1,6}\s+(.*)$/))) {
      i++;
      out.push(el('h4', ...inline(m[1])));
    } else if (/^\s*>/.test(line)) {
      const quote = take((l) => /^\s*>/.test(l)).map((l) => l.replace(/^\s*>\s?/, ''));
      out.push(el('blockquote', ...inline(quote.join('\n'))));
    } else if (/^\s*\|/.test(line) && isRule(lines[i + 1] || '')) {
      const rows = take((l) => /^\s*\|/.test(l));
      rows.splice(1, 1);
      out.push(el('table', ...rows.map((r, n) => el('tr', ...cells(r).map((c) => el(n ? 'td' : 'th', ...inline(c)))))));
    } else if ((m = line.match(LIST))) {
      const ordered = /\d/.test(m[1]);
      const list = el(ordered ? 'ol' : 'ul');
      if (ordered) list.start = parseInt(m[1], 10);
      for (const item of take((l) => LIST.test(l) && /\d/.test(l.match(LIST)[1]) === ordered)) {
        list.append(el('li', ...inline(item.match(LIST)[2])));
      }
      out.push(list);
    } else {
      i++;
      out.push(el('p', ...inline([line, ...take((l) => l.trim() && !BLOCK.test(l))].join('\n'))));
    }
  }
  return out;
}
