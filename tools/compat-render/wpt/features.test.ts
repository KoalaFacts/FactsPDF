import assert from 'node:assert/strict';
import { test } from 'node:test';
import { extractHelpLinks, extractTagAttributes, featuresFromHelpLinks, specOfRelPath, stripHtmlComments, xhtmlAsHtml } from './features.ts';

test('extractHelpLinks and stripHtmlComments handle comments inside style/attributes and quoted angle brackets', () => {
  const html = `<!doctype html>
  <head>
    <style>p::before { content: "<!--"; }</style>
    <!-- <link rel="help" href="https://drafts.csswg.org/css-flexbox/#commented-out"> -->
    <link href="https://drafts.csswg.org/css-flexbox/#propdef-flex-direction" rel="help">
    <LINK title="a > b" rel='author help' HREF='https://drafts.csswg.org/css-align/#propdef-row-gap'>
    <link rel="match" href="ref.html">
  </head>
  <body><p title="<!--">ok</p></body>`;
  assert.deepEqual(extractHelpLinks(html), [
    'https://drafts.csswg.org/css-flexbox/#propdef-flex-direction',
    'https://drafts.csswg.org/css-align/#propdef-row-gap',
  ]);
  assert.equal(
    stripHtmlComments('<style>p::before { content: "<!--"; }</style><!-- real --><p title="<!--">ok</p>'),
    '<style>p::before { content: "<!--"; }</style><p title="<!--">ok</p>',
  );
});

test('featuresFromHelpLinks maps propdef, valdef, at-ruledef, funcdef, selectordef, and HTML anchors to canonical IDs', () => {
  const features = featuresFromHelpLinks([
    'https://drafts.csswg.org/css-align/#propdef-row-gap',
    'https://drafts.csswg.org/css-align/#valdef-align-content-space-between',
    'https://drafts.csswg.org/css-page-3/#at-ruledef-page',
    'https://drafts.csswg.org/css-page-3/#descdef-page-size',
    'https://drafts.csswg.org/css-values-4/#funcdef-calc',
    'https://drafts.csswg.org/css-transforms-1/#funcdef-transform-rotate',
    'https://drafts.csswg.org/selectors-4/#selectordef-has',
    'https://drafts.csswg.org/css-pseudo-4/#selectordef-before',
    'https://html.spec.whatwg.org/multipage/#the-details-element',
    'https://html.spec.whatwg.org/multipage/#attr-input-checked',
    'https://html.spec.whatwg.org/multipage/#attr-form-accept-charset',
    'https://html.spec.whatwg.org/multipage/#attr-meta-http-equiv',
    'https://drafts.csswg.org/css-flexbox/#flex-direction-property',
  ]);

  assert.deepEqual(features, [
    'atrule.@page',
    'attr.accept-charset',
    'attr.checked',
    'attr.http-equiv',
    'css.align-content',
    'css.row-gap',
    'function.calc()',
    'function.rotate()',
    'html.details',
    'selector.::before',
    'selector.:has()',
  ]);
});

test('specOfRelPath returns the first two path segments', () => {
  assert.equal(specOfRelPath('css/CSS2/normal-flow/block-001.xht'), 'css/CSS2');
  assert.equal(specOfRelPath('css/css-flexbox/flex-001.html'), 'css/css-flexbox');
  assert.equal(specOfRelPath('html/rendering/widgets/button.html'), 'html/rendering');
});

test('extractTagAttributes and extractHelpLinks decode character references once and keep first duplicate', () => {
  const attrs = extractTagAttributes('rel="style&#115;heet" rel="icon" href="a&#38;b&amp;#x67;.css" data-x="&Tab;ok&tab;"');
  assert.equal(attrs.rel, 'stylesheet');
  assert.equal(attrs.href, 'a&b&#x67;.css');
  assert.equal(attrs['data-x'], '\tok&tab;');
  assert.equal(attrs.constructor, undefined);

  assert.deepEqual(
    extractHelpLinks('<link rel="h&#101;lp" href="https://drafts.csswg.org/css-align/#propdef-row-gap&amp;v=1">'),
    ['https://drafts.csswg.org/css-align/#propdef-row-gap&v=1'],
  );
});

test('xhtmlAsHtml removes CDATA markers from style and script elements only', () => {
  assert.equal(
    xhtmlAsHtml('<style type="text/css"><![CDATA[\n#a { color: red; }\n]]></style><p><![CDATA[kept]]></p>'),
    '<style type="text/css">\n#a { color: red; }\n</style><p><![CDATA[kept]]></p>',
  );
  assert.equal(xhtmlAsHtml('<style>/*<![CDATA[*/ p { margin: 0 } /*]]>*/</style>'), '<style>/**/ p { margin: 0 } /**/</style>');
  assert.equal(xhtmlAsHtml('<SCRIPT><![CDATA[ var a = 1; ]]></SCRIPT>'), '<SCRIPT> var a = 1; </SCRIPT>');
  assert.equal(xhtmlAsHtml('<p>no markers</p>'), '<p>no markers</p>');
});
