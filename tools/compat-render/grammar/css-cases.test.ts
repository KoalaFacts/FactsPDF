import assert from 'node:assert/strict';
import { existsSync } from 'node:fs';
import { test } from 'node:test';
import { SAMPLE_PNG_PATH } from './contexts.ts';
import { generateCssPropertyCases } from './css-cases.ts';

test('sample image asset exists and CSS property cases are deterministic with controls', async () => {
  assert.equal(existsSync(SAMPLE_PNG_PATH), true);
  const res = await generateCssPropertyCases();
  console.log('CSS cases stats:', res.stats);

  assert.equal(res.cases.length, res.stats.total);
  const gapContexts = new Set(res.cases.filter((c) => c.feature === 'css.gap').map((c) => c.context));
  assert.ok(gapContexts.has('flex-container'));
  assert.ok(gapContexts.has('grid-container'));
  assert.ok(gapContexts.has('multicol'));
  for (const propName of ['top', 'left', 'z-index']) {
    const homeCase = res.cases.find((c) => c.feature === `css.${propName}` && c.name.includes('/positioned__'));
    assert.ok(homeCase, `${propName} must use positioned as home context`);
    assert.equal(homeCase.context, 'positioned');
    assert.ok(homeCase.html.includes('position:relative'));
    assert.ok(homeCase.control?.includes('position:relative'));
  }
  const contentCase = res.cases.find((c) => c.feature === 'css.content' && c.name.includes('/pseudo__'));
  assert.ok(contentCase, 'content must use pseudo as home context');
  assert.equal(contentCase.context, 'pseudo');
  assert.ok(contentCase.html.includes('.target::before{'));
  const names = new Set<string>();
  for (const c of res.cases) {
    assert.equal(names.has(c.name), false, `duplicate case ${c.name}`);
    names.add(c.name);
    assert.ok(c.control !== undefined && c.control.length > 0);
    assert.notEqual(c.html, c.control, `control identical to test for ${c.name}`);
  }
});
