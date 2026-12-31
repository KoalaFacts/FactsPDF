import type { PdfInspection, PdfPageInspection } from './model.ts';

// PDF.js is used only as an independent PDF reader for text/page inspection. Rendering and reference
// printing run in Chromium. The legacy Node build needs no canvas for text extraction.
async function loadPdfjs(): Promise<any> {
  return import('../compat-render/node_modules/pdfjs-dist/legacy/build/pdf.mjs');
}

interface RawTextItem {
  str?: string;
  transform?: number[];
  width?: number;
  height?: number;
  fontName?: string;
}

interface PositionedItem {
  str: string;
  x: number;
  y: number;
  width: number;
  fontSize: number;
  slanted: boolean;
}

/** Italic by font name, or upright glyphs slanted by the text matrix. */
function isSlanted(page: any, raw: RawTextItem, transform: number[]): boolean {
  const font = raw.fontName && page.commonObjs.has(raw.fontName) ? page.commonObjs.get(raw.fontName) : null;
  if (/italic|oblique/i.test(font?.name ?? '')) return true;
  const [a, b, c, d] = transform;
  return Math.abs(a * c + b * d) > 0.1 * Math.hypot(a, b) * Math.hypot(c, d);
}

export function makeLines(items: PositionedItem[]): PdfPageInspection['lineGeometry'] {
  // Reconstruct visual lines from PDF coordinates rather than trusting text-object order or hasEOL.
  // Paint order can interleave emphasis marks, text-stroke passes and transformed inline badges; the
  // rendered page, however, still has a top-to-bottom and left-to-right reading order.
  if (items.length === 0) return [];
  const sorted = [...items].sort((a, b) => b.y - a.y || a.x - b.x);
  const lines: { y: number; weight: number; items: PositionedItem[] }[] = [];
  for (const item of sorted) {
    // Two items share a visual line only when both of their font boxes are close: a small footer
    // page number near a larger body baseline must not be merged just because the body font is large.
    const existing = lines.find((line) => {
      const smallest = Math.min(item.fontSize, ...line.items.map((member) => member.fontSize));
      return Math.abs(line.y - item.y) <= Math.max(1.5, Math.min(5, smallest * 0.45));
    });
    if (existing) {
      // A line's baseline is the mean of its items' by the width of their text, so it does not depend on how
      // many items a PDF writer cuts the same text into (Chrome writes one for each shaped Arabic word or less).
      const weight = Math.max(item.width, 0.01);
      existing.items.push(item);
      existing.y = (existing.y * existing.weight + item.y * weight) / (existing.weight + weight);
      existing.weight += weight;
    } else {
      lines.push({ y: item.y, weight: Math.max(item.width, 0.01), items: [item] });
    }
  }
  lines.sort((a, b) => b.y - a.y);
  const result: PdfPageInspection['lineGeometry'] = [];
  for (const line of lines) {
    const ordered = line.items.sort((a, b) => a.x - b.x);
    let text = '';
    let slanted = '';
    let right = Number.NEGATIVE_INFINITY;
    let rightIsSpace = false;
    for (const item of ordered) {
      if (text.length > 0 && item.x > right + Math.max(0.8, item.fontSize * 0.12)
          && !/\s$/.test(text) && !/^\s/.test(item.str)) text += ' ';
      text += item.str;
      if (item.slanted) slanted += item.str;
      if (item.x + item.width > right) {
        right = item.x + item.width;
        // Chrome ends some runs with the space that precedes the next box; its advance is not ink.
        rightIsSpace = /\s$/.test(item.str);
      }
    }
    if (text.trim().length > 0) {
      result.push({ text, slanted, x: ordered[0].x, right, rightIsSpace, baseline: line.y, itemCount: ordered.length });
    }
  }
  return result;
}

export async function inspectPdf(bytes: Uint8Array): Promise<PdfInspection> {
  const pdfjs = await loadPdfjs();
  const loading = pdfjs.getDocument({ data: new Uint8Array(bytes), useSystemFonts: false, verbosity: 0, fontExtraProperties: true });
  const document = await loading.promise;
  const meta = await document.getMetadata().catch(() => ({ info: {} }));
  const pageData: PdfPageInspection[] = [];
  const fullTextParts: string[] = [];
  for (let pageNumber = 1; pageNumber <= document.numPages; pageNumber++) {
    const page = await document.getPage(pageNumber);
    const view: number[] = page.view;
    const width = view[2] - view[0];
    const height = view[3] - view[1];
    // Loads the page's fonts, whose names (kept by fontExtraProperties) tell italic from upright text.
    await page.getOperatorList();
    const content = await page.getTextContent();
    const positioned: PositionedItem[] = [];
    for (const raw of content.items as RawTextItem[]) {
      const str = raw.str;
      if (typeof str !== 'string' || str.trim().length === 0) continue;
      const transform = raw.transform ?? [1, 0, 0, 1, 0, 0];
      const x = transform[4] ?? 0;
      const y = transform[5] ?? 0;
      if (!Number.isFinite(x) || !Number.isFinite(y)) continue;
      const heightValue = raw.height && raw.height > 0 ? raw.height : Math.abs(transform[3] ?? 0);
      positioned.push({ str, x, y, width: raw.width ?? 0, fontSize: Math.max(1, heightValue), slanted: isSlanted(page, raw, transform) });
    }
    const geometry = makeLines(positioned);
    const lines = geometry.map((line) => line.text);
    const text = lines.join('\n');
    fullTextParts.push(text);
    pageData.push({ width, height, text, lines, lineGeometry: geometry });
    page.cleanup();
  }
  const info = meta?.info as Record<string, unknown> | undefined;
  const title = typeof info?.Title === 'string' ? info.Title : null;
  await loading.destroy();
  return { pages: document.numPages, fullText: fullTextParts.join('\n'), pageData, title };
}