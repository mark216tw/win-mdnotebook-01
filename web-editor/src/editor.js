import { EditorState, StateField, StateEffect, RangeSetBuilder } from '@codemirror/state';
import {
  EditorView,
  Decoration,
  WidgetType,
  ViewPlugin,
  keymap,
  drawSelection,
  highlightActiveLine,
} from '@codemirror/view';
import { defaultKeymap, history, historyKeymap, indentWithTab, undo, redo } from '@codemirror/commands';
import { searchKeymap, highlightSelectionMatches, openSearchPanel } from '@codemirror/search';
import { markdown, markdownLanguage } from '@codemirror/lang-markdown';
import { languages } from '@codemirror/language-data';
import { syntaxHighlighting, HighlightStyle, bracketMatching } from '@codemirror/language';
import { autocompletion } from '@codemirror/autocomplete';
import { tags } from '@lezer/highlight';
import katex from 'katex';
import { marked } from 'marked';

// --- Global State ---
let currentMode = 'live'; // 'live' | 'source' | 'reading'
let isDarkTheme = false;
let suppressEmit = false;
let lastEmittedContent = null;
let noteCompletions = [];
let tagCompletions = [];
let mermaidCounter = 0;
let mermaidInstance = null;
let mermaidLoadPromise = null;
let cachedKatexCss = null;
let currentDocId = null;

const MAX_MERMAID_CACHE = 100;
const mermaidSvgCache = new Map();
const MAX_DOC_SESSIONS = 40;
const docSessions = new Map();

function cacheMermaidSvg(key, svg) {
  if (mermaidSvgCache.has(key)) {
    mermaidSvgCache.delete(key);
  }
  mermaidSvgCache.set(key, svg);
  if (mermaidSvgCache.size > MAX_MERMAID_CACHE) {
    const oldestKey = mermaidSvgCache.keys().next().value;
    if (oldestKey !== undefined) {
      mermaidSvgCache.delete(oldestKey);
    }
  }
}

async function getMermaid() {
  if (mermaidInstance) {
    return mermaidInstance;
  }
  if (!mermaidLoadPromise) {
    mermaidLoadPromise = import('mermaid').then((mod) => {
      const m = mod.default || mod;
      m.initialize({
        startOnLoad: false,
        theme: isDarkTheme ? 'dark' : 'default',
        securityLevel: 'strict',
      });
      mermaidInstance = m;
      return m;
    });
  }
  return mermaidLoadPromise;
}

const setModeEffect = StateEffect.define();

function postToHost(payload) {
  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.postMessage(payload);
  }
}

let cursorStatsTimer = null;
let lastCursorStatsKey = '';

function postCursorStats(force = false) {
  if (!editorView) return;
  const state = editorView.state;
  const sel = state.selection.main;
  const lineInfo = state.doc.lineAt(sel.head);
  const line = lineInfo.number;
  const column = sel.head - lineInfo.from + 1;
  const selectedCharacters = Math.abs(sel.to - sel.from);
  const key = `${line}:${column}:${selectedCharacters}`;
  if (!force && key === lastCursorStatsKey) return;
  lastCursorStatsKey = key;
  postToHost({ type: 'cursorStats', line, column, selectedCharacters });
}

function scheduleCursorStats() {
  if (cursorStatsTimer !== null) return;
  cursorStatsTimer = setTimeout(() => {
    cursorStatsTimer = null;
    postCursorStats();
  }, 80);
}

function resolveVaultAssetUrl(rawPath) {
  if (!rawPath) return '';
  if (/^(https?:|data:|blob:)/i.test(rawPath)) return rawPath;
  const cleaned = rawPath.replace(/\\/g, '/').replace(/^\/+/, '');
  return `https://vault.mdnotebook/${encodeURI(cleaned)}`;
}

// --- Custom Widgets for Live Preview ---

class CheckboxWidget extends WidgetType {
  constructor(checked, pos) {
    super();
    this.checked = checked;
    this.pos = pos;
  }
  eq(other) {
    return other.checked === this.checked && other.pos === this.pos;
  }
  toDOM(view) {
    const input = document.createElement('input');
    input.type = 'checkbox';
    input.className = 'md-live-checkbox';
    input.checked = this.checked;
    input.addEventListener('mousedown', (e) => {
      e.preventDefault();
      const nextChar = this.checked ? ' ' : 'x';
      view.dispatch({
        changes: { from: this.pos + 1, to: this.pos + 2, insert: nextChar },
      });
    });
    return input;
  }
}

class WikiLinkWidget extends WidgetType {
  constructor(target, anchor, label) {
    super();
    this.target = target;
    this.anchor = anchor;
    this.label = label;
  }
  eq(other) {
    return other.target === this.target && other.anchor === this.anchor && other.label === this.label;
  }
  toDOM() {
    const span = document.createElement('a');
    span.className = 'md-wikilink';
    span.textContent = this.label;
    span.title = this.anchor ? `${this.target}#${this.anchor}` : this.target;
    span.addEventListener('mousedown', (e) => {
      e.preventDefault();
      e.stopPropagation();
      postToHost({
        type: 'openWikiLink',
        target: this.target,
        anchor: this.anchor || null,
      });
    });
    return span;
  }
}

function focusWidgetSource(view, dom, isBlock) {
  if (!view || !dom) return;
  try {
    const pos = view.posAtDOM(dom);
    const doc = view.state.doc;
    let targetPos = pos;
    if (isBlock) {
      const line = doc.lineAt(pos);
      targetPos = line.to + 1 <= doc.length ? line.to + 1 : pos;
    } else {
      targetPos = Math.min(pos + 1, doc.length);
    }
    view.focus();
    view.dispatch({
      selection: { anchor: targetPos },
      scrollIntoView: true,
    });
  } catch {
    // Ignore if widget DOM was detached before click resolved
  }
}

