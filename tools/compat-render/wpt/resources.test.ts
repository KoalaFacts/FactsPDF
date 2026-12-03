import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { collectWptResources, stripAuthorCss, stripWptHarnessLinks } from './resources.ts';

test('stripWptHarnessLinks removes match, mismatch, and reviewer links while keeping stylesheet, help, author, and comments', () => {
  const html = `<!doctype html>
  <head>
    <!-- <link rel="match" href="commented.html"> -->
    <link rel="match" href="ref.html">
    <LINK REL="mismatch" HREF="notref.html">
    <link rel="reviewer" href="mailto:reviewer@example.org">
    <link rel="help" href="https://drafts.csswg.org/css-flexbox/">
    <link rel="author" href="mailto:author@example.org">
    <link rel="alternate" href="alt.html">
    <link rel="stylesheet" href="/fonts/ahem.css">
    <link rel="ſtyleſheet" href="weird.css">
  </head>`;

  const stripped = stripWptHarnessLinks(html);
  assert.doesNotMatch(stripped, /href="ref\.html"/);
  assert.doesNotMatch(stripped, /href="notref\.html"/);
  assert.doesNotMatch(stripped, /reviewer@example\.org/);
  assert.match(stripped, /<!-- <link rel="match" href="commented\.html"> -->/);
  assert.match(stripped, /rel="help"/);
  assert.match(stripped, /rel="author"/);
  assert.match(stripped, /rel="alternate"/);
  assert.match(stripped, /rel="stylesheet"/);
  assert.match(stripped, /rel="ſtyleſheet"/);
});

test('stripAuthorCss removes style blocks, stylesheet links, xml-stylesheet, and inline styles while keeping markup', () => {
  const html = `<?xml-stylesheet href="support/a.css" type="text/css"?>
<!doctype html>
<html>
<head>
  <link rel="match" href="ref.html">
  <link rel="stylesheet" href="/fonts/ahem.css">
  <style>.box { color: red; }</style>
</head>
<body>
  <p style="margin: 10px" class="box">Hello</p>
  <p title="style=not-an-attr">World</p>
</body>
</html>`;

  const stripped = stripAuthorCss(html);
  assert.doesNotMatch(stripped, /xml-stylesheet/i);
  assert.doesNotMatch(stripped, /ahem\.css/i);
  assert.doesNotMatch(stripped, /<style/i);
  assert.doesNotMatch(stripped, /margin:\s*10px/i);
  assert.match(stripped, /<link rel="match" href="ref\.html">/);
  assert.match(stripped, /<p class="box">Hello<\/p>/);
  assert.match(stripped, /title="style=not-an-attr"/);
});

