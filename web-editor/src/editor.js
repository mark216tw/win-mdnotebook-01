import { EditorState, StateField, StateEffect, RangeSetBuilder, Transaction } from '@codemirror/state';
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
import { search, searchKeymap, highlightSelectionMatches, openSearchPanel } from '@codemirror/search';
import { markdown, markdownLanguage } from '@codemirror/lang-markdown';
import { languages } from '@codemirror/language-data';
import { LanguageDescription, syntaxHighlighting, HighlightStyle, bracketMatching } from '@codemirror/language';
import {
  autocompletion,
  closeBrackets,
  closeBracketsKeymap,
  startCompletion,
} from '@codemirror/autocomplete';
import { tags, highlightCode, tagHighlighter } from '@lezer/highlight';
import katex from 'katex';
import { marked } from 'marked';
import {
  computeMinimalChange,
  escapeHtml,
  getCalloutMeta,
  getTodayIsoDate,
  parseImageEmbed,
  resolveEmbedPath,
  resolveVaultAssetUrl,
  sanitizeHtml,
} from './utils.js';
import { scanBlockRanges } from './block-scanner.js';
import { pickLineIndex, renderWithLineAnchors } from './reading-lines.js';
import {
  applyHeading,
  insertBlockSnippet,
  insertCodeBlock,
  insertMarkdownLink,
  toggleLinePrefix,
  toggleOrderedList,
  toggleTaskState,
  wrapSelection,
} from './formatting.js';
import { moveTableCell, surroundSelection } from './editing.js';

// --- Global State ---
let currentMode = 'live'; // 'live' | 'source' | 'reading'
let isDarkTheme = false;
let suppressEmit = false;
let lastEmittedContent = null;
let noteCompletions = [];
let knownNoteNames = new Set();
let tagCompletions = [];
let imagePaths = [];
let readingRender = Promise.resolve();
let scrollRestoreToken = 0;

function rebuildKnownNoteNames() {
  const set = new Set();
  for (const n of noteCompletions) {
    if (n.name) set.add(n.name.toLowerCase());
    if (n.path) {
      const normalized = n.path.replace(/\\/g, '/').replace(/\.md$/i, '').toLowerCase();
      set.add(normalized);
    }
    if (Array.isArray(n.aliases)) {
      for (const alias of n.aliases) {
        if (alias) set.add(alias.toLowerCase());
      }
    }
  }
  knownNoteNames = set;
}