class MathWidget extends WidgetType {
  constructor(tex, displayMode) {
    super();
    this.tex = tex;
    this.displayMode = displayMode;
  }
  eq(other) {
    return other.tex === this.tex && other.displayMode === this.displayMode;
  }
  toDOM(view) {
    const el = document.createElement(this.displayMode ? 'div' : 'span');
    el.className = this.displayMode ? 'md-math-block' : 'md-math-inline';
    try {
      katex.render(this.tex, el, {
        displayMode: this.displayMode,
        throwOnError: false,
      });
    } catch {
      el.textContent = this.tex;
    }
    el.addEventListener('mousedown', (e) => {
      if (e.button !== 0) return;
      e.preventDefault();
      e.stopPropagation();
      focusWidgetSource(view, el, this.displayMode);
    });
    return el;
  }
}

class ImageWidget extends WidgetType {
  constructor(alt, src) {
    super();
    this.alt = alt;
    this.src = src;
  }
  eq(other) {
    return other.alt === this.alt && other.src === this.src;
  }
  toDOM(view) {
    const wrap = document.createElement('div');
    wrap.className = 'md-image-preview';
    const img = document.createElement('img');
    img.src = resolveVaultAssetUrl(this.src);
    img.alt = this.alt;
    img.loading = 'lazy';
    const remeasure = () => {
      if (view) {
        view.requestMeasure();
      }
    };
    img.addEventListener('load', remeasure);
    img.addEventListener('error', remeasure);
    wrap.addEventListener('mousedown', (e) => {
      if (e.button !== 0) return;
      e.preventDefault();
      e.stopPropagation();
      focusWidgetSource(view, wrap, false);
    });
    wrap.appendChild(img);
    return wrap;
  }
}

class MermaidWidget extends WidgetType {
  constructor(code, dark) {
    super();
    this.code = code;
    this.dark = dark;
  }
  eq(other) {
    return other.code === this.code && other.dark === this.dark;
  }
  toDOM(view) {
    const outer = document.createElement('div');
    outer.className = 'md-mermaid-widget';
    outer.addEventListener('mousedown', (e) => {
      if (e.button !== 0) return;
      e.preventDefault();
      e.stopPropagation();
      focusWidgetSource(view, outer, true);
    });
    const container = document.createElement('div');
    container.className = 'md-mermaid-block';
    outer.appendChild(container);
    const cacheKey = `${this.dark ? 'd' : 'l'}\0${this.code}`;
    const remeasure = () => {
      if (!view) return;
      view.requestMeasure();
      requestAnimationFrame(() => view.requestMeasure());
    };

    const cachedSvg = mermaidSvgCache.get(cacheKey);
    if (cachedSvg) {
      container.innerHTML = cachedSvg;
      requestAnimationFrame(remeasure);
      return outer;
    }

    const id = `mmd-${++mermaidCounter}`;
    getMermaid()
      .then((m) => m.render(id, this.code))
      .then(({ svg }) => {
        cacheMermaidSvg(cacheKey, svg);
        container.innerHTML = svg;
        remeasure();
      })
      .catch((err) => {
        container.textContent = `Mermaid 語法錯誤：${err.message || err}`;
        remeasure();
      });
    return outer;
  }
}

class HrWidget extends WidgetType {
  toDOM() {
    const hr = document.createElement('hr');
    hr.className = 'md-live-hr';
    return hr;
  }
}

// --- Live Preview Decoration Builder ---

function selectionIntersects(state, from, to) {
  for (const range of state.selection.ranges) {
    if (range.from <= to && range.to >= from) {
      return true;
    }
  }
  return false;
}

// Scan block-level constructs (frontmatter, fenced code, block math) once per
// document change. The result is selection-independent; the field below reuses
// it for pure cursor/selection updates so moving the caret never rescans the
// whole document.
function scanBlockRanges(doc) {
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
          blocks.push({
            type: 'codeblock',
            from,
            to,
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
    }
  }

  return blocks;
}

function buildBlockDecorations(state, rawBlocks) {
  if (currentMode !== 'live') {
    return { raw: rawBlocks, decorations: Decoration.none, hiddenRanges: [] };
  }

  const doc = state.doc;
  const hiddenRanges = [];
  const decos = [];

  const addLineDecorations = (block, className) => {
    for (let ln = block.startLine; ln <= block.endLine; ln++) {
      const lineFrom = doc.line(ln).from;
      decos.push({
        from: lineFrom,
        to: lineFrom,
        deco: Decoration.line({ class: className }),
      });
    }
  };

  for (const blk of rawBlocks) {
    if (blk.type === 'mermaid') {
      if (!selectionIntersects(state, blk.from, blk.to)) {
        hiddenRanges.push(blk);
        decos.push({
          from: blk.from,
          to: blk.to,
          deco: Decoration.replace({ widget: new MermaidWidget(blk.code, isDarkTheme), block: true }),
        });
      } else {
        // While editing a mermaid block, show its source with code styling.
        hiddenRanges.push(blk);
        addLineDecorations(blk, 'md-codeblock-line');
      }
    } else if (blk.type === 'mathblock') {
      if (!selectionIntersects(state, blk.from, blk.to)) {
        hiddenRanges.push(blk);
        decos.push({
          from: blk.from,
          to: blk.to,
          deco: Decoration.replace({ widget: new MathWidget(blk.tex, true), block: true }),
        });
      }
    } else if (blk.type === 'frontmatter') {
      if (!selectionIntersects(state, blk.from, blk.to)) {
        hiddenRanges.push(blk);
        addLineDecorations(blk, 'md-frontmatter-line');
      }
    } else if (blk.type === 'codeblock') {
      hiddenRanges.push(blk);
      addLineDecorations(blk, 'md-codeblock-line');
    }
  }

  return { raw: rawBlocks, decorations: finalizeDecorations(decos), hiddenRanges };
}

