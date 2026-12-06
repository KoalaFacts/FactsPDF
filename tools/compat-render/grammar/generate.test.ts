import assert from 'node:assert/strict';
import { existsSync } from 'node:fs';
import { isAbsolute } from 'node:path';
import { test } from 'node:test';
import { generateGrammarSuite } from './generate.ts';

test('grammar suite is deterministic, unique, resource-verified, and within Step 2 budget', async () => {
  const first = await generateGrammarSuite();
  const second = await generateGrammarSuite();

  console.log('Grammar manifest counts:', first.manifest.counts);
  assert.equal(first.cases.length, second.cases.length);
  assert.equal(first.manifest.generatorHash, second.manifest.generatorHash);
  assert.deepEqual(first.manifest.notGenerated, second.manifest.notGenerated);

  const seen = new Set<string>();
  for (let i = 0; i < first.cases.length; i++) {
    const a = first.cases[i];
    const b = second.cases[i];
    assert.equal(a.name, b.name);
    assert.equal(a.hash, b.hash);
    assert.equal(seen.has(a.name), false, `duplicate ${a.name}`);
    seen.add(a.name);
    assert.ok(a.control !== undefined && a.control.length > 0, `${a.name} missing control`);
    assert.notEqual(a.html, a.control, `${a.name} html identical to control`);
    for (const r of a.resources) {
      assert.equal(isAbsolute(r.path), true);
      assert.equal(existsSync(r.path), true, `missing resource ${r.path} for ${a.name}`);
    }
  }

  assert.ok(first.manifest.counts.byArea.css > 30_000);
  assert.ok(first.manifest.counts.byArea.atrule >= 25);
  assert.ok(first.manifest.notGenerated.some((item) => item.kind === 'atrule' && item.name === '@color-profile'));
  assert.ok(first.manifest.counts.byArea.selector >= 45);
  assert.ok(first.manifest.counts.byArea.function > 50);
  assert.equal(first.manifest.counts.byArea.html, 139);
  assert.ok(first.manifest.notGenerated.some((item) => item.kind === 'element' && item.name === 'html'));
  assert.ok(first.manifest.counts.byArea.attr >= 180);
  assert.equal(first.manifest.counts.byArea.script, 19);
  const checkedCase = first.cases.find((c) => c.name === 'attr.checked/input');
  assert.ok(checkedCase?.html.includes('type="checkbox"'));
  assert.ok(checkedCase?.control?.includes('type="checkbox"'));
  const selectedCase = first.cases.find((c) => c.name === 'attr.selected/option');
  assert.ok(selectedCase?.html.includes('<select><option value="first">First</option><option value="second" selected>'));
  assert.ok(selectedCase?.control?.includes('<select><option value="first">First</option><option value="second">'));
  assert.ok(first.cases.find((c) => c.name === 'function.cos/basic')?.html.includes('cos(60deg)'));
  assert.ok(first.cases.find((c) => c.name === 'function.exp/basic')?.html.includes('exp(-1)'));
  assert.ok(first.cases.find((c) => c.name === 'function.sign/basic')?.html.includes('sign(0)'));
  assert.ok(first.manifest.notGenerated.some((item) => item.kind === 'function' && item.name === 'cubic-bezier()'));
  assert.ok(first.manifest.notGenerated.some((item) => item.kind === 'function' && item.name === 'steps()'));
  assert.ok(first.manifest.notGenerated.some((item) => item.kind === 'atrule' && item.name === '@starting-style'));
  assert.ok(first.manifest.notGenerated.some((item) => item.kind === 'selector' && item.name === '::part()'));
  assert.ok(first.manifest.notGenerated.some((item) => item.kind === 'selector' && item.name === '::highlight()'));
  assert.ok(first.manifest.notGenerated.some((item) => item.kind === 'selector' && item.name === ':state()'));
  assert.ok(first.manifest.notGenerated.some((item) => item.kind === 'selector' && item.name === '::selection'));
  assert.ok(first.manifest.notGenerated.some((item) => item.kind === 'selector' && item.name === ':hover'));
  assert.ok(first.manifest.notGenerated.some((item) => item.kind === 'selector' && item.name === ':focus'));
  assert.ok(first.manifest.notGenerated.some((item) => item.kind === 'selector' && item.name === ':visited'));
  assert.ok(first.cases.find((c) => c.name === 'function.scalez/basic')?.html.includes('scaleZ(2)'));
  assert.ok(first.cases.find((c) => c.name === 'function.translatez/basic')?.html.includes('translateZ(40px)'));
  assert.ok(first.cases.some((c) => c.feature === 'css.font-family' && c.html.includes('"DejaVu Sans"')));
  assert.ok(first.cases.some((c) => c.feature === 'css.font-family' && c.html.includes('sans-serif')));
  assert.ok(first.cases.some((c) => c.feature === 'css.font-family' && c.html.includes('monospace')));
  const langCase = first.cases.find((c) => c.name === 'attr.lang/global');
  assert.ok(langCase?.html.includes('text-transform:uppercase') && langCase.html.includes('istanbul'));
  assert.ok(first.cases.some((c) => c.name === 'function.filter/basic'));
  assert.ok(first.cases.some((c) => c.name === 'function.palette-mix/basic'));
  assert.ok(first.cases.some((c) => c.name === 'function.shape/basic'));
  assert.ok(first.cases.some((c) => c.feature === 'css.align-items' && c.context === 'flex-container' && c.alternative !== 'generic'));
  assert.ok(first.cases.some((c) => c.feature === 'css.grid-column' && c.context === 'grid-item' && c.alternative !== 'generic'));
  assert.ok(first.cases.some((c) => c.feature === 'css.grid-row' && c.context === 'grid-item' && c.alternative !== 'generic'));
  assert.ok(first.cases.some((c) => c.feature === 'css.vertical-align' && c.context === 'inline' && c.alternative !== 'generic'));
  const owCase = first.cases.find((c) => c.feature === 'css.outline-width' && c.context === 'block');
  assert.ok(owCase?.html.includes('outline-style:solid;'));
  const toCase = first.cases.find((c) => c.feature === 'css.transform-origin' && c.context === 'block');
  assert.ok(toCase?.html.includes('transform:rotate(15deg);'));
  assert.ok(first.cases.length <= 38_500, `Expected <= 38,500 cases so Step 2+WPT fits 60,000; got ${first.cases.length}`);
});
