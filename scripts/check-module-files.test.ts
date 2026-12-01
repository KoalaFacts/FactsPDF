import assert from 'node:assert/strict';
import { test } from 'node:test';
import { forbiddenModuleFiles } from './check-module-files.ts';

test('only .mjs and .mts files are reported', () => {
  assert.deepEqual(
    forbiddenModuleFiles(['a.mjs', 'b/c.mts', 'b/D.MJS', 'a.ts', 'a.js', 'a.d.ts', 'mjs', 'a.mjs.md']),
    ['a.mjs', 'b/c.mts', 'b/D.MJS'],
  );
});
