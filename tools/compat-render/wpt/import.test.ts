import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { decodeWptDocument, importWptSuite } from './import.ts';

test('importWptSuite classifies reftest, print-reftest, visual, skips refs/support, and counts all 8 exclusions', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-import-'));
  try {
    const write = (rel: string, content: string): void => {
      const full = join(root, rel);
      mkdirSync(join(full, '..'), { recursive: true });
      writeFileSync(full, content, 'utf8');
    };

    write('fonts/Ahem.ttf', 'ahem-bytes');
    write('fonts/ahem.css', "@font-face { font-family: 'Ahem'; src: url('/fonts/Ahem.ttf'); }");

    // 1. Static screen reftest (XHTML)
    write(
      'css/css-flexbox/flex-row-001.xht',
      `<html xmlns="http://www.w3.org/1999/xhtml"><head>
        <link rel="help" href="https://drafts.csswg.org/css-flexbox/#propdef-flex-direction"/>
        <link rel="match" href="reference/flex-row-ref.xht"/>
        <style>div { display: flex; }</style>
      </head><body><div>A</div></body></html>`,
    );
    write('css/css-flexbox/reference/flex-row-ref.xht', '<html><body><div>A</div></body></html>');

    // Reference without reference/ directory name still skipped via pass-1 link target collection
    write(
      'css/css-flexbox/flex-row-002.html',
      '<!doctype html><link rel="match" href="target-only.html"><style>div{color:green}</style><div>B</div>',
    );
    write('css/css-flexbox/target-only.html', '<!doctype html><div>B</div>');

    // 2. Print reftest
    write(
      'css/css-page/margin-001-print.html',
      '<!doctype html><link rel="match" href="margin-ref.html"><link rel="help" href="https://drafts.csswg.org/css-page-3/#at-ruledef-page"><style>@page{margin:10pt}</style><div>P</div>',
    );
    write('css/css-page/margin-ref.html', '<!doctype html><div>P</div>');

    // 3. Visual test (JSON script is non-executable and allowed)
    write(
      'html/rendering/widgets/button-visual.html',
      '<!doctype html><script type="application/json">{"ok":true}</script><button>Go</button>',
    );

    // Support HTML with neither match/mismatch nor help/-visual is skipped
    write('css/css-flexbox/helper-plain.html', '<!doctype html><div>Helper</div>');

    // All 8 exclusion reasons
    write('css/css-box/div-crash.html', '<!doctype html><div>crash</div>');
    write('css/css-box/div-manual.html', '<!doctype html><div>manual</div>');
    write('css/css-box/dom-test.html', '<!doctype html><script src="/resources/testharness.js"></script>');
    write('css/css-box/sub-001.sub.html', '<!doctype html><link rel="match" href="margin-ref.html"><div>{{host}}</div>');
    write(
      'css/css-box/js-001.html',
      '<!doctype html><link rel="match" href="margin-ref.html"><script>window.x=1;</script>',
    );
    write(
      'css/css-box/iframe-001.html',
      '<!doctype html><link rel="match" href="margin-ref.html"><iframe src="helper.html"></iframe>',
    );
    write(
      'css/css-box/anim-001.html',
      '<!doctype html><link rel="match" href="margin-ref.html"><style>@keyframes k { from {} }</style>',
    );
    write(
      'css/css-box/scroll-001.html',
      '<!doctype html><link rel="match" href="margin-ref.html"><style>div { scrollbar-width: none; }</style>',
    );

    // Directory and meta-flag exclusions
    write('css/css-zoom/crashtests/zoom-nested.html', '<!doctype html><link rel="help" href="https://example.org/#x"><div>Z</div>');
    write('css/css-box/manual/focus-001.html', '<!doctype html><link rel="match" href="../margin-ref.html"><div>F</div>');
    write(
      'css/css-box/interact-flag.html',
      '<!doctype html><meta name="flags" content="interact"><link rel="match" href="margin-ref.html"><div>I</div>',
    );
    write(
      'css/css-box/animated-flag.html',
      '<!doctype html><meta name="flags" content="ahem animated"><link rel="match" href="margin-ref.html"><div>A</div>',
    );
    write(
      'css/css-view-transitions/animation/sample-001.html',
      '<!doctype html><link rel="match" href="margin-ref.html"><div>V</div>',
    );

    const first = importWptSuite(root);
    const second = importWptSuite(root);

    assert.equal(first.manifest.counts.imported, 4);
    assert.deepEqual(first.manifest.counts.byKind, {
      reftest: 2,
      'print-reftest': 1,
      visual: 1,
    });
    assert.equal(first.manifest.counts.skippedSupport, 2);
    assert.deepEqual(first.manifest.excluded, {
      crash: 2,
      manual: 3,
      testharness: 1,
      'server-substitution': 1,
      javascript: 1,
      'embedded-or-media': 1,
      animation: 3,
      scrollbars: 1,
    });
    assert.equal(first.manifest.counts.excludedTotal, 13);
    assert.deepEqual(first.manifest.byFeature, {
      'atrule.@page': ['wpt/css/css-page/margin-001-print.html'],
      'css.flex-direction': ['wpt/css/css-flexbox/flex-row-001.xht'],
    });
    assert.deepEqual(first.cases.map((c) => [c.name, c.contentType, c.kind]), [
      ['wpt/css/css-flexbox/flex-row-001.xht', 'application/xhtml+xml; charset=utf-8', 'reftest'],
      ['wpt/css/css-flexbox/flex-row-002.html', 'text/html; charset=utf-8', 'reftest'],
      ['wpt/css/css-page/margin-001-print.html', 'text/html; charset=utf-8', 'print-reftest'],
      ['wpt/html/rendering/widgets/button-visual.html', 'text/html; charset=utf-8', 'visual'],
    ]);
    assert.doesNotMatch(first.cases[0].html, /rel=["']match["']/i);
    assert.match(first.cases[0].html, /rel=["']help["']/i);
    assert.doesNotMatch(first.cases[1].html, /rel=["']match["']/i);
    assert.ok(first.cases[0].inertControl);
    assert.doesNotMatch(first.cases[0].inertControl!, /<style/i);
    assert.equal(first.cases[3].inertControl, first.cases[3].html);
    assert.deepEqual(
      first.cases.map((c) => c.hash),
      second.cases.map((c) => c.hash),
    );
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('decodeWptDocument and importWptSuite honor declared charsets and skip undecodable non-UTF-8 files', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-encoding-'));
  try {
    const writeBytes = (rel: string, data: Uint8Array | Buffer): void => {
      const full = join(root, rel);
      mkdirSync(join(full, '..'), { recursive: true });
      writeFileSync(full, data);
    };

    writeBytes(
      'css/css-text/latin-visual.html',
      Buffer.concat([
        Buffer.from('<!doctype html><meta charset="windows-1252"><p>', 'latin1'),
        Buffer.from([0xe9]),
        Buffer.from('</p>', 'latin1'),
      ]),
    );

    const utf16Text = '<!doctype html><title>U16</title><p>café</p>';
    const utf16Le = Buffer.concat([Buffer.from([0xff, 0xfe]), Buffer.from(utf16Text, 'utf16le')]);
    writeBytes('css/css-text/utf16-visual.html', utf16Le);

    writeBytes(
      'css/css-text/header-visual.html',
      Buffer.concat([Buffer.from('<!doctype html><p>', 'latin1'), Buffer.from([0xc0]), Buffer.from('</p>', 'latin1')]),
    );
    writeBytes(
      'css/css-text/header-visual.html.headers',
      Buffer.from('Content-Type: text/html; charset=windows-1251\n', 'utf8'),
    );

    writeBytes(
      'css/css-text/iso-visual.xhtml',
      Buffer.concat([
        Buffer.from('<?xml version="1.0" encoding="iso-8859-1"?><html xmlns="http://www.w3.org/1999/xhtml"><p>', 'latin1'),
        Buffer.from([0xe9]),
        Buffer.from('</p></html>', 'latin1'),
      ]),
    );

    const badBytes = Buffer.concat([Buffer.from('<!doctype html><p>', 'latin1'), Buffer.from([0xe9]), Buffer.from('</p>', 'latin1')]);
    assert.equal(decodeWptDocument(badBytes, { isXhtml: false }), undefined);
    assert.equal(decodeWptDocument(Buffer.from([0xfe, 0xff, 0xd8, 0x00]), { isXhtml: false }), undefined);
    writeBytes('css/css-text/bad-encoding-visual.html', badBytes);

    writeBytes(
      'css/css-text/win1252.css',
      Buffer.concat([Buffer.from('@charset "windows-1252"; p::before { content: "', 'latin1'), Buffer.from([0xe9]), Buffer.from('"; }\n', 'latin1')]),
    );
    writeBytes(
      'css/css-text/legacy-css-visual.html',
      Buffer.from('<!doctype html><link rel="stylesheet" href="win1252.css"><p>Hi</p>', 'utf8'),
    );

    writeBytes('css/css-text/plain.css', Buffer.from('p { color: red; }\n', 'utf8'));
    writeBytes('css/css-text/plain.css.headers', Buffer.from('Content-Type: text/plain\nX-Content-Type-Options: nosniff\n', 'utf8'));
    writeBytes(
      'css/css-text/bad-mime-visual.html',
      Buffer.from('<!doctype html><link rel="stylesheet" href="plain.css"><p>Hi</p>', 'utf8'),
    );
    writeBytes(
      'css/css-text/link-header-visual.html',
      Buffer.from('<!doctype html><p>Hi</p>', 'utf8'),
    );
    writeBytes(
      'css/css-text/link-header-visual.html.headers',
      Buffer.from('Link: <plain.css>; rel="stylesheet"\n', 'utf8'),
    );

    writeBytes('css/css-text/support/image.py', Buffer.from('def main(req, res): return 200, [], b"png"\n', 'utf8'));
    writeBytes(
      'css/css-text/py-handler-visual.html',
      Buffer.from('<!doctype html><img src="support/image.py">', 'utf8'),
    );

    const { cases, manifest } = importWptSuite(root);
    const byName = new Map(cases.map((c) => [c.name, c.html]));
    assert.equal(byName.get('wpt/css/css-text/latin-visual.html')?.includes('é'), true);
    assert.equal(byName.get('wpt/css/css-text/latin-visual.html')?.includes('\uFFFD'), false);
    assert.equal(byName.get('wpt/css/css-text/utf16-visual.html'), utf16Text);
    assert.equal(byName.get('wpt/css/css-text/header-visual.html')?.includes('А'), true);
    assert.equal(byName.get('wpt/css/css-text/iso-visual.xhtml')?.includes('é'), true);
    assert.equal(byName.has('wpt/css/css-text/bad-encoding-visual.html'), false);
    assert.equal(byName.has('wpt/css/css-text/legacy-css-visual.html'), false);
    assert.equal(byName.has('wpt/css/css-text/bad-mime-visual.html'), false);
    assert.equal(byName.has('wpt/css/css-text/link-header-visual.html'), false);
    assert.equal(byName.has('wpt/css/css-text/py-handler-visual.html'), false);
    assert.equal(manifest.counts.imported, 4);
    assert.equal(manifest.counts.skippedSupport, 4);
    assert.equal(manifest.excluded['server-substitution'], 1);
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('importWptSuite checks parsed script type and resolves ref links against base href with URL decoding', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-base-script-'));
  try {
    const write = (rel: string, html: string): void => {
      const full = join(root, rel);
      mkdirSync(join(full, '..'), { recursive: true });
      writeFileSync(full, html, 'utf8');
    };

    write(
      'css/css-text/data-type-script-visual.html',
      '<!doctype html><script data-type="application/json">document.querySelector("p").textContent = "After"</script><p>Before</p>',
    );
    write(
      'css/css-text/real-json-script-visual.html',
      '<!doctype html><script type="application/json">{"ok":true}</script><p>Static</p>',
    );
    write(
      'css/css-text/base-test.html',
      '<!doctype html><base href="sub/"><link rel="match" href="other-visual.html"><link rel="match" href="ref%20target.html"><p>Ref</p>',
    );
    write('css/css-text/other-visual.html', '<!doctype html><p>Independent visual</p>');
    write('css/css-text/sub/other-visual.html', '<!doctype html><p>Target ref</p>');
    write('css/css-text/sub/ref target.html', '<!doctype html><p>Decoded ref</p>');

    const { cases, manifest } = importWptSuite(root);
    const names = new Set(cases.map((c) => c.name));
    assert.equal(names.has('wpt/css/css-text/data-type-script-visual.html'), false);
    assert.equal(names.has('wpt/css/css-text/real-json-script-visual.html'), true);
    assert.equal(names.has('wpt/css/css-text/base-test.html'), true);
    assert.equal(names.has('wpt/css/css-text/other-visual.html'), true);
    assert.equal(names.has('wpt/css/css-text/sub/other-visual.html'), false);
    assert.equal(names.has('wpt/css/css-text/sub/ref target.html'), false);
    assert.equal(manifest.excluded.javascript, 1);
    assert.equal(manifest.counts.imported, 3);
    assert.equal(manifest.counts.skippedSupport, 2);
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});