function finalizeDecorations(decos) {
  const builder = new RangeSetBuilder();
  decos.sort((a, b) => a.from - b.from || a.to - b.to);
  let lastReplaceEnd = -1;
  for (const item of decos) {
    const isLine = item.from === item.to && item.deco.spec?.class && !item.deco.spec?.widget;
    const isReplace = item.deco.spec?.replace !== undefined || item.deco.spec?.widget !== undefined || (item.from < item.to && !item.deco.spec?.class);
    if (!isLine && item.from < lastReplaceEnd) {
      continue;
    }
    try {
      builder.add(item.from, item.to, item.deco);
      if (isReplace && item.to > lastReplaceEnd) {
        lastReplaceEnd = item.to;
      }
    } catch {
      // Skip any rare overlapping decoration
    }
  }
  return builder.finish();
}

const liveBlockField = StateField.define({
  create(state) {
    return buildBlockDecorations(state, scanBlockRanges(state.doc));
  },
  update(value, tr) {
    if (tr.docChanged) {
      return buildBlockDecorations(tr.state, scanBlockRanges(tr.state.doc));
    }
    if (tr.selection || tr.effects.some((e) => e.is(setModeEffect))) {
      // Document is unchanged: reuse the cached block ranges instead of
      // rescanning every line on each cursor move or selection change.
      return buildBlockDecorations(tr.state, value.raw);
    }
    return value;
  },
  provide: (f) => EditorView.decorations.from(f, (v) => v.decorations),
});

