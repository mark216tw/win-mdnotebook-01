// Markers that must not be mistaken for half of a longer run (e.g. `*` inside `**`).
function isExactlyWrapped(doc, from, to, prefix, suffix) {
  if (from < prefix.length || to + suffix.length > doc.length) return false;
  if (doc.sliceString(from - prefix.length, from) !== prefix) return false;
  if (doc.sliceString(to, to + suffix.length) !== suffix) return false;
  if (prefix !== '*') return true;

  // Count the asterisks on both sides: 1 = italic, 2 = bold, 3 = bold italic.
  let before = 0;
  while (from - before - 1 >= 0 && doc.sliceString(from - before - 1, from - before) === '*') before++;
  let after = 0;
  while (to + after < doc.length && doc.sliceString(to + after, to + after + 1) === '*') after++;
  return Math.min(before, after) % 2 === 1;
}

// With nothing selected, formatting applies to the word the cursor is inside.
// CJK text has no word separators, so it is left alone.
function wordAround(state, pos) {
  const line = state.doc.lineAt(pos);
  const offset = pos - line.from;
  const before = /[A-Za-z0-9_]*$/.exec(line.text.slice(0, offset))[0];
  const after = /^[A-Za-z0-9_]*/.exec(line.text.slice(offset))[0];
  if (!before || !after) return null;
  return { from: pos - before.length, to: pos + after.length };
}

export function wrapSelection(view, prefix, suffix = prefix, placeholder = '') {
  const selection = view.state.selection.main;
  let { from, to } = selection;
  const doc = view.state.doc;
  let cursorInWord = null;

  if (from === to && !placeholder && prefix !== '[[') {
    const word = wordAround(view.state, from);
    if (word) {
      cursorInWord = from;
      ({ from, to } = word);
    }
  }

  // Keep surrounding spaces outside the markers: `**word **` is not bold.
  const raw = view.state.sliceDoc(from, to);
  if (raw.trim()) {
    from += raw.length - raw.trimStart().length;
    to -= raw.length - raw.trimEnd().length;
  }
  const selected = view.state.sliceDoc(from, to);

  // Toggle off if the markers are part of the selection itself
  if (
    selected.length >= prefix.length + suffix.length &&
    selected.startsWith(prefix) &&
    selected.endsWith(suffix) &&
    isExactlyWrapped(doc, from + prefix.length, to - suffix.length, prefix, suffix)
  ) {
    const inner = selected.slice(prefix.length, selected.length - suffix.length);
    view.dispatch({
      changes: { from, to, insert: inner },
      selection: { anchor: from, head: from + inner.length },
    });
    return true;
  }

  // Toggle off if already wrapped right around selection
  if (isExactlyWrapped(doc, from, to, prefix, suffix)) {
    view.dispatch({
      changes: [
        { from: from - prefix.length, to: from, insert: '' },
        { from: to, to: to + suffix.length, insert: '' },
      ],
      selection:
        cursorInWord === null
          ? { anchor: from - prefix.length, head: to - prefix.length }
          : { anchor: cursorInWord - prefix.length },
    });
    return true;
  }

  const inner = selected || placeholder;
  view.dispatch({
    changes: { from, to, insert: `${prefix}${inner}${suffix}` },
    selection:
      cursorInWord === null
        ? { anchor: from + prefix.length, head: from + prefix.length + inner.length }
        : { anchor: cursorInWord + prefix.length },
  });
  return true;
}

function selectedLines(state) {
  const { from, to } = state.selection.main;
  const start = state.doc.lineAt(from).number;
  let end = state.doc.lineAt(to).number;
  // A selection ending at the very start of a line does not include that line.
  if (end > start && state.doc.line(end).from === to) end--;
  const lines = [];
  for (let n = start; n <= end; n++) lines.push(state.doc.line(n));
  return lines;
}

// Changes made at the cursor must push it past the inserted marker, so that
// applying a heading or list to an empty line leaves the cursor ready to type.
function dispatchLineChanges(view, changes) {
  const changeSet = view.state.changes(changes);
  view.dispatch({ changes: changeSet, selection: view.state.selection.map(changeSet, 1) });
  return true;
}

