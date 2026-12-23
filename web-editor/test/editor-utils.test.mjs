import test from 'node:test';
import assert from 'node:assert/strict';
import { escapeHtml, getCalloutMeta, getTodayIsoDate, resolveVaultAssetUrl } from '../src/utils.js';
import { scanBlockRanges } from '../src/block-scanner.js';

function createMockDoc(text) {
  const lines = text.split('\n');
  const offsets = [];
  let pos = 0;
  for (const line of lines) {
    offsets.push({ from: pos, to: pos + line.length, text: line });
    pos += line.length + 1;
  }
  return {
    lines: lines.length,
    line(n) {
      return offsets[n - 1];
    },
    sliceString(from, to) {
      return text.slice(from, to);
    },
  };
}

test('escapeHtml escapes special HTML characters', () => {
  assert.equal(escapeHtml('<a href="x">&</a>'), '&lt;a href=&quot;x&quot;&gt;&amp;&lt;/a&gt;');
});

test('resolveVaultAssetUrl keeps external and encodes local paths', () => {
  assert.equal(resolveVaultAssetUrl(''), '');
  assert.equal(resolveVaultAssetUrl('https://example.com/a.png'), 'https://example.com/a.png');
  assert.equal(resolveVaultAssetUrl('data:image/png;base64,abc'), 'data:image/png;base64,abc');
  assert.equal(
    resolveVaultAssetUrl('\\attachments\\my image.png'),
    'https://vault.mdnotebook/attachments/my%20image.png',
  );
});

test('getCalloutMeta returns known metadata and falls back cleanly', () => {
  assert.equal(getCalloutMeta('WARNING').cls, 'warning');
  assert.equal(getCalloutMeta('custom').label, 'custom');
  assert.equal(getCalloutMeta('custom').cls, 'note');
});

test('getTodayIsoDate formats YYYY-MM-DD', () => {
  assert.equal(getTodayIsoDate(new Date(2026, 0, 5)), '2026-01-05');
});

test('scanBlockRanges detects frontmatter, mermaid, codeblock, mathblock, callout, and table', () => {
  const md = [
    '---',
    'title: Demo',
    '---',
    '',
    '```mermaid',
    'flowchart TD',
    '  A --> B',
    '```',
    '',
    '```js',
    'const x = 1;',
    '```',
    '',
    '$$',
    'E = mc^2',
    '$$',
    '',
    '> [!TIP] Hint',
    '> Line 1',
    '',
    '| A | B |',
    '| --- | --- |',
    '| 1 | 2 |',
  ].join('\n');

  const blocks = scanBlockRanges(createMockDoc(md));
  assert.deepEqual(
    blocks.map((b) => b.type),
    ['frontmatter', 'mermaid', 'codeblock', 'mathblock', 'callout', 'table'],
  );
  assert.equal(blocks[2].lang, 'js');
  assert.equal(blocks[3].tex, 'E = mc^2');
  assert.equal(blocks[4].kind, 'TIP');
  assert.equal(blocks[4].title, 'Hint');
  assert.equal(blocks[4].body, 'Line 1');
});

test('scanBlockRanges ignores fences and math markers inside each other', () => {
  const md = [
    '```md',
    '$$',
    'not math',
    '$$',
    '```',
  ].join('\n');
  const blocks = scanBlockRanges(createMockDoc(md));
  assert.equal(blocks.length, 1);
  assert.equal(blocks[0].type, 'codeblock');
  assert.equal(blocks[0].lang, 'md');
});
