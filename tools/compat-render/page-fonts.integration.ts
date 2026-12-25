// Checks which fonts Chromium prints with on Windows and macOS.
import assert from 'node:assert/strict';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { documentOf } from './cases.ts';
import { Chromium } from './chromium.ts';
import { hostPlatform, loadEnvironment } from './environment.ts';
import type { Resource } from './host.ts';
import { embeddedFonts } from './page-fonts.ts';
import { Store } from './store.ts';

const own: Resource = {
  kind: 'font',
  name: 'm.ttf',
  path: resolve(import.meta.dirname, '../../tests/compat/fonts/platform-metrics.ttf'),
};
const pages: [string, string[]][] = [
  ['<p>A <b>A</b> <i>A</i></p>', ['DejaVuSerif', 'DejaVuSerif-Bold', 'DejaVuSerif-Italic']],
  ["<p style='font-family:serif'>A</p>", ['DejaVuSerif']],
  ["<p style='font-family:sans-serif'>A</p>", ['DejaVuSans']],
  ["<p style='font-family:DejaVu Sans;font-stretch:semi-condensed'>A</p>", ['DejaVuSansCondensed']],
  // Chrome on macOS prints the normal width here: a generic family is always an installed font there.
  ["<p style='font-family:sans-serif;font-stretch:semi-condensed'>A</p>", [hostPlatform() === 'macos' ? 'DejaVuSans' : 'DejaVuSansCondensed']],
  ['<pre>A</pre><code>A</code>', ['DejaVuSansMono']],
  ["<p style='font-family:Arial'>A</p>", ['DejaVuSans']],
  ["<p style='font-family:No Such Family'>A</p>", ['DejaVuSerif']],
  ["<iframe srcdoc='<p style=font-family:Arial>A</p>'></iframe>", ['DejaVuSans']],
  ["<style>@font-face{font-family:Arial;src:url(m.ttf)}</style><p style='font-family:Arial'>A</p>", ['FactsPDFMetrics']],
];

const workDir = mkdtempSync(join(tmpdir(), 'factspdf-page-fonts-'));
let browser: Chromium | undefined;
try {
  browser = await Chromium.launch(loadEnvironment(), new Store(join(workDir, 'store')), { concurrency: 1 });
  const printed: [string, string[]][] = [];
  for (const [body] of pages) {
    const pdf = await browser.print(documentOf(body), [own]);
    assert.ok(pdf !== undefined, body);
    printed.push([body, embeddedFonts(pdf)]);
  }
  assert.deepEqual(printed, pages);
  // Chrome takes system-ui from the operating system, whatever is installed; a case that uses it must fail the run.
  const system = await browser.print(documentOf("<p style='font-family:system-ui'>A</p>"));
  assert.equal(browser.foreignFonts(system!).length, 1, String(embeddedFonts(system!)));
  console.log(`page-fonts.integration: ${pages.length} pages print the supplied fonts`);
} finally {
  if (browser) await browser.close();
  rmSync(workDir, { recursive: true, force: true });
}
