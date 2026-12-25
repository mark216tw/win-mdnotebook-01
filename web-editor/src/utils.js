import DOMPurify from 'dompurify';

export const CALLOUT_META = {
  note: { icon: '📝', label: 'Note', cls: 'note' },
  info: { icon: 'ℹ️', label: 'Info', cls: 'info' },
  tip: { icon: '💡', label: 'Tip', cls: 'tip' },
  success: { icon: '✅', label: 'Success', cls: 'success' },
  important: { icon: '✨', label: 'Important', cls: 'important' },
  example: { icon: '📌', label: 'Example', cls: 'example' },
  warning: { icon: '⚠️', label: 'Warning', cls: 'warning' },
  question: { icon: '❓', label: 'Question', cls: 'question' },
  caution: { icon: '🔥', label: 'Caution', cls: 'caution' },
  danger: { icon: '🚨', label: 'Danger', cls: 'danger' },
  bug: { icon: '🐛', label: 'Bug', cls: 'bug' },
  quote: { icon: '💬', label: 'Quote', cls: 'quote' },
};

export function getCalloutMeta(rawKind) {
  const key = (rawKind || 'note').toLowerCase();
  return CALLOUT_META[key] || { icon: '📝', label: rawKind || 'Note', cls: 'note' };
}

export function resolveVaultAssetUrl(rawPath) {
  if (!rawPath) return '';
  if (/^(https?:|data:|blob:)/i.test(rawPath)) return rawPath;
  const cleaned = rawPath.replace(/\\/g, '/').replace(/^\/+/, '');
  return `https://vault.mdnotebook/${encodeURI(cleaned)}`;
}

export function getTodayIsoDate(now = new Date()) {
  const y = now.getFullYear();
  const m = String(now.getMonth() + 1).padStart(2, '0');
  const d = String(now.getDate()).padStart(2, '0');
  return `${y}-${m}-${d}`;
}

export function escapeHtml(str) {
  return String(str)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

/** Cleans HTML rendered from note content, which may come from anyone. */
export function sanitizeHtml(dirtyHtml) {
  return DOMPurify.sanitize(dirtyHtml, {
    FORBID_TAGS: ['style', 'form'],
  });
}

/** Smallest single replacement turning oldText into newText (null when equal). */
export function computeMinimalChange(oldText, newText) {
  if (oldText === newText) return null;
  const max = Math.min(oldText.length, newText.length);
  let start = 0;
  while (start < max && oldText[start] === newText[start]) start++;
  let tail = 0;
  while (tail < max - start && oldText[oldText.length - 1 - tail] === newText[newText.length - 1 - tail]) tail++;
  return { from: start, to: oldText.length - tail, insert: newText.slice(start, newText.length - tail) };
}
