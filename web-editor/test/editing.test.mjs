import test from 'node:test';
import assert from 'node:assert/strict';
import { EditorState } from '@codemirror/state';
import {
  applyHeading,
  toggleLinePrefix,
  toggleOrderedList,
  toggleTaskState,
  wrapSelection,
} from '../src/formatting.js';
import { moveTableCell, surroundSelection } from '../src/editing.js';

// `|` marks a cursor; `[` … `]` is not used so Markdown brackets stay literal.
function makeView(doc, anchor = 0, head = anchor) {
  const view = {
    state: EditorState.create({ doc, selection: { anchor, head } }),
    dispatch(spec) {
      view.state = view.state.update(spec).state;
    },
  };
  return view;
}
const text = (view) => view.state.doc.toString();
const selected = (view) => view.state.sliceDoc(view.state.selection.main.from, view.state.selection.main.to);

test('heading on an empty line leaves the cursor after the marker', () => {
  const view = makeView('');
  applyHeading(view, 2);
  assert.equal(text(view), '## ');
  assert.equal(view.state.selection.main.head, 3);
});

test('italic does not strip one level of bold, and toggles bold italic', () => {
  const view = makeView('**word**', 2, 6);
  wrapSelection(view, '*');
  assert.equal(text(view), '***word***');
  wrapSelection(view, '*');
  assert.equal(text(view), '**word**');
});

test('bold wraps the word under the cursor and toggles off', () => {
  const view = makeView('say hello now', 6);
  wrapSelection(view, '**');
  assert.equal(text(view), 'say **hello** now');
  assert.equal(view.state.selection.main.head, 8);
  wrapSelection(view, '**');
  assert.equal(text(view), 'say hello now');
  assert.equal(view.state.selection.main.head, 6);
});

test('formatting keeps trailing spaces outside and unwraps selected markers', () => {
  const view = makeView('word next', 0, 5);
  wrapSelection(view, '**');
  assert.equal(text(view), '**word** next');
  const whole = makeView('~~gone~~', 0, 8);
  wrapSelection(whole, '~~');
  assert.equal(text(whole), 'gone');
});

test('switching list kinds replaces the marker and keeps indentation', () => {
  const view = makeView('- a\n  - b', 0, 9);
  toggleLinePrefix(view, '- [ ] ');
  assert.equal(text(view), '- [ ] a\n  - [ ] b');
  toggleOrderedList(view);
  assert.equal(text(view), '1. a\n  2. b');
  toggleOrderedList(view);
  assert.equal(text(view), 'a\n  b');
});

test('Ctrl+Enter toggles task state', () => {
  const view = makeView('- [ ] a', 7);
  toggleTaskState(view);
  assert.equal(text(view), '- [x] a');
  toggleTaskState(view);
  assert.equal(text(view), '- [ ] a');
});

test('typing a marker over a selection wraps it', () => {
  const view = makeView('abc', 0, 3);
  assert.equal(surroundSelection(view, 0, 3, '「'), true);
  assert.equal(text(view), '「abc」');
  assert.equal(selected(view), 'abc');
  assert.equal(surroundSelection(view, 1, 1, '*'), false);
});

test('Tab walks table cells, skips the delimiter and appends a row', () => {
  const view = makeView('| a | b |\n| --- | --- |\n| c | d |', 2);
  for (const expected of ['b', 'c', 'd']) {
    assert.equal(moveTableCell(view, 1), true);
    assert.equal(selected(view), expected);
  }
  moveTableCell(view, 1);
  assert.equal(text(view), '| a | b |\n| --- | --- |\n| c | d |\n|  |  |');
  assert.equal(view.state.selection.main.head, view.state.doc.line(4).from + 2);
  moveTableCell(view, -1);
  assert.equal(selected(view), 'd');
});

test('Tab outside a table is left to indentation', () => {
  assert.equal(moveTableCell(makeView('plain', 1), 1), false);
});
