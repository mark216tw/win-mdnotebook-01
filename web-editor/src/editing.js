// Typing behaviour: table cell navigation and wrapping a selection by typing a marker.

const SURROUND_PAIRS = {
  '*': '*',
  _: '_',
  '`': '`',
  '~': '~',
  '=': '=',
  $: '$',
  '"': '"',
  '「': '」',
  '『': '』',
  '（': '）',
};

/**
 * Typing a marker over a selection wraps it instead of replacing it. The text
 * stays selected, so typing `*` twice makes it bold.
 */
export function surroundSelection(view, from, to, text) {
  const close = SURROUND_PAIRS[text];
  if (!close || from === to) return false;
  const selected = view.state.sliceDoc(from, to);
  view.dispatch({
    changes: { from, to, insert: `${text}${selected}${close}` },
    selection: { anchor: from + text.length, head: from + text.length + selected.length },
    userEvent: 'input.type',
  });
  return true;
}

const isTableRow = (text) => /^\s*\|.*\|\s*$/.test(text);
const isDelimiterRow = (text) => /^\s*\|(\s*:?-+:?\s*\|)+\s*$/.test(text);

// Cell content ranges of a row, with padding spaces excluded.
function cellsOf(line) {
  const pipes = [];
  for (let i = 0; i < line.text.length; i++) {
    if (line.text[i] === '\\') i++;
    else if (line.text[i] === '|') pipes.push(i);
  }
  const cells = [];
  for (let i = 0; i + 1 < pipes.length; i++) {
    const start = pipes[i] + 1;
    const end = pipes[i + 1];
    const inner = line.text.slice(start, end);
    if (inner.trim()) {
      cells.push({
        from: line.from + start + (inner.length - inner.trimStart().length),
        to: line.from + start + inner.trimEnd().length,
      });
    } else {
      const caret = line.from + start + Math.min(1, inner.length);
      cells.push({ from: caret, to: caret });
    }
  }
  return cells;
}

function selectCell(view, cell) {
  view.dispatch({ selection: { anchor: cell.from, head: cell.to }, scrollIntoView: true });
  return true;
}

/** Tab / Shift+Tab inside a Markdown table. Returns false outside tables. */
export function moveTableCell(view, direction) {
  const { state } = view;
  const head = state.selection.main.head;
  let line = state.doc.lineAt(head);
  if (!isTableRow(line.text) || isDelimiterRow(line.text)) return false;

  const cells = cellsOf(line);
  if (cells.length === 0) return false;
  // The current cell is the first one not entirely before the cursor.
  let index = cells.findIndex((cell) => head <= cell.to);
  if (index === -1) index = cells.length - 1;

  const next = index + direction;
  if (next >= 0 && next < cells.length) return selectCell(view, cells[next]);

  for (let n = line.number + direction; n >= 1 && n <= state.doc.lines; n += direction) {
    const other = state.doc.line(n);
    if (!isTableRow(other.text)) break;
    if (isDelimiterRow(other.text)) continue;
    const otherCells = cellsOf(other);
    return selectCell(view, otherCells[direction > 0 ? 0 : otherCells.length - 1]);
  }

  if (direction < 0) return true;

  // Past the last cell: append an empty row.
  while (line.number < state.doc.lines && isDelimiterRow(state.doc.line(line.number + 1).text)) {
    line = state.doc.line(line.number + 1);
  }
  const row = `\n|${'  |'.repeat(cells.length)}`;
  view.dispatch({
    changes: { from: line.to, insert: row },
    selection: { anchor: line.to + 3 },
    scrollIntoView: true,
    userEvent: 'input',
  });
  return true;
}