function buildVisibleInlineDecorations(view) {
  if (currentMode !== 'live') {
    return Decoration.none;
  }

  const state = view.state;
  const doc = state.doc;
  const hiddenRanges = state.field(liveBlockField).hiddenRanges;
  const isInsideReplacedBlock = (pos) =>
    hiddenRanges.some((r) => pos >= r.from && pos <= r.to);

  const decos = [];
  const visitedLines = new Set();

  for (const { from: rangeFrom, to: rangeTo } of view.visibleRanges) {
    const startLine = doc.lineAt(rangeFrom).number;
    const endLine = doc.lineAt(rangeTo).number;
    for (let i = startLine; i <= endLine; i++) {
      if (visitedLines.has(i)) continue;
      visitedLines.add(i);

      const line = doc.line(i);
      if (isInsideReplacedBlock(line.from)) continue;

      const text = line.text;
      const cursorOnLine = selectionIntersects(state, line.from, line.to);

      // Headings
      const hMatch = /^(#{1,6})\s+/.exec(text);
      if (hMatch) {
        const level = hMatch[1].length;
        decos.push({
          from: line.from,
          to: line.from,
          deco: Decoration.line({ class: `md-h${level}` }),
        });
        if (!cursorOnLine) {
          decos.push({
            from: line.from,
            to: line.from + hMatch[0].length,
            deco: Decoration.replace({}),
          });
        }
      }

      // Blockquote
      if (/^\s*>\s?/.test(text)) {
        decos.push({
          from: line.from,
          to: line.from,
          deco: Decoration.line({ class: 'md-blockquote-line' }),
        });
      }

      // Horizontal rule
      if (/^\s*(---|\*\*\*|___)\s*$/.test(text) && !cursorOnLine) {
        decos.push({
          from: line.from,
          to: line.to,
          deco: Decoration.replace({ widget: new HrWidget() }),
        });
        continue;
      }

      // Task list checkbox
      const cbMatch = /^(\s*[-*+]\s+)(\[([ xX])\])/.exec(text);
      if (cbMatch && !cursorOnLine) {
        const boxStart = line.from + cbMatch[1].length;
        const boxEnd = boxStart + cbMatch[2].length;
        const isChecked = cbMatch[3].toLowerCase() === 'x';
        decos.push({
          from: boxStart,
          to: boxEnd,
          deco: Decoration.replace({ widget: new CheckboxWidget(isChecked, boxStart) }),
        });
        if (isChecked) {
          decos.push({
            from: boxEnd,
            to: line.to,
            deco: Decoration.mark({ class: 'md-task-done' }),
          });
        }
      }

      // Collect inline code spans first so other inline parsers skip them
      const inlineCodeRanges = [];
      const codeRegex = /`([^`\n]+?)`/g;
      let m;
      while ((m = codeRegex.exec(text)) !== null) {
        const from = line.from + m.index;
        const to = from + m[0].length;
        inlineCodeRanges.push({ from, to });
        decos.push({ from, to, deco: Decoration.mark({ class: 'md-inline-code' }) });
        if (!selectionIntersects(state, from, to)) {
          decos.push({ from, to: from + 1, deco: Decoration.replace({}) });
          decos.push({ from: to - 1, to, deco: Decoration.replace({}) });
        }
      }

      const isInsideInlineCode = (from, to) =>
        inlineCodeRanges.some((r) => from < r.to && to > r.from);

      // Inline images ![alt](src)
      const imgRegex = /!\[([^\]]*)\]\(([^)]+)\)/g;
      while ((m = imgRegex.exec(text)) !== null) {
        const from = line.from + m.index;
        const to = from + m[0].length;
        if (!isInsideInlineCode(from, to) && !selectionIntersects(state, from, to)) {
          decos.push({
            from,
            to,
            deco: Decoration.replace({ widget: new ImageWidget(m[1], m[2]) }),
          });
        }
      }

      // WikiLinks [[target#anchor|alias]]
      const wikiRegex = /\[\[([^\]|#\r\n]+)(?:#([^\]|\r\n]+))?(?:\|([^\]\r\n]+))?\]\]/g;
      while ((m = wikiRegex.exec(text)) !== null) {
        const from = line.from + m.index;
        const to = from + m[0].length;
        if (!isInsideInlineCode(from, to) && !selectionIntersects(state, from, to)) {
          const target = m[1].trim();
          const anchor = m[2] ? m[2].trim() : null;
          const label = m[3] ? m[3].trim() : (anchor ? `${target} > ${anchor}` : target);
          decos.push({
            from,
            to,
            deco: Decoration.replace({ widget: new WikiLinkWidget(target, anchor, label) }),
          });
        }
      }

      // Inline Math $...$
      const mathRegex = /(?<!\$)\$([^$\n]+?)\$(?!\$)/g;
      while ((m = mathRegex.exec(text)) !== null) {
        const from = line.from + m.index;
        const to = from + m[0].length;
        if (!isInsideInlineCode(from, to) && !selectionIntersects(state, from, to)) {
          decos.push({
            from,
            to,
            deco: Decoration.replace({ widget: new MathWidget(m[1].trim(), false) }),
          });
        }
      }

      // Bold **text**
      const boldRegex = /\*\*([^*\n]+?)\*\*/g;
      while ((m = boldRegex.exec(text)) !== null) {
        const from = line.from + m.index;
        const to = from + m[0].length;
        if (isInsideInlineCode(from, to)) continue;
        decos.push({ from, to, deco: Decoration.mark({ class: 'md-bold' }) });
        if (!selectionIntersects(state, from, to)) {
          decos.push({ from, to: from + 2, deco: Decoration.replace({}) });
          decos.push({ from: to - 2, to, deco: Decoration.replace({}) });
        }
      }

      // Strikethrough ~~text~~
      const strikeRegex = /~~([^~\n]+?)~~/g;
      while ((m = strikeRegex.exec(text)) !== null) {
        const from = line.from + m.index;
        const to = from + m[0].length;
        if (isInsideInlineCode(from, to)) continue;
        decos.push({ from, to, deco: Decoration.mark({ class: 'md-strike' }) });
        if (!selectionIntersects(state, from, to)) {
          decos.push({ from, to: from + 2, deco: Decoration.replace({}) });
          decos.push({ from: to - 2, to, deco: Decoration.replace({}) });
        }
      }

      // Highlight ==text==
      const highlightRegex = /==([^=\n]+?)==/g;
      while ((m = highlightRegex.exec(text)) !== null) {
        const from = line.from + m.index;
        const to = from + m[0].length;
        if (isInsideInlineCode(from, to)) continue;
        decos.push({ from, to, deco: Decoration.mark({ class: 'md-highlight' }) });
        if (!selectionIntersects(state, from, to)) {
          decos.push({ from, to: from + 2, deco: Decoration.replace({}) });
          decos.push({ from: to - 2, to, deco: Decoration.replace({}) });
        }
      }

      // Inline tags #tag (skip headings)
      if (!hMatch) {
        const tagRegex = /(^|\s)(#[\p{L}\p{N}_][\p{L}\p{N}_\-/]*)/gu;
        while ((m = tagRegex.exec(text)) !== null) {
          const tagText = m[2];
          if (/^#[0-9a-fA-F]{3,8}$/.test(tagText)) continue;
          const from = line.from + m.index + m[1].length;
          const to = from + tagText.length;
          if (isInsideInlineCode(from, to)) continue;
          decos.push({ from, to, deco: Decoration.mark({ class: 'md-tag-pill' }) });
        }
      }
    }
  }

  return finalizeDecorations(decos);
}

const liveInlinePlugin = ViewPlugin.fromClass(
  class {
    constructor(view) {
      this.decorations = buildVisibleInlineDecorations(view);
    }
    update(update) {
      if (
        update.docChanged ||
        update.viewportChanged ||
        update.selectionSet ||
        update.transactions.some((tr) => tr.effects.some((e) => e.is(setModeEffect)))
      ) {
        this.decorations = buildVisibleInlineDecorations(update.view);
      }
    }
  },
  {
    decorations: (v) => v.decorations,
  }
);

// --- Autocomplete for [[WikiLinks]] and #tags ---

function mdNotebookAutocomplete(context) {
  const wikiMatch = context.matchBefore(/\[\[[^\]\n]*$/);
  if (wikiMatch) {
    const query = wikiMatch.text.slice(2).toLowerCase();
    const options = noteCompletions
      .filter((n) => n.name.toLowerCase().includes(query) || (n.aliases || []).some((a) => a.toLowerCase().includes(query)))
      .slice(0, 25)
      .map((n) => ({
        label: n.name,
        detail: n.path,
        apply: `[[${n.name}]]`,
      }));
    return { from: wikiMatch.from, options };
  }

  const tagMatch = context.matchBefore(/#[\p{L}\p{N}_\-/]*$/u);
  if (tagMatch) {
    const query = tagMatch.text.slice(1).toLowerCase();
    const options = tagCompletions
      .filter((t) => t.toLowerCase().includes(query))
      .slice(0, 25)
      .map((t) => ({
        label: `#${t}`,
        apply: `#${t}`,
      }));
    return { from: tagMatch.from, options };
  }

  return null;
}

// --- Syntax Highlighting ---

const mdHighlightStyle = HighlightStyle.define([
  { tag: tags.heading, fontWeight: '700', color: 'var(--md-text-primary)' },
  { tag: tags.strong, fontWeight: '700' },
  { tag: tags.emphasis, fontStyle: 'italic' },
  { tag: tags.strikethrough, textDecoration: 'line-through' },
  { tag: tags.link, color: 'var(--md-link)' },
  { tag: tags.url, color: 'var(--md-link)' },
  { tag: tags.monospace, fontFamily: "'Cascadia Code', Consolas, monospace" },
  { tag: tags.quote, color: 'var(--md-text-secondary)', fontStyle: 'italic' },
  { tag: tags.keyword, color: 'var(--md-accent)' },
  { tag: tags.string, color: '#2ea043' },
  { tag: tags.comment, color: 'var(--md-text-muted)', fontStyle: 'italic' },
]);

