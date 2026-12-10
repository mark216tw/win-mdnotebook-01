import * as esbuild from 'esbuild';
import fs from 'node:fs';
import path from 'node:path';

const outDir = path.resolve('..', 'src', 'MDNotebook', 'Assets', 'Web');
const chunksDir = path.join(outDir, 'chunks');
fs.mkdirSync(outDir, { recursive: true });
fs.rmSync(chunksDir, { recursive: true, force: true });

await esbuild.build({
  entryPoints: { 'editor.bundle': 'src/editor.js' },
  bundle: true,
  minify: true,
  splitting: true,
  format: 'esm',
  target: ['edge120'],
  outdir: outDir,
  chunkNames: 'chunks/chunk-[hash]',
});

// Copy KaTeX CSS and fonts for 100% offline math rendering
const katexDist = path.resolve('node_modules', 'katex', 'dist');
fs.copyFileSync(path.join(katexDist, 'katex.min.css'), path.join(outDir, 'katex.min.css'));
const fontsSrc = path.join(katexDist, 'fonts');
const fontsDst = path.join(outDir, 'fonts');
fs.mkdirSync(fontsDst, { recursive: true });
for (const file of fs.readdirSync(fontsSrc)) {
  if (file.endsWith('.woff2')) {
    fs.copyFileSync(path.join(fontsSrc, file), path.join(fontsDst, file));
  }
}

console.log('Built offline editor bundle to', outDir);
