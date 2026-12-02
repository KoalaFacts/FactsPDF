import assert from 'node:assert/strict';
import { test } from 'node:test';
import { expandCssProperties, MAX_COMBINATIONS_PER_PROPERTY, MAX_VALUES_PER_ALTERNATIVE } from './expand.ts';

test('every @webref/css property either expands cleanly or is recorded in notGenerated', async () => {
  const first = await expandCssProperties();
  const second = await expandCssProperties();

  assert.equal(first.properties.length + first.notGenerated.filter((item) => !item.reason.startsWith('partially')).length, first.spec.properties.length);
  assert.deepEqual(
    first.properties.map((p) => [p.name, p.alternatives]),
    second.properties.map((p) => [p.name, p.alternatives]),
  );
  assert.deepEqual(first.notGenerated, second.notGenerated);

  const byName = new Map(first.properties.map((p) => [p.name, p]));
  assert.ok(first.notGenerated.some((item) => item.name === '-webkit-box-align'));

  const gap = byName.get('gap');
  assert.ok(gap, 'gap property must expand');
  assert.ok(gap.supportsMath);
  const gapGeneric = gap.alternatives.find((a) => a.generic);
  assert.ok(gapGeneric);
  assert.ok(gapGeneric.values.includes('inherit'));
  assert.ok(gapGeneric.values.some((v) => v.startsWith('var(--compat-v')));
  assert.ok(gapGeneric.values.some((v) => v.startsWith('calc(')));

  const color = byName.get('color');
  assert.ok(color);
  assert.ok(color.alternatives.some((a) => a.values.includes('#c02040')));

  const flexGrow = byName.get('flex-grow');
  assert.ok(flexGrow);
  const growGeneric = flexGrow.alternatives.find((a) => a.generic);
  assert.ok(growGeneric?.values.includes('calc(1 + 2)'));
  assert.ok(!growGeneric?.values.some((v) => v.includes('px')));

  const opacity = byName.get('opacity');
  assert.ok(opacity);
  const opacityGeneric = opacity.alternatives.find((a) => a.generic);
  for (const expr of ['calc(0.2 + 0.3)', 'min(0.4, 0.8)', 'max(0.2, 0.5)', 'clamp(0.2, 0.5, 0.8)']) {
    assert.ok(opacityGeneric?.values.includes(expr), `opacity should use bounded fractional math ${expr}`);
  }
  assert.ok(!opacityGeneric?.values.includes('calc(1 + 2)'));

  for (const timeProp of ['animation-delay', 'transition-duration']) {
    const prop = byName.get(timeProp);
    assert.ok(prop, `${timeProp} must expand`);
    const gen = prop.alternatives.find((a) => a.generic);
    assert.ok(
      gen?.values.some((v) => /^calc\(\d+(?:s|ms) \+ \d+(?:s|ms)\)$/.test(v)),
      `${timeProp} should preserve time units in math`,
    );
    assert.ok(!gen?.values.includes('calc(1 + 1)'), `${timeProp} must not drop time units`);
  }

  const border = byName.get('border');
  assert.ok(border);
  const borderValues = border.alternatives.flatMap((a) => a.values);
  assert.ok(borderValues.includes('solid'));
  assert.ok(borderValues.includes('dashed'));
  assert.ok(borderValues.includes('2px'));

  const boxShadow = byName.get('box-shadow');
  assert.ok(boxShadow);
  const shadowMulti = boxShadow.alternatives.find((a) => !a.generic && a.values.some((v) => v.includes('px')));
  assert.ok(shadowMulti);
  const shadowGeneric = boxShadow.alternatives.find((a) => a.generic);
  assert.ok(shadowGeneric?.values.some((v) => v.startsWith('calc(8px + 4px) ') && v !== 'calc(8px + 4px)'));
  assert.ok(!shadowGeneric?.values.includes('calc(8px + 4px)'));

  for (const prop of first.properties) {
    assert.ok(prop.alternatives.length >= 1, `${prop.name} has no alternatives`);
    for (const alt of prop.alternatives) {
      assert.ok(alt.values.length <= MAX_VALUES_PER_ALTERNATIVE, `${prop.name}/${alt.id} exceeded cap`);
      assert.ok(alt.values.includes(alt.representative));
    }
  }
  assert.equal(MAX_COMBINATIONS_PER_PROPERTY, 4);
});