// --- Formatting Helper Commands ---

function wrapSelection(view, prefix, suffix = prefix, placeholder = '') {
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

function applyHeading(view, level) {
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

function toggleLinePrefix(view, prefix) {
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

function toggleOrderedList(view) {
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

function insertBlockSnippet(view, snippet, selectStartOffset = snippet.length, selectEndOffset = snippet.length) {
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

function insertMarkdownLink(view, isImage) {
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

function insertCodeBlock(view) {
  const { from, to } = view.state.selection.main;
  const selected = view.state.sliceDoc(from, to);
  if (selected) {
    const snippet = `\`\`\`\n${selected}\n\`\`\``;
    return insertBlockSnippet(view, snippet, 3, 3);
  }
  const snippet = '```\n\n```';
  return insertBlockSnippet(view, snippet, 3, 3);
}

const customKeymap = keymap.of([
  { key: 'Mod-b', run: (v) => wrapSelection(v, '**') },
  { key: 'Mod-i', run: (v) => wrapSelection(v, '*') },
  { key: 'Mod-Shift-x', run: (v) => wrapSelection(v, '~~') },
  { key: 'Mod-Shift-h', run: (v) => wrapSelection(v, '==') },
  { key: 'Mod-k', run: (v) => wrapSelection(v, '[[', ']]') },
  {
    key: 'Mod-s',
    run: () => {
      postToHost({ type: 'saveRequested' });
      return true;
    },
  },
]);

// --- Reading Mode Renderer ---

async function renderReadingView(markdownText) {
  const readingEl = document.getElementById('reading-view');
  if (!readingEl) return;

  // Strip YAML frontmatter for clean reading view and render as pills
  let body = markdownText;
  let fmHtml = '';
  const fmMatch = /^---\r?\n([\s\S]*?)\r?\n---\r?\n?/.exec(body);
  if (fmMatch) {
    body = body.slice(fmMatch[0].length);
    const lines = fmMatch[1].split(/\r?\n/).filter((l) => l.trim());
    fmHtml = `<div class="reading-frontmatter">${lines.map((l) => `<span class="fm-chip">${escapeHtml(l)}</span>`).join('')}</div>`;
  }

  // Protect fenced code blocks and inline code spans before custom syntax replacement
  const protectedBlocks = [];
  const maskToken = (text) => {
    const idx = protectedBlocks.length;
    protectedBlocks.push(text);
    return `MDNBPROTECTED${idx}TOKEN`;
  };

  body = body.replace(/(^|\r?\n)([ \t]*(`{3,}|~{3,})[^\r\n]*\r?\n[\s\S]*?\r?\n[ \t]*\3[ \t]*(?=\r?\n|$))/g, (_, prefix, block) => {
    return `${prefix}${maskToken(block)}`;
  });

  body = body.replace(/(`+)([^`\r\n]+?)\1/g, (match) => maskToken(match));

  // Replace WikiLinks with safe placeholders so marked never escapes or breaks them
  const wikiLinks = [];
  body = body.replace(/\[\[([^\]|#\r\n]+)(?:#([^\]|\r\n]+))?(?:\|([^\]\r\n]+))?\]\]/g, (_, target, anchor, alias) => {
    const idx = wikiLinks.length;
    const cleanTarget = target.trim();
    const cleanAnchor = (anchor || '').trim();
    const label = (alias || (cleanAnchor ? `${cleanTarget} > ${cleanAnchor}` : cleanTarget)).trim();
    wikiLinks.push({ target: cleanTarget, anchor: cleanAnchor, label });
    return `MDNBWIKILINK${idx}TOKEN`;
  });

  // Replace block math $$...$$
  const mathBlocks = [];
  body = body.replace(/\$\$\r?\n([\s\S]*?)\r?\n\$\$/g, (_, tex) => {
    const idx = mathBlocks.length;
    mathBlocks.push(tex.trim());
    return `\n<div class="reading-math-block" data-math-idx="${idx}"></div>\n`;
  });

  // Replace inline math $...$
  const inlineMaths = [];
  body = body.replace(/(?<!\$)\$([^$\n]+?)\$(?!\$)/g, (_, tex) => {
    const idx = inlineMaths.length;
    inlineMaths.push(tex.trim());
    return `<span class="reading-math-inline" data-inline-math-idx="${idx}"></span>`;
  });

  // Replace inline highlight ==text==
  body = body.replace(/==([^=\n]+?)==/g, '<mark class="md-highlight">$1</mark>');

  // Restore protected code blocks & inline code spans before marked parses them
  body = body.replace(/MDNBPROTECTED(\d+)TOKEN/g, (_, idx) => protectedBlocks[Number(idx)]);

  let html = await marked.parse(body, { gfm: true, breaks: false });
  html = sanitizeHtml(html);
  html = html.replace(/MDNBWIKILINK(\d+)TOKEN/g, (_, idx) => {
    const item = wikiLinks[Number(idx)];
    if (!item) return '';
    return `<a class="md-wikilink" href="#" data-wiki-target="${escapeHtml(item.target)}" data-wiki-anchor="${escapeHtml(item.anchor)}">${escapeHtml(item.label)}</a>`;
  });
  readingEl.innerHTML = fmHtml + html;

  // Resolve local vault images
  readingEl.querySelectorAll('img').forEach((img) => {
    const raw = img.getAttribute('src');
    if (raw) img.src = resolveVaultAssetUrl(raw);
  });

  // Render KaTeX blocks & inline math
  readingEl.querySelectorAll('.reading-math-block').forEach((el) => {
    const tex = mathBlocks[Number(el.dataset.mathIdx)];
    katex.render(tex, el, { displayMode: true, throwOnError: false });
  });
  readingEl.querySelectorAll('.reading-math-inline').forEach((el) => {
    const tex = inlineMaths[Number(el.dataset.inlineMathIdx)];
    katex.render(tex, el, { displayMode: false, throwOnError: false });
  });

  // Render Mermaid code blocks (lazy-loaded on demand)
  const mermaidBlocks = readingEl.querySelectorAll('pre > code.language-mermaid');
  if (mermaidBlocks.length > 0) {
    const m = await getMermaid();
    for (const codeEl of mermaidBlocks) {
      const pre = codeEl.parentElement;
      const container = document.createElement('div');
      container.className = 'md-mermaid-block';
      try {
        const { svg } = await m.render(`rmmd-${++mermaidCounter}`, codeEl.textContent || '');
        container.innerHTML = svg;
      } catch (err) {
        container.textContent = `Mermaid 語法錯誤：${err.message || err}`;
      }
      pre.replaceWith(container);
    }
  }

  // Wire WikiLink clicks
  readingEl.querySelectorAll('a.md-wikilink').forEach((a) => {
    a.addEventListener('click', (e) => {
      e.preventDefault();
      postToHost({
        type: 'openWikiLink',
        target: a.dataset.wikiTarget,
        anchor: a.dataset.wikiAnchor || null,
      });
    });
  });
}

function escapeHtml(str) {
  return String(str)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

const DISALLOWED_TAGS = new Set([
  'SCRIPT', 'IFRAME', 'OBJECT', 'EMBED', 'FORM', 'BASE', 'META', 'LINK', 'STYLE', 'NOSCRIPT',
]);

function sanitizeHtml(dirtyHtml) {
  const tpl = document.createElement('template');
  tpl.innerHTML = dirtyHtml;

  const walk = (node) => {
    const children = Array.from(node.childNodes);
    for (const child of children) {
      if (child.nodeType === Node.ELEMENT_NODE) {
        if (DISALLOWED_TAGS.has(child.tagName)) {
          child.remove();
          continue;
        }

        for (const attr of Array.from(child.attributes)) {
          const name = attr.name.toLowerCase();
          const val = (attr.value || '').trim();
          if (name.startsWith('on') || name === 'srcdoc') {
            child.removeAttribute(attr.name);
            continue;
          }
          if ((name === 'href' || name === 'src' || name === 'xlink:href') &&
              /^(javascript|vbscript|data\s*:\s*text\/html):/i.test(val.replace(/\s+/g, ''))) {
            child.removeAttribute(attr.name);
          }
        }

        walk(child);
      }
    }
  };

  walk(tpl.content);
  return tpl.innerHTML;
}

async function getKatexCssText() {
  if (cachedKatexCss !== null) {
    return cachedKatexCss;
  }
  try {
    const res = await fetch('https://appassets.mdnotebook/katex.min.css');
    if (res.ok) {
      cachedKatexCss = await res.text();
      return cachedKatexCss;
    }
  } catch {
    // Fallback to empty if unavailable
  }
  return '';
}

async function inlineLocalImagesForExport(container) {
  const imgs = Array.from(container.querySelectorAll('img'));
  for (const img of imgs) {
    const src = img.getAttribute('src') || '';
    if (!src.startsWith('https://vault.mdnotebook/')) {
      continue;
    }
    try {
      const res = await fetch(src);
      if (!res.ok) continue;
      const blob = await res.blob();
      const dataUrl = await new Promise((resolve, reject) => {
        const reader = new FileReader();
        reader.onload = () => resolve(String(reader.result));
        reader.onerror = reject;
        reader.readAsDataURL(blob);
      });
      img.setAttribute('src', dataUrl);
    } catch {
      // Keep original src if fetch fails
    }
  }
}

// --- Initialize CodeMirror 6 Editor ---

const editorHost = document.getElementById('editor-host');
const readingHost = document.getElementById('reading-view');

const emitPlugin = ViewPlugin.fromClass(
  class {
    constructor(view) {
      this.view = view;
      this.timer = null;
    }
    update(update) {
      if ((update.docChanged || update.selectionSet) && !suppressEmit) {
        scheduleCursorStats();
      }
      if (update.docChanged && !suppressEmit) {
        clearTimeout(this.timer);
        this.view = update.view;
        this.timer = setTimeout(() => {
          if (!this.view) {
            return;
          }
          // Serialise only after the debounce fires instead of on every keystroke.
          const content = this.view.state.doc.toString();
          if (content === lastEmittedContent) {
            return;
          }
          lastEmittedContent = content;
          postToHost({ type: 'contentChanged', content });
        }, 200);
      }
    }
    destroy() {
      clearTimeout(this.timer);
      this.view = null;
    }
  }
);

const editorExtensions = [
  history(),
  drawSelection(),
  highlightActiveLine(),
  highlightSelectionMatches(),
  bracketMatching(),
  EditorView.lineWrapping,
  markdown({ base: markdownLanguage, codeLanguages: languages }),
  syntaxHighlighting(mdHighlightStyle),
  autocompletion({ override: [mdNotebookAutocomplete] }),
  liveBlockField,
  liveInlinePlugin,
  emitPlugin,
  customKeymap,
  keymap.of([...defaultKeymap, ...historyKeymap, ...searchKeymap, indentWithTab]),
  EditorView.domEventHandlers({
    paste(event) {
      const items = event.clipboardData?.items;
      if (!items) return false;
      for (const item of items) {
        if (item.type.startsWith('image/')) {
          event.preventDefault();
          const file = item.getAsFile();
          if (!file) return true;
          const ext = item.type.split('/')[1] || 'png';
          const reader = new FileReader();
          reader.onload = () => {
            const base64 = String(reader.result).split(',')[1];
            postToHost({ type: 'requestImageSave', base64, extension: ext });
          };
          reader.readAsDataURL(file);
          return true;
        }
      }
      return false;
    },
  }),
];

function createFreshState(content) {
  return EditorState.create({
    doc: content || '',
    extensions: editorExtensions,
  });
}

function saveCurrentSession() {
  if (!currentDocId) return;
  if (docSessions.has(currentDocId)) {
    docSessions.delete(currentDocId);
  }
  docSessions.set(currentDocId, {
    state: editorView.state,
    scrollTop: editorView.scrollDOM.scrollTop,
  });
  if (docSessions.size > MAX_DOC_SESSIONS) {
    const oldest = docSessions.keys().next().value;
    if (oldest !== undefined) {
      docSessions.delete(oldest);
    }
  }
}

const editorView = new EditorView({
  state: createFreshState(''),
  parent: editorHost,
});

function setEditorMode(mode) {
  currentMode = mode || 'live';
  if (currentMode === 'reading') {
    editorHost.style.display = 'none';
    readingHost.style.display = 'block';
    renderReadingView(editorView.state.doc.toString());
  } else {
    readingHost.style.display = 'none';
    editorHost.style.display = 'block';
    editorView.dispatch({ effects: setModeEffect.of(currentMode) });
    requestAnimationFrame(() => editorView.requestMeasure());
  }
}

function applyTheme(msg) {
  const t = msg.tokens;
  if (!t) return;
  isDarkTheme = !!msg.isDark;
  const root = document.documentElement.style;
  root.setProperty('--md-bg', t.surfaceBg);
  root.setProperty('--md-card', t.cardBg);
  root.setProperty('--md-hover', t.hoverBg);
  root.setProperty('--md-selected', t.selectedBg);
  root.setProperty('--md-border', t.border);
  root.setProperty('--md-accent', t.accent);
  root.setProperty('--md-text-primary', t.textPrimary);
  root.setProperty('--md-text-secondary', t.textSecondary);
  root.setProperty('--md-text-muted', t.textMuted);
  root.setProperty('--md-code-bg', t.codeBg);
  root.setProperty('--md-link', t.linkColor);
  root.setProperty('--md-tag-bg', t.tagBg);
  root.setProperty('--md-tag-text', t.tagText);

  if (msg.fontFamily) root.setProperty('--md-font-family', msg.fontFamily);
  if (msg.fontSize) root.setProperty('--md-font-size', `${msg.fontSize}px`);
  if (msg.lineHeight) root.setProperty('--md-line-height', String(msg.lineHeight));

  if (mermaidInstance) {
    mermaidInstance.initialize({
      startOnLoad: false,
      theme: isDarkTheme ? 'dark' : 'default',
      securityLevel: 'strict',
    });
  }

  if (currentMode === 'reading') {
    renderReadingView(editorView.state.doc.toString());
  } else {
    editorView.dispatch({ effects: setModeEffect.of(currentMode) });
    requestAnimationFrame(() => editorView.requestMeasure());
  }
}

// --- Message Bridge from C# Host ---

if (window.chrome && window.chrome.webview) {
  window.chrome.webview.addEventListener('message', (event) => {
    const msg = event.data;
    if (!msg || !msg.type) return;

    switch (msg.type) {
      case 'loadDocument': {
        const incomingDocId = msg.docId || null;
        const incomingContent = msg.content || '';
        suppressEmit = true;

        if (currentDocId && currentDocId !== incomingDocId) {
          saveCurrentSession();
        }

        const cached = incomingDocId ? docSessions.get(incomingDocId) : null;
        if (cached && cached.state.doc.toString() === incomingContent) {
          editorView.setState(cached.state);
          requestAnimationFrame(() => {
            editorView.scrollDOM.scrollTop = cached.scrollTop;
          });
        } else {
          editorView.setState(createFreshState(incomingContent));
          editorView.scrollDOM.scrollTop = 0;
        }

        currentDocId = incomingDocId;
        lastEmittedContent = incomingContent;
        suppressEmit = false;
        setEditorMode(msg.mode || 'live');
        lastCursorStatsKey = '';
        postCursorStats(true);
        break;
      }
      case 'closeDocument': {
        if (msg.docId) {
          docSessions.delete(msg.docId);
          if (currentDocId === msg.docId) {
            currentDocId = null;
          }
        }
        break;
      }
      case 'setMode': {
        setEditorMode(msg.mode);
        break;
      }
      case 'applyTheme': {
        applyTheme(msg);
        break;
      }
      case 'scrollToLine': {
        const lineNum = Math.max(1, Math.min(msg.line || 1, editorView.state.doc.lines));
        const line = editorView.state.doc.line(lineNum);
        editorView.dispatch({
          selection: { anchor: line.from },
          effects: EditorView.scrollIntoView(line.from, { y: 'center' }),
        });
        editorView.focus();
        break;
      }
      case 'insertText': {
        const { from, to } = editorView.state.selection.main;
        const text = msg.text || '';
        editorView.dispatch({
          changes: { from, to, insert: text },
          selection: { anchor: from + text.length },
        });
        editorView.focus();
        break;
      }
      case 'formatAction': {
        switch (msg.action) {
          case 'undo':
            undo(editorView);
            break;
          case 'redo':
            redo(editorView);
            break;
          case 'bold':
            wrapSelection(editorView, '**');
            break;
          case 'italic':
            wrapSelection(editorView, '*');
            break;
          case 'strikethrough':
            wrapSelection(editorView, '~~');
            break;
          case 'highlight':
            wrapSelection(editorView, '==');
            break;
          case 'code':
            wrapSelection(editorView, '`');
            break;
          case 'wikilink':
            wrapSelection(editorView, '[[', ']]');
            break;
          case 'link':
            insertMarkdownLink(editorView, false);
            break;
          case 'image':
            insertMarkdownLink(editorView, true);
            break;
          case 'heading':
          case 'h2':
            applyHeading(editorView, 2);
            break;
          case 'h1':
            applyHeading(editorView, 1);
            break;
          case 'h3':
            applyHeading(editorView, 3);
            break;
          case 'h4':
            applyHeading(editorView, 4);
            break;
          case 'h5':
            applyHeading(editorView, 5);
            break;
          case 'h6':
            applyHeading(editorView, 6);
            break;
          case 'bulletList':
            toggleLinePrefix(editorView, '- ');
            break;
          case 'orderedList':
            toggleOrderedList(editorView);
            break;
          case 'task':
            toggleLinePrefix(editorView, '- [ ] ');
            break;
          case 'quote':
            toggleLinePrefix(editorView, '> ');
            break;
          case 'codeBlock':
            insertCodeBlock(editorView);
            break;
          case 'table': {
            const tbl = '| 欄位 1 | 欄位 2 | 欄位 3 |\n| --- | --- | --- |\n| 內容 | 內容 | 內容 |\n';
            insertBlockSnippet(editorView, tbl, 2, 6);
            break;
          }
          case 'hr':
            insertBlockSnippet(editorView, '---\n');
            break;
          case 'mathInline':
            wrapSelection(editorView, '$', '$', 'x^2');
            break;
          case 'mathBlock': {
            const { from, to } = editorView.state.selection.main;
            const selected = editorView.state.sliceDoc(from, to) || 'E = mc^2';
            const snippet = `$$\n${selected}\n$$\n`;
            insertBlockSnippet(editorView, snippet, 3, 3 + selected.length);
            break;
          }
          case 'mermaid': {
            const diagram = '```mermaid\nflowchart TD\n    A[開始] --> B[處理]\n    B --> C[完成]\n```\n';
            insertBlockSnippet(editorView, diagram, diagram.length, diagram.length);
            break;
          }
          case 'callout': {
            const callout = '> [!NOTE] 標題\n> 內容說明\n';
            insertBlockSnippet(editorView, callout, 10, 12);
            break;
          }
          case 'find':
            openSearchPanel(editorView);
            break;
        }
        editorView.focus();
        break;
      }
      case 'updateAutocomplete': {
        noteCompletions = msg.notes || [];
        tagCompletions = msg.tags || [];
        break;
      }
      case 'preparePrint': {
        renderReadingView(editorView.state.doc.toString()).then(() => {
          postToHost({ type: 'printReady', requestId: msg.requestId || '' });
        });
        break;
      }
      case 'prepareExportHtml': {
        Promise.all([
          renderReadingView(editorView.state.doc.toString()),
          getKatexCssText(),
        ]).then(async ([, katexCss]) => {
          const readingEl = document.getElementById('reading-view');
          const exportClone = readingEl ? readingEl.cloneNode(true) : document.createElement('article');
          await inlineLocalImagesForExport(exportClone);

          const computed = getComputedStyle(document.documentElement);
          const vars = [
            '--md-bg', '--md-card', '--md-border', '--md-accent',
            '--md-text-primary', '--md-text-secondary', '--md-text-muted',
            '--md-code-bg', '--md-link', '--md-tag-bg', '--md-tag-text',
            '--md-font-family', '--md-font-size', '--md-line-height',
          ];
          const rootVars = vars.map((v) => `  ${v}: ${computed.getPropertyValue(v).trim()};`).join('\n');
          const title = escapeHtml(msg.title || 'MD筆記');
          const standaloneHtml = `<!DOCTYPE html>
<html lang="zh-Hant">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>${title}</title>
  <style>
${katexCss}
:root {
${rootVars}
}
body {
  margin: 0;
  padding: 32px 10%;
  background: var(--md-bg, #ffffff);
  color: var(--md-text-primary, #1f2328);
  font-family: var(--md-font-family, "Segoe UI", "Microsoft JhengHei UI", sans-serif);
  font-size: var(--md-font-size, 16px);
  line-height: var(--md-line-height, 1.7);
}
article { max-width: 860px; margin: 0 auto; }
h1, h2, h3, h4 { color: var(--md-text-primary); margin-top: 1.2em; margin-bottom: 0.5em; }
a { color: var(--md-link, #0969da); text-decoration: none; }
pre { background: var(--md-code-bg, #f6f8fa); border: 1px solid var(--md-border, #d0d7de); border-radius: 8px; padding: 12px 16px; overflow-x: auto; }
code { font-family: "Cascadia Code", Consolas, monospace; font-size: 0.9em; }
blockquote { border-left: 3px solid var(--md-accent, #0969da); margin: 12px 0; padding: 4px 16px; color: var(--md-text-secondary, #57606a); }
table { border-collapse: collapse; width: 100%; margin: 12px 0; }
th, td { border: 1px solid var(--md-border, #d0d7de); padding: 8px 12px; text-align: left; }
th { background: var(--md-card, #f6f8fa); }
img { max-width: 100%; border-radius: 6px; }
mark.md-highlight { background: rgba(255, 212, 59, 0.35); padding: 0 3px; border-radius: 3px; }
.reading-frontmatter { display: flex; flex-wrap: wrap; gap: 6px; margin-bottom: 16px; padding-bottom: 12px; border-bottom: 1px solid var(--md-border, #d0d7de); }
.fm-chip { background: var(--md-card, #f6f8fa); border: 1px solid var(--md-border, #d0d7de); color: var(--md-text-secondary, #57606a); padding: 2px 8px; border-radius: 6px; font-size: 0.8em; }
.md-mermaid-block { text-align: center; padding: 8px 0; }
  </style>
</head>
<body>
  <article>${exportClone.innerHTML}</article>
</body>
</html>`;
          postToHost({
            type: 'exportHtmlReady',
            requestId: msg.requestId || '',
            html: standaloneHtml,
          });
        });
        break;
      }
    }
  });
}

if (document.fonts && document.fonts.ready) {
  document.fonts.ready.then(() => editorView.requestMeasure());
}
postToHost({ type: 'editorReady' });
