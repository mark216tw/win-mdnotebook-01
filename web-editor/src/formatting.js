export function wrapSelection(view, prefix, suffix = prefix, placeholder = '') {
  const { from, to } = view.state.selection.main;
  const doc = view.state.doc;
  const selected = view.state.sliceDoc(from, to);

  // Toggle off if already wrapped right around selection
  if (
    from >= prefix.length &&
    to + suffix.length <= doc.length &&
    view.state.sliceDoc(from - prefix.length, from) === prefix &&
    view.state.sliceDoc(to, to + suffix.length) === suffix
  ) {
    view.dispatch({
      changes: [
        { from: from - prefix.length, to: from, insert: '' },
        { from: to, to: to + suffix.length, insert: '' },
      ],
      selection: { anchor: from - prefix.length, head: to - prefix.length },
    });
    return true;
  }

  const inner = selected || placeholder;
  view.dispatch({
    changes: { from, to, insert: `${prefix}${inner}${suffix}` },
    selection: { anchor: from + prefix.length, head: from + prefix.length + inner.length },
  });
  return true;
}

export function applyHeading(view, level) {
  const { from, to } = view.state.selection.main;
  const doc = view.state.doc;
  const startLine = doc.lineAt(from).number;
  const endLine = doc.lineAt(to).number;
  const targetPrefix = `${'#'.repeat(level)} `;
  const changes = [];

  for (let ln = startLine; ln <= endLine; ln++) {
    const line = doc.line(ln);
    const match = /^(#{1,6}\s+)/.exec(line.text);
    if (match) {
      if (match[1] === targetPrefix) {
        changes.push({ from: line.from, to: line.from + match[1].length, insert: '' });
      } else {
        changes.push({ from: line.from, to: line.from + match[1].length, insert: targetPrefix });
      }
    } else {
      changes.push({ from: line.from, to: line.from, insert: targetPrefix });
    }
  }

  view.dispatch({ changes });
  return true;
}

export function toggleLinePrefix(view, prefix) {
  const { from, to } = view.state.selection.main;
  const doc = view.state.doc;
  const startLine = doc.lineAt(from).number;
  const endLine = doc.lineAt(to).number;

  let allHavePrefix = true;
  for (let ln = startLine; ln <= endLine; ln++) {
    if (!doc.line(ln).text.startsWith(prefix)) {
      allHavePrefix = false;
      break;
    }
  }

  const changes = [];
  for (let ln = startLine; ln <= endLine; ln++) {
    const line = doc.line(ln);
    if (allHavePrefix) {
      changes.push({ from: line.from, to: line.from + prefix.length, insert: '' });
    } else if (!line.text.startsWith(prefix)) {
      changes.push({ from: line.from, to: line.from, insert: prefix });
    }
  }

  view.dispatch({ changes });
  return true;
}

export function toggleOrderedList(view) {
  const { from, to } = view.state.selection.main;
  const doc = view.state.doc;
  const startLine = doc.lineAt(from).number;
  const endLine = doc.lineAt(to).number;

  let allOrdered = true;
  for (let ln = startLine; ln <= endLine; ln++) {
    if (!/^\d+\.\s+/.test(doc.line(ln).text)) {
      allOrdered = false;
      break;
    }
  }

  const changes = [];
  let idx = 1;
  for (let ln = startLine; ln <= endLine; ln++) {
    const line = doc.line(ln);
    const match = /^(\d+\.\s+)/.exec(line.text);
    if (allOrdered && match) {
      changes.push({ from: line.from, to: line.from + match[1].length, insert: '' });
    } else if (!match) {
      changes.push({ from: line.from, to: line.from, insert: `${idx}. ` });
      idx++;
    } else {
      idx++;
    }
  }

  view.dispatch({ changes });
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
