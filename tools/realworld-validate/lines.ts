// Prints every text line of two PDFs side by side with how far each is from its place in the other,
// to find the first line where a converted document leaves the Chrome reference.
// Usage: node tools/realworld-validate/lines.ts <factspdf.pdf> <chrome.pdf>
import { readFileSync } from 'node:fs';
import { inspectPdf } from './pdf.ts';

const [ownPath, referencePath] = process.argv.slice(2);
if (!ownPath || !referencePath) throw new Error('usage: node tools/realworld-validate/lines.ts <factspdf.pdf> <chrome.pdf>');
const own = await inspectPdf(readFileSync(ownPath));
const reference = await inspectPdf(readFileSync(referencePath));
const fixed = (value: number | undefined) => (value === undefined ? '' : value.toFixed(2)).padStart(8);
for (let page = 0; page < Math.max(own.pageData.length, reference.pageData.length); page++) {
  console.log(`page ${page + 1}        x (own, chrome)    baseline (own, chrome)   dx     dy   text`);
  const a = own.pageData[page]?.lineGeometry ?? [];
  const b = reference.pageData[page]?.lineGeometry ?? [];
  for (let line = 0; line < Math.max(a.length, b.length); line++) {
    const delta = (key: 'x' | 'baseline') => (a[line] && b[line] ? (a[line][key] - b[line][key]).toFixed(2) : '').padStart(7);
    const text = b[line]?.text ?? a[line]?.text ?? '';
    const differs = a[line] && b[line] && a[line].text !== b[line].text ? `  | own: ${a[line].text}` : '';
    console.log(`${fixed(a[line]?.x)}${fixed(b[line]?.x)}  ${fixed(a[line]?.baseline)}${fixed(b[line]?.baseline)} ${delta('x')}${delta('baseline')}  ${text.slice(0, 60)}${differs.slice(0, 60)}`);
  }
}
