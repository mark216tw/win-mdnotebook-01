// Tags rendered reading-view blocks with their source line, so outline, search
// and heading links can scroll there.
import { marked } from 'marked';

const countNewlines = (text) => (text.match(/\n/g) || []).length;

export function renderWithLineAnchors(body, lineOffset = 0) {
  const options = { gfm: true, breaks: false };
  const tokens = marked.lexer(body, options);
  let line = lineOffset + 1;
  return tokens
    .map((token) => {
      const start = line;
      line += countNewlines(token.raw);
      if (token.type === 'space') return '';

      const single = [token];
      single.links = tokens.links;
      let attributes = `data-line="${start}"`;
      if (token.type === 'list') {
        let itemLine = start;
        const itemLines = token.items.map((item) => {
          const current = itemLine;
          // A blank line between loose items belongs to the list, not the item.
          itemLine += countNewlines(item.raw.replace(/\n*$/, '\n'));
          if (/\n\n$/.test(item.raw)) itemLine += 1;
          return current;
        });
        attributes += ` data-item-lines="${itemLines.join(',')}"`;
      }
      return marked.parser(single, options).replace(/^(\s*<[a-zA-Z][\w-]*)/, `$1 ${attributes}`);
    })
    .join('');
}

/** Index of the last entry at or before `target`; -1 when all come after it. */
export function pickLineIndex(lines, target) {
  let best = -1;
  for (let i = 0; i < lines.length; i++) {
    if (lines[i] <= target && (best < 0 || lines[i] >= lines[best])) best = i;
  }
  return best;
}