export function applyHeading(view, level) {
  const targetPrefix = `${'#'.repeat(level)} `;
  const lines = selectedLines(view.state);
  const changes = [];

  for (const line of lines) {
    if (lines.length > 1 && !line.text.trim()) continue;
    const match = /^(#{1,6}\s+)/.exec(line.text);
    const current = match ? match[1] : '';
    const insert = current === targetPrefix ? '' : targetPrefix;
    changes.push({ from: line.from, to: line.from + current.length, insert });
  }

  return dispatchLineChanges(view, changes);
}

const LIST_MARKER = /^(\s*)((?:[-*+]\s+\[[ xX]\]|[-*+]|\d+\.)\s+)?/;

function markerKind(marker) {
  if (!marker) return null;
  if (/\[[ xX]\]/.test(marker)) return 'task';
  return /^\d/.test(marker) ? 'ordered' : 'bullet';
}

// Switches the selected lines to one list kind (or back to plain text), replacing
// whatever list marker they had and keeping their indentation.
function toggleList(view, kind, makeMarker) {
  const lines = selectedLines(view.state);
  const targets = lines.length > 1 ? lines.filter((line) => line.text.trim()) : lines;
  const parsed = targets.map((line) => {
    const match = LIST_MARKER.exec(line.text);
    return { line, indent: match[1].length, marker: match[2] || '' };
  });
  const remove = parsed.every((item) => markerKind(item.marker) === kind);

  let index = 0;
  const changes = parsed.map(({ line, indent, marker }) => {
    index++;
    return {
      from: line.from + indent,
      to: line.from + indent + marker.length,
      insert: remove ? '' : makeMarker(index),
    };
  });

  return dispatchLineChanges(view, changes);
}

export function toggleLinePrefix(view, prefix) {
  if (prefix === '- ') return toggleList(view, 'bullet', () => prefix);
  if (prefix === '- [ ] ') return toggleList(view, 'task', () => prefix);

  const lines = selectedLines(view.state);
  const remove = lines.every((line) => line.text.startsWith(prefix));
  const changes = [];
  for (const line of lines) {
    if (remove) {
      changes.push({ from: line.from, to: line.from + prefix.length, insert: '' });
    } else if (!line.text.startsWith(prefix)) {
      changes.push({ from: line.from, insert: prefix });
    }
  }
  return dispatchLineChanges(view, changes);
}

export function toggleOrderedList(view) {
  return toggleList(view, 'ordered', (index) => `${index}. `);
}

/** Ctrl+Enter: tick or untick tasks; turns other lines into tasks. */
export function toggleTaskState(view) {
  const lines = selectedLines(view.state);
  const tasks = lines
    .map((line) => ({ line, match: /^(\s*[-*+]\s+\[)([ xX])\]/.exec(line.text) }))
    .filter((item) => item.match);

  if (tasks.length === 0) return toggleLinePrefix(view, '- [ ] ');

  const next = tasks.every((item) => item.match[2] !== ' ') ? ' ' : 'x';
  view.dispatch({
    changes: tasks.map(({ line, match }) => {
      const from = line.from + match[1].length;
      return { from, to: from + 1, insert: next };
    }),
  });
  return true;
}

export function insertBlockSnippet(view, snippet, selectStartOffset = snippet.length, selectEndOffset = snippet.length) {
  const { from, to } = view.state.selection.main;
  const line = view.state.doc.lineAt(from);
  const leadingNewline = line.from < from && line.text.trim().length > 0 ? '\n\n' : '';
  const insertText = `${leadingNewline}${snippet}`;
  const basePos = from + leadingNewline.length;
  view.dispatch({
    changes: { from, to, insert: insertText },
    selection: { anchor: basePos + selectStartOffset, head: basePos + selectEndOffset },
  });
  return true;
}

export function insertMarkdownLink(view, isImage) {
  const { from, to } = view.state.selection.main;
  const selected = view.state.sliceDoc(from, to);
  const prefix = isImage ? '![' : '[';
  const defaultLabel = isImage ? '圖片說明' : '連結文字';
  const defaultUrl = isImage ? 'attachments/image.png' : 'https://';
  const label = selected || defaultLabel;
  const insertText = `${prefix}${label}](${defaultUrl})`;
  const urlStart = from + prefix.length + label.length + 2;
  const labelStart = from + prefix.length;

  view.dispatch({
    changes: { from, to, insert: insertText },
    selection: selected
      ? { anchor: urlStart, head: urlStart + defaultUrl.length }
      : { anchor: labelStart, head: labelStart + defaultLabel.length },
  });
  return true;
}

export function insertCodeBlock(view) {
  const { from, to } = view.state.selection.main;
  const selected = view.state.sliceDoc(from, to);
  if (selected) {
    const snippet = `\`\`\`\n${selected}\n\`\`\``;
    return insertBlockSnippet(view, snippet, 3, 3);
  }
  const snippet = '```\n\n```';
  return insertBlockSnippet(view, snippet, 3, 3);
}
