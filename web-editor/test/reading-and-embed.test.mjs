import test from 'node:test';
import assert from 'node:assert/strict';
import { pickLineIndex, renderWithLineAnchors } from '../src/reading-lines.js';
import { parseImageEmbed, resolveEmbedPath } from '../src/utils.js';

test('blocks carry their source line', () => {
  const html = renderWithLineAnchors('# A\n\ntext\nmore\n\n## B\n```js\nx\n```\n\n## C\n', 3);
  assert.match(html, /<h1 data-line="4">/);
  assert.match(html, /<p data-line="6">/);
  assert.match(html, /<h2 data-line="9">B/);
  assert.match(html, /<pre data-line="10">/);
  assert.match(html, /<h2 data-line="14">C/);
});

test('list items record their own lines', () => {
  assert.match(renderWithLineAnchors('- a\n- b\n  - c\n- d\n'), /data-item-lines="1,2,4"/);
  assert.match(renderWithLineAnchors('- a\n\n- b\n'), /data-item-lines="1,3"/);
});

test('reference links still resolve block by block', () => {
  assert.match(renderWithLineAnchors('[x][r]\n\n[r]: https://example.com\n'), /href="https:\/\/example.com"/);
});

test('picks the closest preceding line', () => {
  assert.equal(pickLineIndex([1, 4, 9], 8), 1);
  assert.equal(pickLineIndex([1, 4, 9], 9), 2);
  assert.equal(pickLineIndex([3], 1), -1);
});

test('only image targets are embeds', () => {
  assert.deepEqual(parseImageEmbed('a b.PNG|300'), { target: 'a b.PNG', width: 300 });
  assert.deepEqual(parseImageEmbed('x.jpg\\|40x20'), { target: 'x.jpg', width: 40 });
  assert.equal(parseImageEmbed('Some note'), null);
});

test('embed resolves by path, then by file name', () => {
  const images = ['very/deep/folder/cat.png', 'attachments/cat.png', 'attachments/bobcat.png'];
  assert.equal(resolveEmbedPath('very/deep/folder/cat.png', images), 'very/deep/folder/cat.png');
  assert.equal(resolveEmbedPath('Cat.png', images), 'attachments/cat.png');
  assert.equal(resolveEmbedPath('dog.png', images), 'dog.png');
});
