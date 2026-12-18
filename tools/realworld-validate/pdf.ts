import type { PdfInspection, PdfPageInspection } from './model.ts';

// PDF.js is used only as an independent PDF reader for text/page inspection. Rendering and reference
// printing run in Chromium. The legacy Node build needs no canvas for text extraction.
async function loadPdfjs(): Promise<any> {
  return import('../compat-render/node_modules/pdfjs-dist/legacy/build/pdf.mjs');
}

interface RawTextItem {
  str?: string;
  hasEOL?: boolean;
  transform?: number[];
  width?: number;
  height?: number;
}

export async function inspectPdf(bytes: Uint8Array): Promise<PdfInspection> {
  const pdfjs = await loadPdfjs();
  const loading = pdfjs.getDocument({ data: new Uint8Array(bytes), useSystemFonts: false, verbosity: 0 });
  const document = await loading.promise;
  const meta = await document.getMetadata().catch(() => ({ info: {} }));
  const pageData: PdfPageInspection[] = [];
  const fullTextParts: string[] = [];
  for (let pageNumber = 1; pageNumber <= document.numPages; pageNumber++) {
    const page = await document.getPage(pageNumber);
    const view: number[] = page.view;
    const width = view[2] - view[0];
    const height = view[3] - view[1];
    const content = await page.getTextContent();
    const items = (content.items as RawTextItem[]).filter((item) => typeof item.str === 'string');
    const lines: string[] = [];
    const lineGeometry: PdfPageInspection['lineGeometry'] = [];
    let current = '';
    let currentX = Number.POSITIVE_INFINITY;
    let currentY = 0;
    let currentCount = 0;
    const finish = () => {
      if (current.trim().length > 0) {
        lines.push(current);
        lineGeometry.push({ text: current, x: currentX, baseline: currentY, itemCount: currentCount });
      }
      current = '';
      currentX = Number.POSITIVE_INFINITY;
      currentY = 0;
      currentCount = 0;
    };
    for (const item of items) {
      const value = item.str ?? '';
      if (value.length === 0 && !item.hasEOL) continue;
      const transform = item.transform ?? [1, 0, 0, 1, 0, 0];
      if (value.trim().length > 0) {
        current += value;
        currentX = Math.min(currentX, transform[4] ?? 0);
        currentY = transform[5] ?? 0;
        currentCount++;
      } else if (current.length > 0) {
        current += value;
      }
      if (item.hasEOL) finish();
    }
    finish();
    const text = lines.join('\n');
    fullTextParts.push(text);
    pageData.push({ width, height, text, lines, lineGeometry });
    page.cleanup();
  }
  const info = meta?.info as Record<string, unknown> | undefined;
  const title = typeof info?.Title === 'string' ? info.Title : null;
  await loading.destroy();
  return { pages: document.numPages, fullText: fullTextParts.join('\n'), pageData, title };
}