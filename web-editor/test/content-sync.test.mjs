import test from 'node:test';
import assert from 'node:assert/strict';
import { computeMinimalChange } from '../src/utils.js';

const apply = (text, c) => (c ? text.slice(0, c.from) + c.insert + text.slice(c.to) : text);

test('computeMinimalChange reproduces the new text', () => {
  for (const [a, b] of [['', 'abc'], ['abc', ''], ['abc', 'abXc'], ['aaaa', 'aa'], ['aa', 'aaaa'], ['hello world', 'hello there world'], ['中文筆記', '中文新筆記']]) {
    assert.equal(apply(a, computeMinimalChange(a, b)), b, `${a} -> ${b}`);
  }
});

test('computeMinimalChange touches only the edited span', () => {
  assert.equal(computeMinimalChange('same', 'same'), null);
  assert.deepEqual(computeMinimalChange('line1\nline2', 'line1!\nline2'), { from: 5, to: 5, insert: '!' });
});
