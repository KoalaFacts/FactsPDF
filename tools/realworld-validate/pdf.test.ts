import test from 'node:test';
import assert from 'node:assert/strict';
import { slantDifference } from './model.ts';
import { inspectPdf, makeLines } from './pdf.ts';

/** One line of text drawn in two fonts: `Total` upright and `due` in the given font and text matrix. */
function pdf(secondFont: string, slant = 0): Uint8Array {
  const content = `BT /F1 12 Tf 1 0 0 1 50 100 Tm (Total) Tj /F2 12 Tf 1 0 ${slant} 1 90 100 Tm (due) Tj ET`;
  const objects = [
    '<< /Type /Catalog /Pages 2 0 R >>',
    '<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
    '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 4 0 R /Resources << /Font << /F1 5 0 R /F2 6 0 R >> >> >>',
    `<< /Length ${content.length} >>\nstream\n${content}\nendstream`,
    '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>',
    `<< /Type /Font /Subtype /Type1 /BaseFont /${secondFont} >>`,
  ];
  let file = '%PDF-1.4\n';
  const offsets = objects.map((body, index) => {
    const offset = file.length;
    file += `${index + 1} 0 obj\n${body}\nendobj\n`;
    return offset;
  });
  const xref = file.length;
  file += `xref\n0 7\n0000000000 65535 f \n${offsets.map((offset) => `${String(offset).padStart(10, '0')} 00000 n \n`).join('')}`;
  return Buffer.from(`${file}trailer\n<< /Size 7 /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`, 'latin1');
}

test('lost italics are found by font name and by slanted text matrix', async () => {
  const upright = await inspectPdf(pdf('Helvetica'));
  const italic = await inspectPdf(pdf('Helvetica-Oblique'));
  const skewed = await inspectPdf(pdf('Helvetica', 0.2));
  assert.equal(italic.pageData[0].lineGeometry[0].slanted, 'due');
  assert.equal(slantDifference(upright.pageData, upright.pageData), null);
  assert.equal(slantDifference(upright.pageData, italic.pageData)?.page, 1);
  assert.equal(slantDifference(skewed.pageData, italic.pageData), null);
});

test('a line of two columns has the same baseline however many items its text is cut into', () => {
  const item = (str: string, x: number, y: number, width: number) => ({ str, x, y, width, fontSize: 10, slanted: false });
  // A label two points above a sentence on the same visual line: once as two items, once with the sentence in ten.
  const whole = makeLines([item('6000', 10, 102, 20), item('abcdefghij', 100, 100, 100)]);
  const cut = makeLines([item('6000', 10, 102, 20), ...[...'abcdefghij'].map((letter, index) => item(letter, 100 + 10 * index, 100, 10))]);
  assert.equal(whole.length, 1);
  assert.equal(cut.length, 1);
  assert.ok(Math.abs(whole[0].baseline - cut[0].baseline) < 0.001);
  // A line that really stands elsewhere still has another baseline.
  const moved = makeLines([item('6000', 10, 103.5, 20), item('abcdefghij', 100, 101.5, 100)]);
  assert.ok(Math.abs(moved[0].baseline - whole[0].baseline) > 1.4);
});
