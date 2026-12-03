import assert from 'node:assert/strict';
import { test } from 'node:test';
import { extractHelpLinks, featuresFromHelpLinks, specOfRelPath } from './features.ts';

test('extractHelpLinks parses attribute order, quotes, and ignores HTML comments', () => {
  const html = `<!doctype html>
  <head>
    <!-- <link rel="help" href="https://drafts.csswg.org/css-flexbox/#commented-out"> -->
    <link href="https://drafts.csswg.org/css-flexbox/#propdef-flex-direction" rel="help">
    <LINK rel='author help' HREF='https://drafts.csswg.org/css-align/#propdef-row-gap'>
    <link rel="match" href="ref.html">
  </head>`;
  assert.deepEqual(extractHelpLinks(html), [
    'https://drafts.csswg.org/css-flexbox/#propdef-flex-direction',
    'https://drafts.csswg.org/css-align/#propdef-row-gap',
  ]);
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