test('collectWptResources discovers nested imports, fonts, images, and blocks traversal outside WPT root', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-res-'));
  try {
    mkdirSync(join(root, 'fonts'), { recursive: true });
    mkdirSync(join(root, 'css/css-box/support'), { recursive: true });
    writeFileSync(join(root, 'fonts/Ahem.ttf'), Buffer.from('ahem'));
    writeFileSync(join(root, 'fonts/ahem.css'), "@font-face { font-family: 'Ahem'; src: url('/fonts/Ahem.ttf'); }\n");
    writeFileSync(join(root, 'css/css-box/support/cycle.css'), '@import "nested.css";\nbody { color: black; }\n');
    writeFileSync(
      join(root, 'css/css-box/support/nested.css'),
      '@import "cycle.css";\n.bg { background-image: url("bg.png"); }\n',
    );
    writeFileSync(join(root, 'css/css-box/support/bg.png'), Buffer.from('png'));
    writeFileSync(join(root, 'css/css-box/support/img.png'), Buffer.from('img'));

    const html = `<!doctype html>
    <head>
      <link rel="stylesheet" href="/fonts/ahem.css">
      <link rel="stylesheet" href="support/cycle.css">
      <link rel="stylesheet" href="../../../../etc/passwd">
      <link rel="stylesheet" href="https://example.com/remote.css">
    </head>
    <body>
      <img src="support/img.png">
      <div style="background-image: url('data:image/png;base64,AAA')"></div>
    </body>`;

    const { resources, stylesheetContents } = collectWptResources(root, 'css/css-box/test-001.html', html);
    assert.equal(stylesheetContents.length, 3);

    const summary = resources.map((r) => `${r.kind}:${r.name}:${r.url}`);
    assert.deepEqual(summary, [
      'asset:bg.png:/css/css-box/support/bg.png',
      'font:/fonts/Ahem.ttf:/fonts/Ahem.ttf',
      'image:support/img.png:/css/css-box/support/img.png',
      'stylesheet:/fonts/ahem.css:/fonts/ahem.css',
      'stylesheet:cycle.css:/css/css-box/support/cycle.css',
      'stylesheet:nested.css:/css/css-box/support/nested.css',
      'stylesheet:support/cycle.css:/css/css-box/support/cycle.css',
    ]);
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('nested WPT stylesheets referencing same relative name preserve distinct canonical URLs and single-pass entity decode', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-collision-'));
  try {
    mkdirSync(join(root, 'css/test/support'), { recursive: true });
    writeFileSync(join(root, 'css/test/a.css'), 'p { color: red; }\n');
    writeFileSync(join(root, 'css/test/support/a.css'), 'p { color: green; }\n');
    writeFileSync(join(root, 'css/test/support/b.css'), '@import "a.css";\n');
    writeFileSync(join(root, 'css/test/ok&lt;.png'), Buffer.from('png'));

    const html = `<!doctype html>
    <head>
      <link rel="stylesheet" href="a.css">
      <link rel="stylesheet" href="support/b.css">
    </head>
    <body>
      <!-- <style>ignored</style> -->
      <img src="ok&amp;lt;.png">
    </body>`;

    const { resources } = collectWptResources(root, 'css/test/page.html', html);
    const urls = resources.map((r) => `${r.kind}:${r.name}:${r.url}`);
    assert.deepEqual(urls, [
      'image:ok&lt;.png:/css/test/ok&lt;.png',
      'stylesheet:a.css:/css/test/a.css',
      'stylesheet:a.css:/css/test/support/a.css',
      'stylesheet:support/b.css:/css/test/support/b.css',
    ]);

    const commentHtml = stripWptHarnessLinks('<!<!---><link rel="match" href="ref.html"><p>ok</p>');
    assert.equal(commentHtml, '<!<!---><p>ok</p>');
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('stripAuthorCss handles XHTML self-closing style tags without truncating following markup', () => {
  const xhtmlSelfClosing = '<html xmlns="http://www.w3.org/1999/xhtml"><head><style /></head><body><p>test</p></body></html>';
  assert.equal(
    stripAuthorCss(xhtmlSelfClosing),
    '<html xmlns="http://www.w3.org/1999/xhtml"><head></head><body><p>test</p></body></html>',
  );

  const xhtmlMultiple =
    '<html xmlns="http://www.w3.org/1999/xhtml"><head><style type="text/css"/><style>p { color: red; }</style></head><body><p>ok</p></body></html>';
  assert.equal(
    stripAuthorCss(xhtmlMultiple, { isXhtml: true }),
    '<html xmlns="http://www.w3.org/1999/xhtml"><head></head><body><p>ok</p></body></html>',
  );

  const htmlNonSelfClosing = '<!doctype html><head><style />p { color: red; }</style></head><body><p>keep</p></body>';
  assert.equal(stripAuthorCss(htmlNonSelfClosing, { isXhtml: false }), '<!doctype html><head></head><body><p>keep</p></body>');
});

test('collectWptResources resolves document resources against first <base href> while keeping nested CSS relative to stylesheet', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-base-'));
  try {
    mkdirSync(join(root, 'css/test/support/sub'), { recursive: true });
    writeFileSync(join(root, 'css/test/a.css'), 'p { color: red; }\n');
    writeFileSync(join(root, 'css/test/support/a.css'), '@import "sub/b.css";\n');
    writeFileSync(join(root, 'css/test/support/sub/b.css'), 'p { color: green; }\n');
    writeFileSync(join(root, 'css/test/support/pic.png'), Buffer.from('png'));

    const html = `<!doctype html>
    <head>
      <base target="_blank">
      <base href="support/">
      <base href="ignored/">
      <link rel="stylesheet" href="a.css">
    </head>
    <body>
      <img src="pic.png">
    </body>`;

    const { resources } = collectWptResources(root, 'css/test/page.html', html);
    assert.deepEqual(
      resources.map((r) => `${r.kind}:${r.name}:${r.url}`),
      [
        'image:pic.png:/css/test/support/pic.png',
        'stylesheet:a.css:/css/test/support/a.css',
        'stylesheet:sub/b.css:/css/test/support/sub/b.css',
      ],
    );

    const xhtml = `<html xmlns="http://www.w3.org/1999/xhtml"><head><style /><base href="support/"/><style>@import "a.css";</style></head><body></body></html>`;
    const xhtmlRes = collectWptResources(root, 'css/test/page.xhtml', xhtml);
    assert.deepEqual(
      xhtmlRes.resources.map((r) => `${r.kind}:${r.name}:${r.url}`),
      [
        'stylesheet:a.css:/css/test/support/a.css',
        'stylesheet:sub/b.css:/css/test/support/sub/b.css',
      ],
    );

    const externalBase = `<!doctype html><head><base href="https://example.com/"><link rel="stylesheet" href="a.css"></head>`;
    assert.deepEqual(collectWptResources(root, 'css/test/page.html', externalBase).resources, []);
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('stripAuthorCss, stripWptHarnessLinks, and collectWptResources preserve literal markup inside text-only elements', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-rawtext-'));
  try {
    mkdirSync(join(root, 'css/test'), { recursive: true });
    writeFileSync(join(root, 'css/test/a.css'), 'p { color: red; }\n');

    const html =
      '<textarea style="color:red"><link rel="match" href="ref.html"><style>VISIBLE TEXT</style></textarea>' +
      '<title><style>TITLE TEXT</style></title>' +
      '<xmp><link rel="stylesheet" href="a.css"><style>XMP</style></xmp>';

    assert.equal(stripWptHarnessLinks(html), html);
    assert.equal(
      stripAuthorCss(html),
      '<textarea><link rel="match" href="ref.html"><style>VISIBLE TEXT</style></textarea>' +
        '<title><style>TITLE TEXT</style></title>' +
        '<xmp><link rel="stylesheet" href="a.css"><style>XMP</style></xmp>',
    );
    assert.equal(
      stripAuthorCss('<textarea><style>VISIBLE TEXT</style></textarea>'),
      '<textarea><style>VISIBLE TEXT</style></textarea>',
    );
    assert.deepEqual(collectWptResources(root, 'css/test/page.html', html).resources, []);
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('collectWptResources decodes CSS escapes without HTML-entity-decoding external CSS URLs', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-escapes-'));
  try {
    mkdirSync(join(root, 'css/test/support'), { recursive: true });
    writeFileSync(join(root, 'css/test/support/green.png'), Buffer.from('png'));
    writeFileSync(join(root, 'css/test/support/a.css'), 'div { content: "url(ignored.png)"; }\n');
    writeFileSync(join(root, 'css/test/support/f.ttf'), Buffer.from('ttf'));
    writeFileSync(join(root, 'css/test/support/a&amp;b.png'), Buffer.from('amp'));
    writeFileSync(
      join(root, 'css/test/support/main.css'),
      '@import "a\\2e css";\n' +
        '@font-face { font-family: F; src: url("f\\2e ttf"); }\n' +
        '.amp { background-image: url("a&amp;b.png"); }\n' +
        '.esc1 { background-image: url("green\\2e png"); }\n' +
        '.esc2 { background-image: url(green\\2e png); }\n',
    );

    const html = `<!doctype html>
    <head>
      <link rel="stylesheet" href="support/main.css">
    </head>
    <body>
      <div style="background-image: url('support/green\\2e png')"></div>
    </body>`;

    const { resources } = collectWptResources(root, 'css/test/page.html', html);
    assert.deepEqual(
      resources.map((r) => `${r.kind}:${r.name}:${r.url}`),
      [
        'asset:a&amp;b.png:/css/test/support/a&amp;b.png',
        'asset:green.png:/css/test/support/green.png',
        'asset:support/green.png:/css/test/support/green.png',
        'font:f.ttf:/css/test/support/f.ttf',
        'stylesheet:a.css:/css/test/support/a.css',
        'stylesheet:support/main.css:/css/test/support/main.css',
      ],
    );
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('collectWptResources decodes numeric HTML character references once and flags non-UTF-8 external stylesheets', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-numref-enc-'));
  try {
    mkdirSync(join(root, 'css/test/support'), { recursive: true });
    writeFileSync(join(root, 'css/test/a.css'), 'p { color: red; }\n');
    writeFileSync(join(root, 'css/test/b.css'), 'p { color: blue; }\n');
    writeFileSync(join(root, 'css/test/plain.css'), 'p { color: green; }\n');
    writeFileSync(join(root, 'css/test/pic.png'), Buffer.from('png'));
    writeFileSync(join(root, 'css/test/ok&quot;.png'), Buffer.from('double'));
    writeFileSync(
      join(root, 'css/test/support/win1252.css'),
      Buffer.concat([Buffer.from('@charset "windows-1252"; p::before { content: "', 'latin1'), Buffer.from([0xe9]), Buffer.from('"; }\n', 'latin1')]),
    );
    writeFileSync(join(root, 'css/test/support/hdr.css'), 'p { color: black; }\n');
    writeFileSync(join(root, 'css/test/support/hdr.css.headers'), 'Content-Type: text/css; charset=iso-8859-1\n');

    const numRefHtml = `<!doctype html>
    <head>
      <link rel="stylesheet" href="a&#46;css">
      <link rel="stylesheet" href="b&#x2e;css">
    </head>
    <body>
      <img src="p&#x69;c&#46;png">
      <img src="ok&amp;quot;.png">
    </body>`;

    const numRes = collectWptResources(root, 'css/test/page.html', numRefHtml);
    assert.equal(numRes.unsupportedStylesheetEncoding, false);
    assert.deepEqual(
      numRes.resources.map((r) => `${r.kind}:${r.name}:${r.url}`),
      [
        'image:ok&quot;.png:/css/test/ok&quot;.png',
        'image:pic.png:/css/test/pic.png',
        'stylesheet:a.css:/css/test/a.css',
        'stylesheet:b.css:/css/test/b.css',
      ],
    );

    const enc1 = collectWptResources(root, 'css/test/p1.html', '<link rel="stylesheet" href="support/win1252.css">');
    assert.equal(enc1.unsupportedStylesheetEncoding, true);

    const enc2 = collectWptResources(root, 'css/test/p2.html', '<link rel="stylesheet" href="support/hdr.css">');
    assert.equal(enc2.unsupportedStylesheetEncoding, true);

    const enc3 = collectWptResources(
      root,
      'css/test/p3.html',
      '<link rel="stylesheet" charset="windows-1252" href="plain.css">',
    );
    assert.equal(enc3.unsupportedStylesheetEncoding, true);
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('collectWptResources collects string-valued image-set/image candidates, image inputs, SVG image hrefs, and background attrs', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-imageset-'));
  try {
    mkdirSync(join(root, 'css/test/support'), { recursive: true });
    for (const file of ['green.png', 'green2.png', 'webkit.png', 'fallback.png', 'btn.png', 'svg-img.png', 'bg.png']) {
      writeFileSync(join(root, 'css/test/support', file), Buffer.from('png'));
    }

    const html = `<!doctype html>
    <head>
      <style>
        .a { background-image: image-set("support/green.png" 1x, "support/green2\\2e png" 2x type("image/png")); }
        .b { background-image: -webkit-image-set("support/webkit.png" 1x); }
        .c { background-image: image("support/fallback.png", red); }
      </style>
    </head>
    <body background="support/bg.png">
      <input type="image" src="support/btn.png">
      <input type="text" src="support/btn.png">
      <svg><image href="support/svg-img.png"/></svg>
    </body>`;

    const { resources } = collectWptResources(root, 'css/test/page.html', html);
    assert.deepEqual(
      resources.map((r) => `${r.kind}:${r.name}:${r.url}`),
      [
        'asset:support/bg.png:/css/test/support/bg.png',
        'asset:support/fallback.png:/css/test/support/fallback.png',
        'asset:support/green.png:/css/test/support/green.png',
        'asset:support/green2.png:/css/test/support/green2.png',
        'asset:support/svg-img.png:/css/test/support/svg-img.png',
        'asset:support/webkit.png:/css/test/support/webkit.png',
        'image:support/btn.png:/css/test/support/btn.png',
      ],
    );
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('markup scanners preserve offsets across U+0130 and reject stylesheets/resources with non-benign .headers', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-i-headers-'));
  try {
    mkdirSync(join(root, 'css/test/support'), { recursive: true });
    writeFileSync(join(root, 'css/test/support/a.css'), 'p { color: red; }\n');
    writeFileSync(join(root, 'css/test/support/plain.css'), 'p { color: red; }\n');
    writeFileSync(
      join(root, 'css/test/support/plain.css.headers'),
      'Content-Type: text/plain\nX-Content-Type-Options: nosniff\n',
    );
    writeFileSync(join(root, 'css/test/support/nosniff.css'), 'p { color: blue; }\n');
    writeFileSync(
      join(root, 'css/test/support/nosniff.css.headers'),
      'Content-Type: text/css\nX-Content-Type-Options: nosniff\n',
    );
    writeFileSync(join(root, 'css/test/support/cached.css'), 'p { color: green; }\n');
    writeFileSync(join(root, 'css/test/support/cached.css.headers'), 'Cache-Control: max-age=3600\n');

    assert.equal(stripAuthorCss('<title>İ</title><style>p{color:red}</style><p>test</p>'), '<title>İ</title><p>test</p>');
    assert.equal(stripAuthorCss('<style>/* İ */ p{color:red}</style><p>keep</p>'), '<p>keep</p>');
    assert.equal(stripWptHarnessLinks('<title>İ</title><link rel="match" href="ref.html"><p>ok</p>'), '<title>İ</title><p>ok</p>');

    const u0130Res = collectWptResources(
      root,
      'css/test/u0130.html',
      '<title>İ</title><style>@import "support/a.css";</style>',
    );
    assert.deepEqual(
      u0130Res.resources.map((r) => `${r.kind}:${r.name}:${r.url}`),
      ['stylesheet:support/a.css:/css/test/support/a.css'],
    );

    assert.equal(
      collectWptResources(root, 'css/test/p1.html', '<link rel="stylesheet" href="support/plain.css">').unsupportedStylesheetEncoding,
      true,
    );
    assert.equal(
      collectWptResources(root, 'css/test/p2.html', '<link rel="stylesheet" href="support/nosniff.css">').unsupportedStylesheetEncoding,
      true,
    );
    assert.equal(
      collectWptResources(root, 'css/test/p3.html', '<link rel="stylesheet" href="support/cached.css">').unsupportedStylesheetEncoding,
      false,
    );
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('collectWptResources handles quoted angle brackets in tags and comment-like strings inside style blocks', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-angles-comment-'));
  try {
    mkdirSync(join(root, 'css/test'), { recursive: true });
    writeFileSync(join(root, 'css/test/a.css'), 'p { color: red; }\n');
    writeFileSync(join(root, 'css/test/pic.png'), Buffer.from('png'));
    writeFileSync(join(root, 'css/test/green.png'), Buffer.from('green'));

    const html = `<!doctype html>
    <head>
      <link rel="stylesheet" title="a > b" href="a.css">
      <style>p::before { content: "<!--"; } p { background-image: url(green.png); }</style>
    </head>
    <body>
      <img title="1 < 2 > 0" src="pic.png">
      <div title="x > y" style="background-image: url(pic.png)"></div>
    </body>`;

    const { resources } = collectWptResources(root, 'css/test/page.html', html);
    assert.deepEqual(
      resources.map((r) => `${r.kind}:${r.name}:${r.url}`),
      [
        'asset:green.png:/css/test/green.png',
        'asset:pic.png:/css/test/pic.png',
        'image:pic.png:/css/test/pic.png',
        'stylesheet:a.css:/css/test/a.css',
      ],
    );
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('collectWptResources preserves CSS rules between quoted comment delimiters and @font-face braces in strings', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-css-strings-'));
  try {
    mkdirSync(join(root, 'css/test'), { recursive: true });
    writeFileSync(join(root, 'css/test/green.png'), Buffer.from('png'));
    writeFileSync(join(root, 'css/test/a}b.ttf'), Buffer.from('ttf'));

    const html = `<!doctype html>
    <head>
      <style>
        p::before { content: "/*"; }
        p { background-image: url(green.png); }
        p::after { content: "*/"; }
        span::before { content: "@font-face { src: url(fake.ttf); }"; }
        @font-face { font-family: "F}X"; src: url("a}b.ttf"); }
      </style>
    </head>`;

    const { resources } = collectWptResources(root, 'css/test/page.html', html);
    assert.deepEqual(
      resources.map((r) => `${r.kind}:${r.name}:${r.url}`),
      [
        'asset:green.png:/css/test/green.png',
        'font:a}b.ttf:/css/test/a%7Db.ttf',
      ],
    );
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('collectWptResources decodes XHTML style character references (outside CDATA) and escaped CSS function/at-keyword names', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-xml-cssident-'));
  try {
    mkdirSync(join(root, 'css/test'), { recursive: true });
    writeFileSync(join(root, 'css/test/a&b.png'), Buffer.from('ab'));
    writeFileSync(join(root, 'css/test/c&amp;d.png'), Buffer.from('cd'));
    writeFileSync(join(root, 'css/test/green.png'), Buffer.from('green'));
    writeFileSync(join(root, 'css/test/imgset.png'), Buffer.from('imgset'));
    writeFileSync(join(root, 'css/test/sub.css'), 'div { color: black; }\n');
    writeFileSync(join(root, 'css/test/f.ttf'), Buffer.from('ttf'));

    const xhtml = `<html xmlns="http://www.w3.org/1999/xhtml"><head>
      <style>p { background: url("a&amp;b.png"); }</style>
      <style><![CDATA[ q { background: url("c&amp;d.png"); } /* </style> */ ]]></style>
    </head></html>`;
    assert.deepEqual(
      collectWptResources(root, 'css/test/page.xhtml', xhtml).resources.map((r) => `${r.kind}:${r.name}:${r.url}`),
      [
        'asset:a&b.png:/css/test/a&b.png',
        'asset:c&amp;d.png:/css/test/c&amp;d.png',
      ],
    );
    assert.equal(stripAuthorCss(xhtml), '<html xmlns="http://www.w3.org/1999/xhtml"><head>\n      \n      \n    </head></html>');

    const htmlRaw = `<!doctype html><style>q { background: url("c&amp;d.png"); }</style>`;
    assert.deepEqual(
      collectWptResources(root, 'css/test/page.html', htmlRaw).resources.map((r) => `${r.kind}:${r.name}:${r.url}`),
      ['asset:c&amp;d.png:/css/test/c&amp;d.png'],
    );

    const escapedCss = `<!doctype html><head><style>
      @\\69mport u\\72l("sub\\2e css");
      @\\66ont-face { font-family: F; src: u\\72l("f.ttf"); }
      .a { background: u\\72l(green.png); }
      .b { background: u\\72 l(green.png); }
      .c { background: \\69mage-set("imgset.png" 1x type("image/png")); }
      .d { background: my-url(nonexistent.png); }
    </style></head>`;
    assert.deepEqual(
      collectWptResources(root, 'css/test/esc.html', escapedCss).resources.map((r) => `${r.kind}:${r.name}:${r.url}`),
      [
        'asset:green.png:/css/test/green.png',
        'asset:imgset.png:/css/test/imgset.png',
        'font:f.ttf:/css/test/f.ttf',
        'stylesheet:sub.css:/css/test/sub.css',
      ],
    );
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('collectWptResources flags server-generated handlers, pipes, and .sub/.asis dependencies without including them', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-srvgen-'));
  try {
    mkdirSync(join(root, 'css/test/support'), { recursive: true });
    writeFileSync(join(root, 'css/test/support/image.py'), 'def main(request, response): return 200, [], b"png"');
    writeFileSync(join(root, 'css/test/green.png'), Buffer.from('png'));
    writeFileSync(join(root, 'css/test/support/a.sub.css'), 'p { color: red; }\n');
    writeFileSync(join(root, 'css/test/support/raw.asis'), 'HTTP/1.1 200 OK\n\n');

    const py = collectWptResources(root, 'css/test/p1.html', '<img src="support/image.py">');
    assert.equal(py.hasServerGeneratedResource, true);
    assert.deepEqual(py.resources, []);

    const pipe = collectWptResources(root, 'css/test/p2.html', '<div style="background: url(\'green.png?pipe=slice(1,200)\')"></div>');
    assert.equal(pipe.hasServerGeneratedResource, true);
    assert.deepEqual(pipe.resources, []);

    const sub = collectWptResources(root, 'css/test/p3.html', '<link rel="stylesheet" href="support/a.sub.css">');
    assert.equal(sub.hasServerGeneratedResource, true);
    assert.deepEqual(sub.resources, []);

    const asis = collectWptResources(root, 'css/test/p4.html', '<img src="support/raw.asis">');
    assert.equal(asis.hasServerGeneratedResource, true);
    assert.deepEqual(asis.resources, []);

    const plain = collectWptResources(root, 'css/test/p5.html', '<img src="green.png">');
    assert.equal(plain.hasServerGeneratedResource, false);
    assert.equal(plain.resources.length, 1);
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('collectWptResources scans unclosed HTML style blocks through EOF but ignores unclosed XHTML style blocks', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-unclosed-style-'));
  try {
    mkdirSync(join(root, 'css/test'), { recursive: true });
    writeFileSync(join(root, 'css/test/green.png'), Buffer.from('png'));

    const unclosedHtml = '<p>test</p><style>p { background: url(green.png); }';
    assert.deepEqual(
      collectWptResources(root, 'css/test/unclosed.html', unclosedHtml).resources.map((r) => `${r.kind}:${r.name}`),
      ['asset:green.png'],
    );

    const quotedAttrBeforeStyle = '<div title="<style>"><style>p { background: url(green.png); }</style></div>';
    assert.deepEqual(
      collectWptResources(root, 'css/test/quoted.html', quotedAttrBeforeStyle).resources.map((r) => `${r.kind}:${r.name}`),
      ['asset:green.png'],
    );

    const unclosedXhtml = '<html xmlns="http://www.w3.org/1999/xhtml"><style>p { background: url(green.png); }</html>';
    assert.deepEqual(collectWptResources(root, 'css/test/unclosed.xhtml', unclosedXhtml).resources, []);
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('collectWptResources, stripAuthorCss, and stripWptHarnessLinks decode attribute character references in rel and type', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-rel-entities-'));
  try {
    mkdirSync(join(root, 'css/test'), { recursive: true });
    writeFileSync(join(root, 'css/test/a.css'), 'p { color: green; }\n');
    writeFileSync(join(root, 'css/test/b.css'), 'div { color: blue; }\n');
    writeFileSync(join(root, 'css/test/green.png'), Buffer.from('png'));

    const html = [
      '<link rel="m&#97;tch" href="ref.html">',
      '<link rel="style&#115;heet" href="a.css">',
      '<link rel="alternate&Tab;style&#x73;heet" href="b.css">',
      '<input type="im&#97;ge" src="green.png">',
      '<p>ok</p>',
    ].join('');

    assert.deepEqual(
      collectWptResources(root, 'css/test/rel.html', html).resources.map((r) => `${r.kind}:${r.name}`),
      ['image:green.png', 'stylesheet:a.css', 'stylesheet:b.css'],
    );
    assert.equal(
      stripAuthorCss(stripWptHarnessLinks(html)),
      '<input type="im&#97;ge" src="green.png"><p>ok</p>',
    );
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('extractSrcsetUrls preserves commas inside URLs/parens and stripAuthorCss strips unclosed HTML style/> to EOF', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-srcset-style-'));
  try {
    mkdirSync(join(root, 'css/test/support'), { recursive: true });
    writeFileSync(join(root, 'css/test/support/a,b.png'), Buffer.from('png1'));
    writeFileSync(join(root, 'css/test/support/c,d.png'), Buffer.from('png2'));

    assert.deepEqual(
      collectWptResources(root, 'css/test/s1.html', '<img srcset="support/a,b.png 1x, support/c,d.png 2x">').resources.map(
        (r) => `${r.kind}:${r.name}`,
      ),
      ['image:support/a,b.png', 'image:support/c,d.png'],
    );
    assert.deepEqual(
      collectWptResources(
        root,
        'css/test/s2.html',
        '<source srcset="support/a,b.png, support/c,d.png (1,2) 2x">',
      ).resources.map((r) => `${r.kind}:${r.name}`),
      ['image:support/a,b.png', 'image:support/c,d.png'],
    );

    assert.equal(stripAuthorCss('<p>test</p><style/>p { color:red }'), '<p>test</p>');
    assert.equal(
      stripAuthorCss('<html xmlns="http://www.w3.org/1999/xhtml"><head><style/></head><body><p>test</p></body></html>'),
      '<html xmlns="http://www.w3.org/1999/xhtml"><head></head><body><p>test</p></body></html>',
    );
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('collectWptResources and stripWptHarnessLinks honor HTML content type even when XHTML xmlns is present', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-html-xmlns-'));
  try {
    mkdirSync(join(root, 'css/test'), { recursive: true });
    writeFileSync(join(root, 'css/test/green.png'), Buffer.from('png'));

    const doc = '<html xmlns="http://www.w3.org/1999/xhtml"><p>test</p><style/>p { background: url(green.png) }';
    assert.deepEqual(
      collectWptResources(root, 'css/test/ns.html', doc).resources.map((r) => `${r.kind}:${r.name}`),
      ['asset:green.png'],
    );
    assert.deepEqual(collectWptResources(root, 'css/test/ns.xhtml', doc).resources, []);

    assert.equal(
      stripWptHarnessLinks('<html xmlns="http://www.w3.org/1999/xhtml"><style/><link rel="match" href="ref.html">', {
        isXhtml: false,
      }),
      '<html xmlns="http://www.w3.org/1999/xhtml"><style/><link rel="match" href="ref.html">',
    );
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});