function isKnownNoteTarget(target) {
  if (!target) return false;
  if (knownNoteNames.size === 0) return true;
  const cleaned = target.trim().replace(/\\/g, '/').replace(/\.md$/i, '').toLowerCase();
  return knownNoteNames.has(cleaned);
}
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
const refreshLiveDecorationsEffect = StateEffect.define();
let isPointerDown = false;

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
  constructor(target, anchor, label, resolved = true) {
    super();
    this.target = target;
    this.anchor = anchor;
    this.label = label;
    this.resolved = resolved;
  }
  eq(other) {
    return (
      other.target === this.target &&
      other.anchor === this.anchor &&
      other.label === this.label &&
      other.resolved === this.resolved
    );
  }
  toDOM() {
    const span = document.createElement('a');
    span.className = this.resolved ? 'md-wikilink' : 'md-wikilink md-wikilink-unresolved';
    span.textContent = this.label;
    const baseTitle = this.anchor ? `${this.target}#${this.anchor}` : this.target;
    span.title = this.resolved ? baseTitle : `${baseTitle}（尚未建立，點擊建立）`;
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
  constructor(alt, src, width = null) {
    super();
    this.alt = alt;
    this.src = src;
    this.width = width;
  }
  eq(other) {
    return other.alt === this.alt && other.src === this.src && other.width === this.width;
  }
  toDOM(view) {
    const wrap = document.createElement('div');
    wrap.className = 'md-image-preview';
    const img = document.createElement('img');
    img.src = resolveVaultAssetUrl(this.src);
    img.alt = this.alt;
    img.loading = 'lazy';
    if (this.width) img.style.width = `${this.width}px`;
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

class BulletWidget extends WidgetType {
  constructor(depth) {
    super();
    this.depth = depth;
  }
  eq(other) {
    return other.depth === this.depth;
  }
  toDOM() {
    const span = document.createElement('span');
    span.className = 'md-list-bullet';
    span.textContent = this.depth % 2 === 0 ? '•' : '◦';
    return span;
  }
}

class ExternalLinkWidget extends WidgetType {
  constructor(label, url) {
    super();
    this.label = label;
    this.url = url;
  }
  eq(other) {
    return other.label === this.label && other.url === this.url;
  }
  toDOM() {
    const a = document.createElement('a');
    a.className = 'md-ext-link';
    a.textContent = this.label;
    a.title = this.url;
    a.href = '#';
    a.addEventListener('mousedown', (e) => {
      e.preventDefault();
      e.stopPropagation();
      postToHost({ type: 'openExternalLink', url: this.url });
    });
    return a;
  }
}

class CodeBlockHeaderWidget extends WidgetType {
  constructor(lang, code) {
    super();
    this.lang = lang;
    this.code = code;
  }
  eq(other) {
    return other.lang === this.lang && other.code === this.code;
  }
  toDOM() {
    const wrap = document.createElement('span');
    wrap.className = 'md-code-header-widget';
    if (this.lang) {
      const badge = document.createElement('span');
      badge.className = 'md-code-lang-badge';
      badge.textContent = this.lang;
      wrap.appendChild(badge);
    }
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.className = 'md-code-copy-inline';
    btn.textContent = '複製';
    btn.addEventListener('mousedown', (e) => {
      e.preventDefault();
      e.stopPropagation();
      navigator.clipboard.writeText(this.code || '').then(
        () => {
          btn.textContent = '已複製';
          setTimeout(() => {
            btn.textContent = '複製';
          }, 1500);
        },
        () => {
          btn.textContent = '複製失敗';
        }
      );
    });
    wrap.appendChild(btn);
    return wrap;
  }
}

class CalloutWidget extends WidgetType {
  constructor(kind, title, body) {
    super();
    this.kind = kind;
    this.title = title;
    this.body = body;
  }
  eq(other) {
    return other.kind === this.kind && other.title === this.title && other.body === this.body;
  }
  toDOM(view) {
    const outer = document.createElement('div');
    outer.className = 'md-callout-widget';
    const meta = getCalloutMeta(this.kind);
    const card = document.createElement('div');
    card.className = `md-callout md-callout-${meta.cls}`;

    const header = document.createElement('div');
    header.className = 'md-callout-title';
    const icon = document.createElement('span');
    icon.className = 'md-callout-icon';
    icon.textContent = meta.icon;
    const titleSpan = document.createElement('span');
    titleSpan.textContent = this.title || meta.label;
    header.appendChild(icon);
    header.appendChild(titleSpan);
    card.appendChild(header);

    if (this.body.trim()) {
      const bodyEl = document.createElement('div');
      bodyEl.className = 'md-callout-body';
      try {
        const rendered = marked.parse(this.body, { gfm: true, breaks: false, async: false });
        bodyEl.innerHTML = sanitizeHtml(String(rendered));
      } catch {
        bodyEl.textContent = this.body;
      }
      card.appendChild(bodyEl);
    }

    card.addEventListener('mousedown', (e) => {
      if (e.button !== 0) return;
      e.preventDefault();
      e.stopPropagation();
      focusWidgetSource(view, outer, true);
    });
    outer.appendChild(card);
    return outer;
  }
}

class TableWidget extends WidgetType {
  constructor(markdownSource) {
    super();
    this.markdownSource = markdownSource;
  }
  eq(other) {
    return other.markdownSource === this.markdownSource;
  }
  toDOM(view) {
    const wrap = document.createElement('div');
    wrap.className = 'md-table-widget';
    try {
      const rendered = marked.parse(this.markdownSource, { gfm: true, breaks: false, async: false });
      wrap.innerHTML = sanitizeHtml(String(rendered));
    } catch {
      wrap.textContent = this.markdownSource;
    }
    wrap.addEventListener('mousedown', (e) => {
      if (e.button !== 0) return;
      e.preventDefault();
      e.stopPropagation();
      focusWidgetSource(view, wrap, true);
    });
    return wrap;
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
      hiddenRanges.push(blk);
      for (let ln = blk.startLine; ln <= blk.endLine; ln++) {
        const lineFrom = doc.line(ln).from;
        const cls = [
          'md-frontmatter-line',
          ln === blk.startLine ? 'md-frontmatter-start' : '',
          ln === blk.endLine ? 'md-frontmatter-end' : '',
        ].filter(Boolean).join(' ');
        decos.push({
          from: lineFrom,
          to: lineFrom,
          deco: Decoration.line({ class: cls }),
        });
      }
    } else if (blk.type === 'codeblock') {
      hiddenRanges.push(blk);
      for (let ln = blk.startLine; ln <= blk.endLine; ln++) {
        const lineObj = doc.line(ln);
        const isStart = ln === blk.startLine;
        const isEnd = ln === blk.endLine;
        const cls = [
          'md-codeblock-line',
          isStart ? 'md-codeblock-start md-codeblock-fence' : '',
          isEnd ? 'md-codeblock-end md-codeblock-fence' : '',
        ].filter(Boolean).join(' ');
        decos.push({
          from: lineObj.from,
          to: lineObj.from,
          deco: Decoration.line({ class: cls }),
        });
        if (isStart && !selectionIntersects(state, lineObj.from, lineObj.to)) {
          decos.push({
            from: lineObj.to,
            to: lineObj.to,
            deco: Decoration.widget({
              widget: new CodeBlockHeaderWidget(blk.lang, blk.code),
              side: 1,
            }),
          });
        }
      }
    } else if (blk.type === 'callout') {
      hiddenRanges.push(blk);
      if (!selectionIntersects(state, blk.from, blk.to)) {
        decos.push({
          from: blk.from,
          to: blk.to,
          deco: Decoration.replace({
            widget: new CalloutWidget(blk.kind, blk.title, blk.body),
            block: true,
          }),
        });
      } else {
        addLineDecorations(blk, 'md-callout-edit-line');
      }
    } else if (blk.type === 'table') {
      hiddenRanges.push(blk);
      if (!selectionIntersects(state, blk.from, blk.to)) {
        decos.push({
          from: blk.from,
          to: blk.to,
          deco: Decoration.replace({
            widget: new TableWidget(blk.markdown),
            block: true,
          }),
        });
      } else {
        addLineDecorations(blk, 'md-table-edit-line');
      }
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
    const forceRefresh = tr.effects.some(
      (e) => e.is(setModeEffect) || e.is(refreshLiveDecorationsEffect)
    );
    if (forceRefresh || (tr.selection && !isPointerDown)) {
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
        } else {
          decos.push({
            from: line.from,
            to: line.from + hMatch[0].length,
            deco: Decoration.mark({ class: 'md-syntax-muted' }),
          });
        }
      }

      // Blockquote
      const bqMatch = /^(\s*>\s?)/.exec(text);
      if (bqMatch) {
        decos.push({
          from: line.from,
          to: line.from,
          deco: Decoration.line({ class: 'md-blockquote-line' }),
        });
        if (!cursorOnLine) {
          decos.push({
            from: line.from,
            to: line.from + bqMatch[1].length,
            deco: Decoration.replace({}),
          });
        } else {
          decos.push({
            from: line.from,
            to: line.from + bqMatch[1].length,
            deco: Decoration.mark({ class: 'md-syntax-muted' }),
          });
        }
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
      } else if (!cbMatch && !cursorOnLine) {
        // Unordered list bullet visualization
        const ulMatch = /^(\s*)([-*+])(\s+)/.exec(text);
        if (ulMatch) {
          const indentDepth = Math.floor(ulMatch[1].replace(/\t/g, '  ').length / 2);
          const markerFrom = line.from + ulMatch[1].length;
          const markerTo = markerFrom + ulMatch[2].length;
          decos.push({
            from: markerFrom,
            to: markerTo,
            deco: Decoration.replace({ widget: new BulletWidget(indentDepth) }),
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
        } else {
          decos.push({ from, to: from + 1, deco: Decoration.mark({ class: 'md-syntax-muted' }) });
          decos.push({ from: to - 1, to, deco: Decoration.mark({ class: 'md-syntax-muted' }) });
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

      // Obsidian image embeds ![[file.png|300]]
      const embedRanges = [];
      const embedRegex = /!\[\[([^\]\r\n]+?)\]\]/g;
      while ((m = embedRegex.exec(text)) !== null) {
        const embed = parseImageEmbed(m[1]);
        const from = line.from + m.index;
        const to = from + m[0].length;
        if (!embed || isInsideInlineCode(from, to)) continue;
        embedRanges.push({ from, to });
        if (selectionIntersects(state, from, to)) continue;
        const src = resolveEmbedPath(embed.target, imagePaths);
        decos.push({
          from,
          to,
          deco: Decoration.replace({ widget: new ImageWidget(embed.target, src, embed.width) }),
        });
      }

      // Standard Markdown links [label](url)
      const extLinkRegex = /(?<!!)\[([^\]\n]+)\]\(([^)\n]+)\)/g;
      while ((m = extLinkRegex.exec(text)) !== null) {
        const from = line.from + m.index;
        const to = from + m[0].length;
        if (!isInsideInlineCode(from, to) && !selectionIntersects(state, from, to)) {
          decos.push({
            from,
            to,
            deco: Decoration.replace({ widget: new ExternalLinkWidget(m[1], m[2].trim()) }),
          });
        }
      }

      // WikiLinks [[target#anchor|alias]]
      const wikiRegex = /\[\[([^\]|#\r\n]+)(?:#([^\]|\r\n]+))?(?:\|([^\]\r\n]+))?\]\]/g;
      while ((m = wikiRegex.exec(text)) !== null) {
        const from = line.from + m.index;
        const to = from + m[0].length;
        const isEmbed = embedRanges.some((e) => from < e.to && to > e.from);
        if (!isEmbed && !isInsideInlineCode(from, to) && !selectionIntersects(state, from, to)) {
          const target = m[1].trim();
          const anchor = m[2] ? m[2].trim() : null;
          const label = m[3] ? m[3].trim() : (anchor ? `${target} > ${anchor}` : target);
          const resolved = isKnownNoteTarget(target);
          decos.push({
            from,
            to,
            deco: Decoration.replace({ widget: new WikiLinkWidget(target, anchor, label, resolved) }),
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
        } else {
          decos.push({ from, to: from + 2, deco: Decoration.mark({ class: 'md-syntax-muted' }) });
          decos.push({ from: to - 2, to, deco: Decoration.mark({ class: 'md-syntax-muted' }) });
        }
      }

      // Italic *text* (skip bold **)
      const italicRegex = /(?<!\*)\*(?!\*|\s)([^*\n]+?)(?<!\s)\*(?!\*)/g;
      while ((m = italicRegex.exec(text)) !== null) {
        const from = line.from + m.index;
        const to = from + m[0].length;
        if (isInsideInlineCode(from, to)) continue;
        decos.push({ from, to, deco: Decoration.mark({ class: 'md-italic' }) });
        if (!selectionIntersects(state, from, to)) {
          decos.push({ from, to: from + 1, deco: Decoration.replace({}) });
          decos.push({ from: to - 1, to, deco: Decoration.replace({}) });
        } else {
          decos.push({ from, to: from + 1, deco: Decoration.mark({ class: 'md-syntax-muted' }) });
          decos.push({ from: to - 1, to, deco: Decoration.mark({ class: 'md-syntax-muted' }) });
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
        } else {
          decos.push({ from, to: from + 2, deco: Decoration.mark({ class: 'md-syntax-muted' }) });
          decos.push({ from: to - 2, to, deco: Decoration.mark({ class: 'md-syntax-muted' }) });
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
        } else {
          decos.push({ from, to: from + 2, deco: Decoration.mark({ class: 'md-syntax-muted' }) });
          decos.push({ from: to - 2, to, deco: Decoration.mark({ class: 'md-syntax-muted' }) });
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
      const forceRefresh = update.transactions.some((tr) =>
        tr.effects.some((e) => e.is(setModeEffect) || e.is(refreshLiveDecorationsEffect))
      );
      if (
        update.docChanged ||
        update.viewportChanged ||
        forceRefresh ||
        (update.selectionSet && !isPointerDown)
      ) {
        this.decorations = buildVisibleInlineDecorations(update.view);
      }
    }
  },
  {
    decorations: (v) => v.decorations,
  }
);

// --- Autocomplete for [[WikiLinks]], #tags, and /slash commands ---

const TABLE_SNIPPET = '| 欄位 1 | 欄位 2 | 欄位 3 |\n| --- | --- | --- |\n| 內容 | 內容 | 內容 |\n';
const CALLOUT_SNIPPET = '> [!NOTE] 標題\n> 內容說明\n';
const MERMAID_SNIPPET = '```mermaid\nflowchart TD\n    A[開始] --> B[處理]\n    B --> C[完成]\n```\n';

// `select` is the [start, end] offset selected after insertion, so the user can
// type over the placeholder right away. Without it the cursor goes to the end.
const SLASH_COMMANDS = [
  { label: '/table', detail: '插入 Markdown 表格', keywords: 'table 表格', insert: () => TABLE_SNIPPET, select: [2, 6] },
  { label: '/code', detail: '插入程式碼區塊', keywords: 'code 程式碼', insert: () => '```\n\n```\n', select: [3, 3] },
  { label: '/callout', detail: '插入提示區塊 (Callout)', keywords: 'callout note 提示', insert: () => CALLOUT_SNIPPET, select: [10, 12] },
  { label: '/mermaid', detail: '插入 Mermaid 流程圖', keywords: 'mermaid 圖表 流程', insert: () => MERMAID_SNIPPET },
  { label: '/math', detail: '插入區塊數學公式', keywords: 'math katex 公式', insert: () => '$$\nE = mc^2\n$$\n', select: [3, 11] },
  { label: '/task', detail: '插入待辦事項', keywords: 'task todo 待辦', insert: () => '- [ ] ' },
  { label: '/date', detail: '插入今日日期', keywords: 'date today 日期 今天', insert: () => getTodayIsoDate() },
  { label: '/hr', detail: '插入分隔線', keywords: 'hr divider 分隔線', insert: () => '---\n' },
  { label: '/h1', detail: '標題 1', keywords: 'h1 heading 標題', insert: () => '# ' },
  { label: '/h2', detail: '標題 2', keywords: 'h2 heading 標題', insert: () => '## ' },
  { label: '/h3', detail: '標題 3', keywords: 'h3 heading 標題', insert: () => '### ' },
];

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
        type: 'wiki',
        apply: (view, completion, from, to) => {
          // Swallow the `]]` that bracket auto-closing already typed.
          const end = view.state.sliceDoc(to, to + 2) === ']]' ? to + 2 : to;
          const insert = `[[${n.name}]]`;
          view.dispatch({
            changes: { from, to: end, insert },
            selection: { anchor: from + insert.length },
          });
        },
      }));
    // Already filtered above; CodeMirror would match the `[[` against the names.
    return { from: wikiMatch.from, options, filter: false };
  }

  const tagMatch = context.matchBefore(/#[\p{L}\p{N}_\-/]*$/u);
  // `#` at the start of a line is a heading, and `page#part` is not a tag.
  const charBeforeTag = tagMatch ? context.state.sliceDoc(Math.max(0, tagMatch.from - 1), tagMatch.from) : '';
  const isHeadingMarker = tagMatch && /^#+$/.test(tagMatch.text) && /^\s*$/.test(charBeforeTag);
  if (tagMatch && !isHeadingMarker && !/[\p{L}\p{N}\/]/u.test(charBeforeTag)) {
    const query = tagMatch.text.slice(1).toLowerCase();
    const options = tagCompletions
      .filter((t) => t.toLowerCase().includes(query))
      .slice(0, 25)
      .map((t) => ({
        label: `#${t}`,
        type: 'tag',
        apply: `#${t}`,
      }));
    return { from: tagMatch.from, options };
  }

  const slashMatch = context.matchBefore(/(?:^|\s)\/[\p{L}\p{N}_-]*$/u);
  if (slashMatch) {
    const slashIndex = slashMatch.text.lastIndexOf('/');
    const from = slashMatch.from + slashIndex;
    const query = slashMatch.text.slice(slashIndex + 1).toLowerCase();
    const options = SLASH_COMMANDS
      .filter((cmd) => !query || cmd.label.slice(1).includes(query) || cmd.keywords.toLowerCase().includes(query) || cmd.detail.toLowerCase().includes(query))
      .map((cmd) => ({
        label: cmd.label,
        detail: cmd.detail,
        type: 'slash',
        apply: (view, completion, rangeFrom, rangeTo) => {
          const text = cmd.insert();
          const [start, end] = cmd.select || [text.length, text.length];
          view.dispatch({
            changes: { from: rangeFrom, to: rangeTo, insert: text },
            selection: { anchor: rangeFrom + start, head: rangeFrom + end },
          });
        },
      }));
    if (options.length > 0) {
      return { from, options, filter: false };
    }
  }

  return null;
}

// --- Syntax Highlighting ---

const mdHighlightStyle = HighlightStyle.define([
  { tag: tags.strong, fontWeight: '700' },
  { tag: tags.emphasis, fontStyle: 'italic' },
  { tag: tags.strikethrough, textDecoration: 'line-through', color: 'var(--md-text-muted)' },
  { tag: tags.link, color: 'var(--md-link)' },
  { tag: tags.url, color: 'var(--md-link)' },
  { tag: tags.monospace, fontFamily: 'var(--md-mono-family)' },
  { tag: tags.quote, color: 'var(--md-text-secondary)' },
  { tag: [tags.processingInstruction, tags.meta, tags.contentSeparator], color: 'var(--md-text-muted)' },
  { tag: [tags.keyword, tags.controlKeyword, tags.definitionKeyword, tags.operatorKeyword], color: 'var(--syn-keyword)', fontWeight: '500' },
  { tag: [tags.string, tags.special(tags.string)], color: 'var(--syn-string)' },
  { tag: [tags.number, tags.bool, tags.atom, tags.null], color: 'var(--syn-number)' },
  { tag: [tags.comment, tags.lineComment, tags.blockComment], color: 'var(--syn-comment)', fontStyle: 'italic' },
  { tag: [tags.function(tags.variableName), tags.function(tags.propertyName)], color: 'var(--syn-function)' },
  { tag: [tags.typeName, tags.className, tags.tagName], color: 'var(--syn-type)' },
  { tag: [tags.propertyName, tags.attributeName], color: 'var(--syn-variable)' },
  { tag: [tags.operator, tags.punctuation], color: 'var(--syn-operator)' },
]);

const readingHighlighter = tagHighlighter([
  { tag: [tags.keyword, tags.controlKeyword, tags.definitionKeyword, tags.operatorKeyword], class: 'syn-keyword' },
  { tag: [tags.string, tags.special(tags.string)], class: 'syn-string' },
  { tag: [tags.number, tags.bool, tags.atom, tags.null], class: 'syn-number' },
  { tag: [tags.comment, tags.lineComment, tags.blockComment], class: 'syn-comment' },
  { tag: [tags.function(tags.variableName), tags.function(tags.propertyName)], class: 'syn-function' },
  { tag: [tags.typeName, tags.className, tags.tagName], class: 'syn-type' },
  { tag: [tags.propertyName, tags.attributeName], class: 'syn-variable' },
  { tag: [tags.operator, tags.punctuation], class: 'syn-operator' },
]);

async function highlightReadingCodeBlocks(readingEl) {
  const codeBlocks = Array.from(readingEl.querySelectorAll('pre > code'));
  for (const codeEl of codeBlocks) {
    const langClass = Array.from(codeEl.classList).find((c) => c.startsWith('language-'));
    if (!langClass) continue;
    const langName = langClass.slice('language-'.length).trim();
    if (!langName || langName.toLowerCase() === 'mermaid') continue;

    const desc = LanguageDescription.matchLanguageName(languages, langName, true);
    if (!desc) continue;

    try {
      const support = await desc.load();
      if (!codeEl.isConnected) continue;
      const source = codeEl.textContent || '';
      const tree = support.language.parser.parse(source);
      const frag = document.createDocumentFragment();
      highlightCode(
        source,
        tree,
        readingHighlighter,
        (text, classes) => {
          if (classes) {
            const span = document.createElement('span');
            span.className = classes;
            span.textContent = text;
            frag.appendChild(span);
          } else {
            frag.appendChild(document.createTextNode(text));
          }
        },
        () => {
          frag.appendChild(document.createTextNode('\n'));
        }
      );
      codeEl.textContent = '';
      codeEl.appendChild(frag);
    } catch {
      // Leave unhighlighted if grammar fails to load
    }
  }
}

// --- Formatting Helper Commands ---

// Ctrl+K: link the selection, or open the note list when nothing is selected.
function insertWikiLink(view) {
  wrapSelection(view, '[[', ']]');
  if (view.state.selection.main.empty) startCompletion(view);
  return true;
}

const customKeymap = keymap.of([
  { key: 'Mod-b', run: (v) => wrapSelection(v, '**') },
  { key: 'Mod-i', run: (v) => wrapSelection(v, '*') },
  { key: 'Mod-Shift-x', run: (v) => wrapSelection(v, '~~') },
  { key: 'Mod-Shift-h', run: (v) => wrapSelection(v, '==') },
  { key: 'Mod-k', run: insertWikiLink },
  { key: 'Mod-Enter', run: toggleTaskState },
  ...[1, 2, 3, 4, 5, 6].map((level) => ({ key: `Mod-${level}`, run: (v) => applyHeading(v, level) })),
  { key: 'Tab', run: (v) => moveTableCell(v, 1), shift: (v) => moveTableCell(v, -1) },
  {
    key: 'Mod-s',
    run: () => {
      flushPendingContent();
      postToHost({ type: 'saveRequested' });
      return true;
    },
  },
]);

// Traditional Chinese text for the find and replace panel.
const PHRASES = {
  Find: '尋找',
  Replace: '取代為',
  next: '下一個',
  previous: '上一個',
  all: '全選',
  'match case': '區分大小寫',
  regexp: '正規表示式',
  'by word': '全字拼寫',
  replace: '取代',
  'replace all': '全部取代',
  close: '關閉',
  'current match': '目前符合項目',
  'replaced $ matches': '已取代 $ 筆',
  'replaced match on line $': '已取代第 $ 行',
  'on line': '位於行',
  'Go to line': '前往行',
  go: '前往',
};

// --- Reading Mode Renderer ---

async function renderReadingView(markdownText) {
  const readingEl = document.getElementById('reading-view');
  if (!readingEl) return;

  // Strip YAML frontmatter for clean reading view and render as pills
  let body = markdownText;
  let fmHtml = '';
  let lineOffset = 0;
  const fmMatch = /^---\r?\n([\s\S]*?)\r?\n---\r?\n?/.exec(body);
  if (fmMatch) {
    body = body.slice(fmMatch[0].length);
    lineOffset = fmMatch[0].split('\n').length - 1;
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

  // Image embeds become plain <img>; other ![[...]] fall through to WikiLinks.
  body = body.replace(/!\[\[([^\]\r\n]+?)\]\]/g, (match, inner) => {
    const embed = parseImageEmbed(inner);
    if (!embed) return match;
    const src = resolveEmbedPath(embed.target, imagePaths);
    const width = embed.width ? ` width="${embed.width}"` : '';
    return `<img src="${escapeHtml(src)}" alt="${escapeHtml(embed.target)}"${width}>`;
  });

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
  body = body.replace(/\$\$\r?\n([\s\S]*?)\r?\n\$\$/g, (match, tex) => {
    const idx = mathBlocks.length;
    mathBlocks.push(tex.trim());
    // Keep the line count so source line numbers stay valid.
    const padding = '\n'.repeat(match.split('\n').length - 1);
    return `<div class="reading-math-block" data-math-idx="${idx}"></div>${padding}`;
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

  let html = sanitizeHtml(renderWithLineAnchors(body, lineOffset));
  html = html.replace(/MDNBWIKILINK(\d+)TOKEN/g, (_, idx) => {
    const item = wikiLinks[Number(idx)];
    if (!item) return '';
    const cls = isKnownNoteTarget(item.target) ? 'md-wikilink' : 'md-wikilink md-wikilink-unresolved';
    return `<a class="${cls}" href="#" data-wiki-target="${escapeHtml(item.target)}" data-wiki-anchor="${escapeHtml(item.anchor)}">${escapeHtml(item.label)}</a>`;
  });
  readingEl.innerHTML = fmHtml + html;

  readingEl.querySelectorAll('[data-item-lines]').forEach((list) => {
    const lines = list.dataset.itemLines.split(',');
    list.querySelectorAll(':scope > li').forEach((li, i) => {
      li.dataset.line = lines[i];
    });
  });
  readingEl.querySelectorAll('table[data-line]').forEach((table) => {
    const first = Number(table.dataset.line);
    table.querySelectorAll('tbody > tr').forEach((row, i) => {
      row.dataset.line = String(first + 2 + i);
    });
  });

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
      if (pre.dataset.line) container.dataset.line = pre.dataset.line;
      try {
        const { svg } = await m.render(`rmmd-${++mermaidCounter}`, codeEl.textContent || '');
        container.innerHTML = svg;
      } catch (err) {
        container.textContent = `Mermaid 語法錯誤：${err.message || err}`;
      }
      pre.replaceWith(container);
    }
  }

  // Syntax highlight fenced code blocks using CodeMirror's Lezer grammars
  await highlightReadingCodeBlocks(readingEl);

  // Transform Callout blockquotes (> [!TYPE] Title)
  readingEl.querySelectorAll('blockquote').forEach((bq) => {
    const firstP = bq.firstElementChild;
    if (!firstP || firstP.tagName !== 'P') return;
    const rawHtml = firstP.innerHTML;
    const m = /^\s*\[!([a-zA-Z]+)\][+-]?(?:[ \t]+([^\n<]*))?(?:<br\s*\/?>|\n)?([\s\S]*)$/i.exec(rawHtml);
    if (!m) return;

    const meta = getCalloutMeta(m[1]);
    const customTitle = (m[2] || '').trim();
    const restFirstP = (m[3] || '').trim();

    const card = document.createElement('div');
    card.className = `md-callout md-callout-${meta.cls}`;
    if (bq.dataset.line) card.dataset.line = bq.dataset.line;

    const header = document.createElement('div');
    header.className = 'md-callout-title';
    header.innerHTML = `<span class="md-callout-icon">${meta.icon}</span><span>${escapeHtml(customTitle || meta.label)}</span>`;
    card.appendChild(header);

    const bodyEl = document.createElement('div');
    bodyEl.className = 'md-callout-body';
    if (restFirstP) {
      const p = document.createElement('p');
      p.innerHTML = restFirstP;
      bodyEl.appendChild(p);
    }
    let sibling = firstP.nextSibling;
    while (sibling) {
      const next = sibling.nextSibling;
      bodyEl.appendChild(sibling);
      sibling = next;
    }
    if (bodyEl.childNodes.length > 0) {
      card.appendChild(bodyEl);
    }
    bq.replaceWith(card);
  });

  // Wire WikiLink clicks & external link clicks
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

  // Match Live Preview strikethrough styling on completed task list items
  readingEl.querySelectorAll('li > input[type="checkbox"]:checked').forEach((cb) => {
    const li = cb.parentElement;
    if (!li) return;
    let node = cb.nextSibling;
    while (node) {
      const next = node.nextSibling;
      if (node.nodeType === Node.ELEMENT_NODE && (node.tagName === 'UL' || node.tagName === 'OL')) {
        break;
      }
      if (node.nodeType === Node.TEXT_NODE && !node.nodeValue.trim()) {
        node = next;
        continue;
      }
      const span = document.createElement('span');
      span.className = 'md-task-done';
      li.insertBefore(span, node);
      span.appendChild(node);
      node = next;
    }
  });

  // Render inline #tag pills in Reading View to match Live Preview
  const skipTagSelector = 'code, pre, a, h1, h2, h3, h4, h5, h6, script, style, .reading-frontmatter, .reading-math-block, .reading-math-inline, .md-mermaid-block, .md-tag-pill';
  const tagTextNodes = [];
  const walker = document.createTreeWalker(readingEl, NodeFilter.SHOW_TEXT, {
    acceptNode(node) {
      if (!node.nodeValue || !node.nodeValue.includes('#')) {
        return NodeFilter.FILTER_REJECT;
      }
      const parent = node.parentElement;
      if (!parent || parent.closest(skipTagSelector)) {
        return NodeFilter.FILTER_REJECT;
      }
      return NodeFilter.FILTER_ACCEPT;
    },
  });
  let textNode;
  while ((textNode = walker.nextNode())) {
    tagTextNodes.push(textNode);
  }
  const readingTagRegex = /(^|\s)(#[\p{L}\p{N}_][\p{L}\p{N}_\-/]*)/gu;
  for (const node of tagTextNodes) {
    const text = node.nodeValue;
    readingTagRegex.lastIndex = 0;
    let lastIdx = 0;
    let match;
    let frag = null;
    while ((match = readingTagRegex.exec(text)) !== null) {
      const tagText = match[2];
      if (/^#[0-9a-fA-F]{3,8}$/.test(tagText)) continue;
      if (!frag) frag = document.createDocumentFragment();
      const tagStart = match.index + match[1].length;
      if (tagStart > lastIdx) {
        frag.appendChild(document.createTextNode(text.slice(lastIdx, tagStart)));
      }
      const pill = document.createElement('span');
      pill.className = 'md-tag-pill';
      pill.textContent = tagText;
      frag.appendChild(pill);
      lastIdx = tagStart + tagText.length;
    }
    if (frag) {
      if (lastIdx < text.length) {
        frag.appendChild(document.createTextNode(text.slice(lastIdx)));
      }
      node.parentNode.replaceChild(frag, node);
    }
  }

  readingEl.querySelectorAll('a:not(.md-wikilink)').forEach((a) => {
    const href = a.getAttribute('href') || '';
    if (/^https?:\/\//i.test(href)) {
      a.classList.add('md-ext-link');
      a.addEventListener('click', (e) => {
        e.preventDefault();
        postToHost({ type: 'openExternalLink', url: href });
      });
    }
  });

  // Add language badge & copy buttons to fenced code blocks in reading view
  readingEl.querySelectorAll('pre > code').forEach((codeEl) => {
    const pre = codeEl.parentElement;
    if (!pre || pre.querySelector('.code-copy-btn')) return;
    const langClass = Array.from(codeEl.classList).find((c) => c.startsWith('language-'));
    if (langClass) {
      const langName = langClass.slice('language-'.length);
      if (langName) {
        pre.classList.add('has-lang');
        const label = document.createElement('span');
        label.className = 'code-lang-label';
        label.textContent = langName;
        pre.appendChild(label);
      }
    }
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.className = 'code-copy-btn';
    btn.textContent = '複製';
    btn.addEventListener('click', async () => {
      try {
        await navigator.clipboard.writeText(codeEl.textContent || '');
        btn.textContent = '已複製';
        setTimeout(() => {
          btn.textContent = '複製';
        }, 1500);
      } catch {
        btn.textContent = '複製失敗';
      }
    });
    pre.appendChild(btn);
  });
}

function refreshReadingView(markdownText) {
  readingRender = renderReadingView(markdownText);
  return readingRender;
}

function scrollReadingToLine(lineNumber) {
  const readingEl = document.getElementById('reading-view');
  const anchors = Array.from(readingEl.querySelectorAll('[data-line]'));
  const index = pickLineIndex(anchors.map((el) => Number(el.dataset.line)), lineNumber);
  const target = index < 0 ? readingEl.firstElementChild : anchors[index];
  if (!target) return;

  // Inside a long code block, aim for the line rather than the top of the block.
  const code = target.tagName === 'PRE' ? target.querySelector('code') : null;
  const offset = lineNumber - Number(target.dataset.line) - 1;
  if (code && offset > 0) {
    const total = Math.max(1, code.textContent.split('\n').length - 1);
    const rect = code.getBoundingClientRect();
    target.scrollIntoView({ block: 'start' });
    readingEl.scrollBy(0, (rect.height * Math.min(offset, total)) / total);
  } else {
    target.scrollIntoView({ block: 'start' });
  }

  target.classList.add('md-line-flash');
  setTimeout(() => target.classList.remove('md-line-flash'), 1200);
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
const selectionToolbar = document.getElementById('selection-toolbar');
let selectionToolbarTimer = null;

function hideSelectionToolbar() {
  if (selectionToolbar) {
    selectionToolbar.classList.remove('visible');
  }
}

function updateSelectionToolbar(view) {
  if (!selectionToolbar || !view || currentMode === 'reading') {
    hideSelectionToolbar();
    return;
  }
  const sel = view.state.selection.main;
  if (isPointerDown || sel.empty || !view.hasFocus) {
    hideSelectionToolbar();
    return;
  }

  const fromCoords = view.coordsAtPos(sel.from);
  const toCoords = view.coordsAtPos(sel.to);
  if (!fromCoords || !toCoords) {
    hideSelectionToolbar();
    return;
  }

  const midX = (fromCoords.left + toCoords.right) / 2;
  const topY = Math.min(fromCoords.top, toCoords.top);
  const bottomY = Math.max(fromCoords.bottom, toCoords.bottom);

  selectionToolbar.classList.add('visible');
  const tbWidth = selectionToolbar.offsetWidth || 240;
  const tbHeight = selectionToolbar.offsetHeight || 36;
  const clampedX = Math.max(tbWidth / 2 + 12, Math.min(window.innerWidth - tbWidth / 2 - 12, midX));
  const y = topY - tbHeight - 10 > 8 ? topY - tbHeight - 10 : bottomY + 10;

  selectionToolbar.style.left = `${clampedX}px`;
  selectionToolbar.style.top = `${y}px`;
}

function scheduleSelectionToolbarUpdate(view) {
  clearTimeout(selectionToolbarTimer);
  selectionToolbarTimer = setTimeout(() => updateSelectionToolbar(view), 45);
}

if (selectionToolbar) {
  selectionToolbar.addEventListener('mousedown', (e) => {
    const btn = e.target.closest('button[data-action]');
    if (!btn) return;
    e.preventDefault();
    e.stopPropagation();
    const action = btn.dataset.action;
    switch (action) {
      case 'bold': wrapSelection(editorView, '**'); break;
      case 'italic': wrapSelection(editorView, '*'); break;
      case 'strikethrough': wrapSelection(editorView, '~~'); break;
      case 'highlight': wrapSelection(editorView, '=='); break;
      case 'code': wrapSelection(editorView, '`'); break;
      case 'wikilink': insertWikiLink(editorView); break;
      case 'link': insertMarkdownLink(editorView, false); break;
    }
    editorView.focus();
    scheduleSelectionToolbarUpdate(editorView);
  });
}

// --- Content sync to host ---
// Edits are debounced; anything that replaces the document, saves or closes must
// flush first, otherwise the last keystrokes never reach the host.
let emitTimer = null;

function cancelPendingContent() {
  clearTimeout(emitTimer);
  emitTimer = null;
}

function emitContent() {
  emitTimer = null;
  // Serialise only when emitting instead of on every keystroke.
  const content = editorView.state.doc.toString();
  if (content === lastEmittedContent) return;
  lastEmittedContent = content;
  postToHost({ type: 'contentChanged', docId: currentDocId, content });
}

function flushPendingContent() {
  if (emitTimer === null) return;
  clearTimeout(emitTimer);
  emitContent();
}

const emitPlugin = ViewPlugin.fromClass(
  class {
    update(update) {
      if ((update.docChanged || update.selectionSet) && !suppressEmit) {
        scheduleCursorStats();
        scheduleSelectionToolbarUpdate(update.view);
      }
      if (update.focusChanged && !update.view.hasFocus) {
        hideSelectionToolbar();
      }
      if (update.docChanged && !suppressEmit) {
        clearTimeout(emitTimer);
        emitTimer = setTimeout(emitContent, 200);
      } else if (update.focusChanged && !update.view.hasFocus) {
        // Deferred: the view cannot be read back reliably mid-update.
        queueMicrotask(flushPendingContent);
      }
    }
    destroy() {
      cancelPendingContent();
    }
  }
);

function sendImageFileToHost(file) {
  if (!file || !file.type.startsWith('image/')) return false;
  const ext = file.type.split('/')[1] || 'png';
  const reader = new FileReader();
  reader.onload = () => {
    const base64 = String(reader.result).split(',')[1];
    if (base64) {
      postToHost({ type: 'requestImageSave', base64, extension: ext });
    }
  };
  reader.readAsDataURL(file);
  return true;
}

const editorExtensions = [
  history(),
  drawSelection(),
  highlightActiveLine(),
  search({ top: true }),
  highlightSelectionMatches(),
  bracketMatching(),
  closeBrackets(),
  // Quotes are left out: auto-pairing apostrophes gets in the way of prose.
  EditorState.languageData.of(() => [{ closeBrackets: { brackets: ['(', '[', '{'] } }]),
  EditorView.inputHandler.of(surroundSelection),
  EditorState.phrases.of(PHRASES),
  EditorView.lineWrapping,
  markdown({ base: markdownLanguage, codeLanguages: languages }),
  syntaxHighlighting(mdHighlightStyle),
  autocompletion({ override: [mdNotebookAutocomplete] }),
  liveBlockField,
  liveInlinePlugin,
  emitPlugin,
  customKeymap,
  keymap.of([...closeBracketsKeymap, ...defaultKeymap, ...historyKeymap, ...searchKeymap, indentWithTab]),
  EditorView.domEventObservers({
    mousedown(event) {
      if (event.button === 0) {
        isPointerDown = true;
        hideSelectionToolbar();
      }
    },
  }),
  EditorView.domEventHandlers({
    paste(event, view) {
      const items = event.clipboardData?.items;
      if (items) {
        for (const item of items) {
          if (item.type.startsWith('image/')) {
            event.preventDefault();
            return sendImageFileToHost(item.getAsFile());
          }
        }
      }

      // Paste URL over selected text -> [selected](url)
      const { from, to } = view.state.selection.main;
      if (from < to) {
        const pasted = (event.clipboardData?.getData('text/plain') || '').trim();
        if (/^https?:\/\/\S+$/i.test(pasted)) {
          event.preventDefault();
          const selected = view.state.sliceDoc(from, to);
          const replacement = `[${selected}](${pasted})`;
          view.dispatch({
            changes: { from, to, insert: replacement },
            selection: { anchor: from + replacement.length },
          });
          return true;
        }
      }

      return false;
    },
    dragover(event) {
      if (event.dataTransfer?.types?.includes('Files')) {
        event.preventDefault();
        return true;
      }
      return false;
    },
    drop(event) {
      const files = event.dataTransfer?.files;
      if (!files || files.length === 0) return false;
      let handled = false;
      for (const file of files) {
        if (sendImageFileToHost(file)) {
          handled = true;
        }
      }
      if (handled) {
        event.preventDefault();
        return true;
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

editorView.scrollDOM.addEventListener('scroll', hideSelectionToolbar, { passive: true });

function endPointerSelection() {
  if (!isPointerDown) return;
  isPointerDown = false;
  editorView.dispatch({ effects: refreshLiveDecorationsEffect.of(null) });
  scheduleSelectionToolbarUpdate(editorView);
}

window.addEventListener('mouseup', endPointerSelection);
window.addEventListener('blur', endPointerSelection);
window.addEventListener('dragend', endPointerSelection);

function setEditorMode(mode) {
  currentMode = mode || 'live';
  isPointerDown = false;
  hideSelectionToolbar();
  if (currentMode === 'reading') {
    editorHost.style.display = 'none';
    readingHost.style.display = 'block';
    refreshReadingView(editorView.state.doc.toString());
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
  document.documentElement.dataset.theme = isDarkTheme ? 'dark' : 'light';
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
  document.body.classList.toggle('readable-line-length', msg.readableLineLength !== false);

  if (mermaidInstance) {
    mermaidInstance.initialize({
      startOnLoad: false,
      theme: isDarkTheme ? 'dark' : 'default',
      securityLevel: 'strict',
    });
  }

  if (currentMode === 'reading') {
    refreshReadingView(editorView.state.doc.toString());
  } else {
    editorView.dispatch({ effects: setModeEffect.of(currentMode) });
    requestAnimationFrame(() => editorView.requestMeasure());
  }
}

function clampCursorOffset(value, textLength) {
  if (typeof value !== 'number' || !Number.isFinite(value)) {
    return textLength;
  }
  return Math.max(0, Math.min(Math.round(value), textLength));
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
        // Switching documents: hand the outgoing edits to the host first. A reload
        // of the same document is authoritative, so its pending edits are dropped.
        if (incomingDocId !== currentDocId) {
          flushPendingContent();
        } else {
          cancelPendingContent();
        }
        suppressEmit = true;

        if (currentDocId && currentDocId !== incomingDocId) {
          saveCurrentSession();
        }

        const restoreToken = ++scrollRestoreToken;
        const cached = incomingDocId ? docSessions.get(incomingDocId) : null;
        if (cached && cached.state.doc.toString() === incomingContent) {
          editorView.setState(cached.state);
          requestAnimationFrame(() => {
            // A scrollToLine that arrived meanwhile wins over the old position.
            if (restoreToken === scrollRestoreToken) editorView.scrollDOM.scrollTop = cached.scrollTop;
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
            cancelPendingContent();
            currentDocId = null;
          }
        }
        break;
      }
      case 'flush': {
        flushPendingContent();
        postToHost({ type: 'flushed', requestId: msg.requestId || '' });
        break;
      }
      case 'syncContent': {
        // The same note was edited in the other split pane.
        if (!msg.docId || msg.docId !== currentDocId) break;
        const incoming = (msg.content || '').replace(/\r\n?/g, '\n');
        const change = computeMinimalChange(editorView.state.doc.toString(), incoming);
        cancelPendingContent();
        lastEmittedContent = incoming;
        if (!change) break;
        suppressEmit = true;
        editorView.dispatch({ changes: change, annotations: Transaction.addToHistory.of(false) });
        suppressEmit = false;
        if (currentMode === 'reading') refreshReadingView(incoming);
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
        scrollRestoreToken++;
        if (currentMode === 'reading') {
          readingRender.then(() => scrollReadingToLine(lineNum));
          break;
        }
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
        const offset = clampCursorOffset(msg.cursorOffset, text.length);
        editorView.dispatch({
          changes: { from, to, insert: text },
          selection: { anchor: from + offset },
        });
        editorView.focus();
        break;
      }
      case 'replaceContent': {
        const text = msg.text || '';
        const offset = clampCursorOffset(msg.cursorOffset, text.length);
        const docLength = editorView.state.doc.length;
        editorView.dispatch({
          changes: { from: 0, to: docLength, insert: text },
          selection: { anchor: offset },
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
            insertWikiLink(editorView);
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
            insertBlockSnippet(editorView, TABLE_SNIPPET, 2, 6);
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
            insertBlockSnippet(editorView, MERMAID_SNIPPET);
            break;
          }
          case 'callout': {
            insertBlockSnippet(editorView, CALLOUT_SNIPPET, 10, 12);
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
        rebuildKnownNoteNames();
        if (currentMode === 'reading') {
          refreshReadingView(editorView.state.doc.toString());
        } else {
          editorView.dispatch({ effects: setModeEffect.of(currentMode) });
        }
        break;
      }
      case 'updateImages': {
        const incoming = msg.paths || [];
        if (incoming.join('\n') === imagePaths.join('\n')) break;
        imagePaths = incoming;
        if (currentMode === 'reading') {
          refreshReadingView(editorView.state.doc.toString());
        } else {
          editorView.dispatch({ effects: refreshLiveDecorationsEffect.of(null) });
        }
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
          exportClone.querySelectorAll('.code-copy-btn').forEach((btn) => btn.remove());
          await inlineLocalImagesForExport(exportClone);

          const computed = getComputedStyle(document.documentElement);
          const vars = [
            '--md-bg', '--md-card', '--md-border', '--md-accent',
            '--md-text-primary', '--md-text-secondary', '--md-text-muted',
            '--md-code-bg', '--md-link', '--md-tag-bg', '--md-tag-text',
            '--md-font-family', '--md-font-size', '--md-line-height',
            '--syn-keyword', '--syn-string', '--syn-number', '--syn-comment',
            '--syn-function', '--syn-type', '--syn-variable', '--syn-operator',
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
table { border-collapse: separate; border-spacing: 0; width: 100%; margin: 14px 0; border: 1px solid var(--md-border, #d0d7de); border-radius: 8px; overflow: hidden; }
th, td { border-right: 1px solid var(--md-border, #d0d7de); border-bottom: 1px solid var(--md-border, #d0d7de); padding: 9px 13px; text-align: left; }
th:last-child, td:last-child { border-right: none; }
tr:last-child td { border-bottom: none; }
th { background: var(--md-card, #f6f8fa); font-weight: 600; }
.md-callout { border: 1px solid var(--md-border, #d0d7de); border-left: 4px solid var(--md-accent, #2563eb); background: var(--md-card, #f6f8fa); border-radius: 8px; padding: 12px 16px; margin: 12px 0; }
.md-callout-title { display: flex; align-items: center; gap: 8px; font-weight: 650; margin-bottom: 6px; }
.code-lang-label { display: block; font-size: 11px; text-transform: uppercase; color: var(--md-text-muted, #6e7781); margin-bottom: 6px; }
img { max-width: 100%; border-radius: 8px; }
mark.md-highlight { background: rgba(255, 212, 59, 0.35); padding: 0 3px; border-radius: 3px; }
.reading-frontmatter { display: flex; flex-wrap: wrap; gap: 6px; margin-bottom: 16px; padding-bottom: 12px; border-bottom: 1px solid var(--md-border, #d0d7de); }
.fm-chip { background: var(--md-card, #f6f8fa); border: 1px solid var(--md-border, #d0d7de); color: var(--md-text-secondary, #57606a); padding: 2px 8px; border-radius: 6px; font-size: 0.8em; }
.md-mermaid-block { text-align: center; padding: 8px 0; }
.syn-keyword { color: var(--syn-keyword); font-weight: 500; }
.syn-string { color: var(--syn-string); }
.syn-number { color: var(--syn-number); }
.syn-comment { color: var(--syn-comment); font-style: italic; }
.syn-function { color: var(--syn-function); }
.syn-type { color: var(--syn-type); }
.syn-variable { color: var(--syn-variable); }
.syn-operator { color: var(--syn-operator); }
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
