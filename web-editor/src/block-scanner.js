// Scan block-level constructs (frontmatter, fenced code, block math, callouts,
// tables) once per document change. The result is selection-independent; the
// CodeMirror StateField reuses it for pure cursor/selection updates so moving
// the caret never rescans the whole document.
export function scanBlockRanges(doc) {
  const blocks = [];
  const lineCount = doc.lines;
  let lineIdx = 1;

  // Frontmatter at line 1
  if (lineCount >= 3 && doc.line(1).text.trim() === '---') {
    for (let i = 2; i <= lineCount; i++) {
      if (doc.line(i).text.trim() === '---') {
        blocks.push({
          type: 'frontmatter',
          from: doc.line(1).from,
          to: doc.line(i).to,
          startLine: 1,
          endLine: i,
        });
        lineIdx = i + 1;
        break;
      }
    }
  }

  // Scan code fences & block math without materializing the full doc string.
  let inFence = false;
  let fenceLang = '';
  let fenceStartLine = 0;
  let inMathBlock = false;
  let mathStartLine = 0;

  for (let i = lineIdx; i <= lineCount; i++) {
    const line = doc.line(i);
    const trimmed = line.text.trim();

    if (!inMathBlock && trimmed.startsWith('```')) {
      if (!inFence) {
        inFence = true;
        fenceLang = trimmed.slice(3).trim().toLowerCase();
        fenceStartLine = i;
      } else {
        inFence = false;
        const startLineObj = doc.line(fenceStartLine);
        const from = startLineObj.from;
        const to = line.to;
        if (fenceLang === 'mermaid') {
          const code = doc.sliceString(startLineObj.to + 1, line.from).trim();
          blocks.push({
            type: 'mermaid',
            from,
            to,
            code,
            startLine: fenceStartLine,
            endLine: i,
          });
        } else {
          const code = doc.sliceString(startLineObj.to + 1, line.from);
          blocks.push({
            type: 'codeblock',
            from,
            to,
            lang: fenceLang,
            code,
            startLine: fenceStartLine,
            endLine: i,
          });
        }
      }
      continue;
    }

    if (!inFence && trimmed === '$$') {
      if (!inMathBlock) {
        inMathBlock = true;
        mathStartLine = i;
      } else {
        inMathBlock = false;
        const startLineObj = doc.line(mathStartLine);
        const from = startLineObj.from;
        const to = line.to;
        const tex = doc.sliceString(startLineObj.to + 1, line.from).trim();
        blocks.push({ type: 'mathblock', from, to, tex });
      }
      continue;
    }

    if (inFence || inMathBlock) {
      continue;
    }

    // Callout block: > [!TYPE] Optional Title
    const calloutMatch = /^\s*>\s*\[!([a-zA-Z]+)\][+-]?(?:\s+(.*))?$/.exec(line.text);
    if (calloutMatch) {
      const startLineObj = line;
      const bodyLines = [];
      let endLine = i;
      while (endLine + 1 <= lineCount) {
        const nextLine = doc.line(endLine + 1);
        if (/^\s*>/.test(nextLine.text)) {
          bodyLines.push(nextLine.text.replace(/^\s*>\s?/, ''));
          endLine++;
        } else {
          break;
        }
      }
      const endLineObj = doc.line(endLine);
      blocks.push({
        type: 'callout',
        from: startLineObj.from,
        to: endLineObj.to,
        startLine: i,
        endLine,
        kind: calloutMatch[1],
        title: (calloutMatch[2] || '').trim(),
        body: bodyLines.join('\n'),
      });
      i = endLine;
      continue;
    }

    // GFM Table block: header line with | followed by separator line
    if (line.text.includes('|') && i + 1 <= lineCount) {
      const nextText = doc.line(i + 1).text;
      if (/^\s*\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)+\|?\s*$/.test(nextText)) {
        const startLineObj = line;
        let endLine = i + 1;
        while (endLine + 1 <= lineCount) {
          const candidate = doc.line(endLine + 1).text;
          if (candidate.trim().length > 0 && candidate.includes('|')) {
            endLine++;
          } else {
            break;
          }
        }
        const endLineObj = doc.line(endLine);
        blocks.push({
          type: 'table',
          from: startLineObj.from,
          to: endLineObj.to,
          startLine: i,
          endLine,
          markdown: doc.sliceString(startLineObj.from, endLineObj.to),
        });
        i = endLine;
        continue;
      }
    }
  }

  return blocks;
}
