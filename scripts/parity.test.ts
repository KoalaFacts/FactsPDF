import assert from 'node:assert/strict';
import { test } from 'node:test';
import { classifyDifference, classifyDifferences, compareRuns, type Difference, exitCodeOf, failures, optionSets, parseArguments, type RunResult, shownText, trailerKinds, workParent } from './parity.ts';

const pdf = (text: string) => Buffer.from(text, 'latin1');
const ok = (bytes: string): RunResult => ({ exitCode: 0, stderr: '', pdf: pdf(bytes) });

test('identical runs compare equal', () => {
  assert.equal(compareRuns(ok('%PDF-1.7 a'), ok('%PDF-1.7 a')), null);
  const rejected: RunResult = { exitCode: 3, stderr: 'FPDF1102 x\n', pdf: null };
  assert.equal(compareRuns(rejected, { ...rejected }), null);
});

test('reports a changed exit code first', () => {
  assert.equal(compareRuns(ok('a'), { exitCode: 3, stderr: 'e', pdf: null }), 'exit code 0 -> 3');
});

test('reports changed diagnostics', () => {
  const reason = compareRuns({ exitCode: 3, stderr: 'FPDF1102\n', pdf: null }, { exitCode: 3, stderr: 'FPDF1103\n', pdf: null });
  assert.match(reason ?? '', /^stderr differs/);
});

test('reports the first differing byte and both lengths', () => {
  assert.equal(compareRuns(ok('%PDF-1.7 abc'), ok('%PDF-1.7 abd')), 'PDF bytes differ at offset 11 (12 -> 12 bytes)');
  assert.equal(compareRuns(ok('%PDF'), ok('%PDF-1.7')), 'PDF bytes differ at offset 4 (4 -> 8 bytes)');
});

test('reports a PDF written by only one side', () => {
  assert.equal(compareRuns({ exitCode: 0, stderr: '', pdf: null }, ok('a')), 'only head wrote a PDF');
  assert.equal(compareRuns(ok('a'), { exitCode: 0, stderr: '', pdf: null }), 'only base wrote a PDF');
});

test('parses options and keeps defaults', () => {
  const options = parseArguments(['--base', 'abc123', '--jobs', '2']);
  assert.equal(options.base, 'abc123');
  assert.equal(options.jobs, 2);
  assert.equal(options.python, 'python3');
});

test('rejects unknown, valueless and invalid options', () => {
  assert.throws(() => parseArguments(['--nope', 'x']), /unknown option --nope/);
  assert.throws(() => parseArguments(['--base']), /expected --option value/);
  assert.throws(() => parseArguments(['--base', '--work']), /expected --option value/);
  assert.throws(() => parseArguments(['--jobs', '0']), /positive integer/);
  assert.throws(() => parseArguments(['main']), /expected --option value/);
});

test('uses the three documented option sets', () => {
  const sets = optionSets('/repo', '/fonts/DejaVuSans.ttf', '/img');
  assert.deepEqual(sets.map((set) => set.name), ['defaults', 'subset-letter', 'furniture-a5']);
  assert.deepEqual(sets[0].args, []);
  const letter = sets[1].args.join(' ');
  for (const part of ['--subset-fonts', '--page-numbers', '--header-text H', '--title T', '--page-size letter', '--landscape', '--margin 20mm', 'logo=/img/brand-mark.png']) {
    assert.ok(letter.includes(part), part);
  }
  const furniture = sets[2].args.join(' ');
  assert.ok(furniture.includes('--page-furniture /repo/examples/business-page-furniture.json'));
  assert.ok(furniture.includes('--page-width 148mm --page-height 210mm'));
  assert.ok(furniture.includes('logo=/img/brand-mark.png'), 'the furniture set renders image examples too');
  assert.ok(!furniture.includes('--subset-fonts'), 'the furniture set embeds the full font');
});

test('a signal or launch failure is an error, not a comparable exit code', () => {
  assert.equal(exitCodeOf(null), 0);
  assert.equal(exitCodeOf({ code: 3, signal: null }), 3);
  assert.throws(() => exitCodeOf({ code: 1, signal: 'SIGKILL' }), /signal SIGKILL/);
  assert.throws(() => exitCodeOf({ code: null, signal: 'SIGTERM' }), /did not run to completion \(signal SIGTERM\)/);
  assert.throws(() => exitCodeOf({ code: 'ENOENT' }), /did not run to completion \(error ENOENT\)/);
});

test('refuses a work folder inside the repository', () => {
  assert.throws(() => workParent('/repo', '/repo'), /outside the repository/);
  assert.throws(() => workParent('/repo', '/repo/artifacts'), /outside the repository/);
  assert.equal(workParent('/repo', '/tmp/parity'), '/tmp/parity');
  assert.equal(workParent('/repo', '/repository-sibling'), '/repository-sibling');
  assert.throws(() => workParent('/repo', '/repo/..cache'), /outside the repository/);
});

const failed = (stderr: string): RunResult => ({ exitCode: 3, stderr, pdf: null });
const message = 'FPDF1301: U+4E2D requires an explicitly supplied font.';
const hint = 'Hint: Supply a font with --font path.ttf.';

test('an inserted location line in a failing run is location-added', () => {
  assert.equal(classifyDifference(failed(`${message}\n${hint}\n`), failed(`${message}\nLocation: line 4, column 1.\n${hint}\n`)), 'location-added');
  assert.equal(classifyDifference(failed(`${message}\n`), failed(`${message}\nLocation: line 12, column 30.\n`)), 'location-added');
});

test('a failing run that differs only in its hint is hint-reworded', () => {
  const run = (code: string, advice: string) => failed(`${code}\nLocation: line 1, column 1.\n${advice}\n`);
  assert.equal(classifyDifference(run(message, hint), run(message, 'Hint: Supply a font.')), 'hint-reworded');
  assert.equal(classifyDifference(run(message, hint), run('FPDF1302: other.', 'Hint: Supply a font.')), null);
  assert.equal(classifyDifference(run(message, hint), { ...run(message, 'Hint: Supply a font.'), exitCode: 4 }), null);
});

test('anything beyond an inserted location line is no known kind', () => {
  const base = failed(`${message}\n`);
  // A changed or moved location, a changed message, an extra non-location line.
  assert.equal(classifyDifference(failed(`${message}\nLocation: line 1, column 1.\n`), failed(`${message}\nLocation: line 2, column 1.\n`)), null);
  assert.equal(classifyDifference(base, failed('FPDF1302: other.\nLocation: line 1, column 1.\n')), null);
  assert.equal(classifyDifference(base, failed(`${message}\nLocation: line 1, column 1.\nHint: new.\n`)), null);
  assert.equal(classifyDifference(base, failed(`${message}\nLocation: line one.\n`)), null);
  // Changed exit codes, successful runs and written PDFs are never accepted.
  assert.equal(classifyDifference(base, { ...failed(`${message}\nLocation: line 1, column 1.\n`), exitCode: 4 }), null);
  assert.equal(classifyDifference({ exitCode: 0, stderr: '', pdf: null }, { exitCode: 0, stderr: 'Location: line 1, column 1.', pdf: null }), null);
  assert.equal(classifyDifference({ ...base, pdf: pdf('a') }, { ...failed(`${message}\nLocation: line 1, column 1.\n`), pdf: pdf('a') }), null);
});

test('declared kinds accept only their own differences and must be observed', () => {
  const located: Difference = { example: 'a.html', set: 'defaults', reason: 'stderr differs', kind: 'location-added' };
  const other: Difference = { example: 'b.html', set: 'defaults', reason: 'PDF bytes differ', kind: null };
  assert.deepEqual(failures([located], ['location-added']), { unexpected: [], unobserved: [] });
  assert.deepEqual(failures([located], []), { unexpected: [located], unobserved: [] });
  assert.deepEqual(failures([located, other], ['location-added']), { unexpected: [other], unobserved: [] });
  assert.deepEqual(failures([], ['location-added']), { unexpected: [], unobserved: ['location-added'] });
  assert.deepEqual(failures([], []), { unexpected: [], unobserved: [] });
  const added: Difference = { example: 'new.html', set: 'defaults', reason: 'exit code 3 -> 0', kind: 'new-example-rendered' };
  assert.deepEqual(failures([added], ['new-example-rendered']), { unexpected: [], unobserved: [] });
  assert.deepEqual(failures([added], []), { unexpected: [added], unobserved: [] });
});

test('new example can be declared only for genuine newly rendered PDF', () => {
  const old = { exitCode: 3, stderr: 'FPDF1201: unsupported\\n', pdf: null };
  const fresh = ok('%PDF-1.7 new');
  assert.equal(classifyDifference(old, fresh, true), 'new-example-rendered');
  assert.equal(classifyDifference(old, fresh), null, 'existing examples must still be identical');
  assert.equal(classifyDifference(old, { ...fresh, stderr: 'warning' }, true), 'new-example-rendered',
    'a successful converter may issue diagnostics alongside valid output');
  assert.equal(classifyDifference(old, { ...fresh, pdf: pdf('not a PDF') }, true), null);
  assert.equal(classifyDifference(old, { ...fresh, pdf: null }, true), null);
  assert.equal(classifyDifference({ ...old, exitCode: 0 }, fresh, true), null);
  assert.equal(classifyDifference({ ...old, pdf: pdf('previous PDF') }, fresh, true), null);
});

test('th-default-centred accepts only rendered PDFs of existing examples with a th', () => {
  const before = ok('%PDF-1.7 left');
  const after = ok('%PDF-1.7 centred');
  assert.equal(classifyDifference(before, after, false, true), 'th-default-centred');
  assert.notEqual(classifyDifference(before, after), 'th-default-centred', 'an example without a th is never this kind');
  assert.equal(classifyDifference(before, after, true, true), null, 'a new example is not an existing one');
  assert.equal(classifyDifference(before, { ...after, exitCode: 3, pdf: null }, false, true), null);
  assert.equal(classifyDifference({ exitCode: 3, stderr: 'FPDF1507\n', pdf: null }, after, false, true), null);
  assert.equal(classifyDifference(before, ok('not a PDF'), false, true), null);
});

test('inline-replaced-baseline accepts only rendered PDFs of existing examples with an img or svg', () => {
  const before = ok('%PDF-1.7 block');
  const after = ok('%PDF-1.7 baseline');
  assert.equal(classifyDifference(before, after, false, false, true), 'inline-replaced-baseline');
  assert.notEqual(classifyDifference(before, after), 'inline-replaced-baseline', 'an example without an image is never this kind');
  assert.equal(classifyDifference(before, after, true, false, true), null, 'a new example is not an existing one');
  assert.equal(classifyDifference(before, { ...after, exitCode: 3, pdf: null }, false, false, true), null);
});

test('list-default-margin explains rendered differences and decorated edges of existing examples with a list', () => {
  const before = ok('%PDF-1.7 flush');
  const after = ok('%PDF-1.7 spaced');
  const hasList = true;
  const kinds = (b: RunResult, a: RunResult, newExample = false, hasTh = false, list = hasList, block = false) =>
    classifyDifferences(b, a, newExample, hasTh, false, list, block);
  assert.ok(kinds(before, after).includes('list-default-margin'));
  assert.ok(kinds(before, after, false, true).includes('list-default-margin'), 'a table header on the same page does not hide the list');
  assert.ok(!kinds(before, after, false, false, false).includes('list-default-margin'), 'an example without a list is never this kind');
  assert.deepEqual(kinds(before, after, true), [], 'a new example is not an existing one');
  assert.ok(!kinds(before, { ...after, exitCode: 3, pdf: null }).includes('list-default-margin'));
  assert.deepEqual(kinds(before, { ...after, stderr: 'warning\n' }), [], 'changed diagnostics are not a layout difference');
  assert.deepEqual(kinds(before, ok('not a PDF')), []);
  const failed = { exitCode: 3, stderr: 'FPDF1302: Decorated box fragment exceeds the usable page area.\n', pdf: null };
  assert.ok(kinds(before, failed).includes('list-default-margin'));
});

test('block-margin-collapse explains rendered differences of existing examples with block containers', () => {
  const before = ok('%PDF-1.7 added');
  const after = ok('%PDF-1.7 collapsed');
  const kinds = (b: RunResult, a: RunResult, newExample = false, hasTh = false, list = false, block = true) =>
    classifyDifferences(b, a, newExample, hasTh, false, list, block);
  assert.ok(kinds(before, after).includes('block-margin-collapse'));
  assert.ok(kinds(before, after, false, true).includes('block-margin-collapse'), 'a table header on the same page does not hide the panel');
  assert.ok(kinds(before, after, false, false, true).includes('list-default-margin'), 'a list and panels explain it either way');
  assert.ok(!kinds(before, after, false, false, false, false).includes('block-margin-collapse'), 'an example without blocks is never this kind');
  assert.deepEqual(kinds(before, after, true), [], 'a new example is not an existing one');
  assert.ok(!kinds(before, { ...after, exitCode: 3, pdf: null }).includes('block-margin-collapse'));
  const failed = { exitCode: 3, stderr: 'FPDF1302: Decorated box fragment exceeds the usable page area.\n', pdf: null };
  assert.ok(kinds(failed, before).includes('block-margin-collapse'));
  assert.deepEqual(kinds({ ...failed, stderr: 'FPDF1302: Line height exceeds the usable page height.\n' }, before), []);
});

test('title-written explains a PDF that only gained the document title', () => {
  const before = ok('%PDF-1.7 a');
  const after = ok('%PDF-1.7 a /Title <FEFF0054>');
  const kinds = (b: RunResult, a: RunResult, newExample = false, hasTitle = true) =>
    classifyDifferences(b, a, newExample, false, false, false, false, hasTitle);
  assert.equal(kinds(before, after)[0], 'title-written');
  assert.ok(!kinds(before, after, false, false).includes('title-written'), 'an example without a title element is never this kind');
  assert.ok(!kinds(before, after, true).includes('title-written'), 'a new example is not an existing one');
  assert.ok(!kinds(after, before).includes('title-written'), 'losing a title is not this kind');
  assert.ok(!kinds(before, ok('%PDF-1.7 b')).includes('title-written'), 'a difference without a new /Title is not this kind');
  assert.ok(!kinds(before, { ...after, stderr: 'warning\n' }).includes('title-written'), 'changed diagnostics are not this kind');
});

test('overflow-and-line-breaking explains new line breaks and overflow that no longer fails', () => {
  const kinds = (b: RunResult, a: RunResult, newExample = false) => classifyDifferences(b, a, newExample, false, false, false, false);
  const before = ok('%PDF-1.7 broke after the word');
  const after = ok('%PDF-1.7 broke after the hyphen');
  assert.ok(kinds(before, after).includes('overflow-and-line-breaking'));
  assert.deepEqual(kinds(before, after, true), [], 'a new example is not an existing one');
  assert.ok(!kinds(before, { ...after, stderr: 'warning\n' }).includes('overflow-and-line-breaking'), 'changed diagnostics are not a layout difference');
  const wide = { exitCode: 3, stderr: 'FPDF1302: Box outer width exceeds containing content width.\nLocation: line 3, column 1.\n', pdf: null };
  assert.ok(kinds(wide, after).includes('overflow-and-line-breaking'), 'overflow the head now renders');
  assert.ok(kinds(wide, { ...wide, stderr: 'FPDF1302: Decorated box fragment exceeds the usable page area.\n' }).includes('overflow-and-line-breaking'));
  assert.ok(kinds(wide, { exitCode: 3, stderr: 'FPDF1507: Supply an explicit font chain for bold text.\n', pdf: null }).includes('overflow-and-line-breaking'),
    'a later failure shows once the overflow one is gone');
  assert.ok(!kinds(wide, { ...wide, stderr: 'FPDF1302: An unbreakable text segment exceeds the usable page width.\n' }).includes('overflow-and-line-breaking'),
    'still an overflow failure');
  assert.ok(!kinds({ ...wide, stderr: 'FPDF1302: Line height exceeds the usable page height.\n' }, after).includes('overflow-and-line-breaking'),
    'a failure that is not an overflow failure stays unexplained');
  assert.ok(!kinds(before, wide).includes('overflow-and-line-breaking'), 'a new failure is not an overflow change');
});

test('tagged-pdf explains a PDF that only gained structure, marked content and metadata', () => {
  const untagged = ok('%PDF-1.7 1 0 obj << /Type /Catalog >> endobj BT /F1 12 Tf <0041> Tj ET BT /F1 12 Tf [<0042> -80 <0043>] TJ ET');
  const tagged = ok('%PDF-1.7 1 0 obj << /Type /Catalog /MarkInfo << /Marked true >> /StructTreeRoot 9 0 R >> endobj ' +
    '/P <</MCID 0>> BDC BT /F1 12 Tf <0041> Tj ET /P <</MCID 1>> BDC EMC BT /F1 12 Tf [<0042> -80 <0043>] TJ ET EMC');
  const kinds = (b: RunResult, a: RunResult, newExample = false) => classifyDifferences(b, a, newExample, false, false, false, false);
  assert.ok(kinds(untagged, tagged).includes('tagged-pdf'));
  assert.deepEqual(failures([{ example: 'x.html', set: 'defaults', reason: 'bytes', kind: 'tagged-pdf', kinds: kinds(untagged, tagged) }], ['tagged-pdf']),
    { unexpected: [], unobserved: [] });
  assert.ok(!kinds(untagged, tagged, true).includes('tagged-pdf'), 'a new example is not an existing one');
  assert.ok(!kinds(tagged, tagged).includes('tagged-pdf'), 'identical PDFs are no difference');
  assert.ok(!kinds(tagged, ok(tagged.pdf!.toString('latin1') + ' more')).includes('tagged-pdf'), 'a base that is already tagged');
  assert.ok(!kinds(untagged, ok('%PDF-1.7 /StructTreeRoot /MarkInfo BT <0041> Tj ET')).includes('tagged-pdf'), 'other text shown');
  assert.ok(!kinds(untagged, ok('%PDF-1.7 BT <0041> Tj ET <0042><0043>')).includes('tagged-pdf'), 'no structure');
  assert.ok(!kinds(untagged, { ...tagged, stderr: 'warning\n' }).includes('tagged-pdf'), 'changed diagnostics');
  assert.ok(!kinds(untagged, { ...tagged, exitCode: 3 }).includes('tagged-pdf'), 'a new failure');
  assert.ok(!kinds(untagged, { exitCode: 0, stderr: '', pdf: null }).includes('tagged-pdf'), 'no PDF');
  assert.equal(shownText(Buffer.from('BT <00aa> Tj ET <1234> BT [<0B> 5 <0c>] TJ ET', 'latin1')), '00AA0B0C');
});

test('ua-stylesheet explains rendered differences and moved decorated bottom edges of existing examples', () => {
  const before = ok('%PDF-1.7 old defaults');
  const after = ok('%PDF-1.7 chrome defaults');
  const kinds = (b: RunResult, a: RunResult, newExample = false) => classifyDifferences(b, a, newExample, false, false, false, false);
  assert.deepEqual(kinds(before, after), ['orphans-widows-initial-2', 'ua-stylesheet', 'overflow-and-line-breaking', 'block-box-model', 'text-kerning']);
  assert.deepEqual(kinds(before, after, true), [], 'a new example is not an existing one');
  assert.ok(!kinds(before, { ...after, stderr: 'warning\n' }).includes('ua-stylesheet'), 'changed diagnostics are not a layout difference');
  assert.ok(!kinds(before, { ...after, exitCode: 3, pdf: null }).includes('ua-stylesheet'), 'a new failure is not a layout difference');
  assert.ok(!kinds(before, ok('not a PDF')).includes('ua-stylesheet'));
  const failed = { exitCode: 3, stderr: 'FPDF1302: Decorated box fragment exceeds the usable page area.\n', pdf: null };
  assert.ok(kinds(before, failed).includes('ua-stylesheet'));
  assert.ok(kinds(failed, before).includes('ua-stylesheet'));
  assert.deepEqual(kinds(before, { ...failed, stderr: 'FPDF1302: Table outer width exceeds containing content width or is zero.\n' }), []);
  const bold = { exitCode: 3, stderr: 'FPDF1507: Supply an explicit font chain for bold text.\nLocation: line 1, column 1.\n', pdf: null };
  assert.ok(kinds(before, bold).includes('ua-stylesheet'), 'a heading that now needs a bold chain');
  assert.deepEqual(kinds(before, { ...bold, stderr: 'FPDF1504: No supplied bold font contains U+5217.\n' }), []);
  assert.deepEqual(kinds(bold, before), ['synthesized-font-style'], 'bold is now synthesized from the regular face');
  assert.ok(kinds({ ...bold, stderr: 'FPDF1301: U+4E2D requires an explicitly supplied font.'+String.fromCharCode(10) }, bold).includes('ua-stylesheet'), 'another failure now meets the bold requirement first');
  const difference: Difference = { example: 'x.html', set: 'defaults', reason: 'bytes', kind: 'orphans-widows-initial-2', kinds: kinds(before, after) };
  assert.deepEqual(failures([difference], ['ua-stylesheet']), { unexpected: [], unobserved: [] });
  assert.equal(failures([difference], ['location-added']).unexpected.length, 1, 'an unrelated kind still fails it');
});

test('a broad kind never hides a narrower one declared on its own', () => {
  // A page with a th and a div that moved its header text: a later change declaring only
  // th-default-centred must accept it, although the margin kinds also explain it.
  const before = ok('%PDF-1.7 left');
  const after = ok('%PDF-1.7 centred');
  const kinds = classifyDifferences(before, after, false, true, false, false, true);
  assert.equal(kinds[0], 'th-default-centred');
  assert.ok(kinds.includes('block-margin-collapse'));
  const difference: Difference = { example: 'x.html', set: 'defaults', reason: 'bytes', kind: kinds[0], kinds };
  assert.deepEqual(failures([difference], ['th-default-centred']), { unexpected: [], unobserved: [] });
  assert.deepEqual(failures([difference], ['block-margin-collapse']), { unexpected: [], unobserved: [] });
  assert.equal(failures([difference], ['location-added']).unexpected.length, 1, 'an unrelated kind still fails it');
});

test('a page count in the Wrote line and a moved decorated bottom edge are the orphans/widows kind', () => {
  const wrote = (pages: number, bytes: number, body: string) => ({ ...ok(body), stderr: `Wrote ${pages} page(s), ${bytes} bytes.\r\n` });
  assert.equal(classifyDifference(wrote(3, 10, '%PDF-1.7 a'), wrote(4, 12, '%PDF-1.7 b')), 'orphans-widows-initial-2');
  const failed = { exitCode: 3, stderr: 'FPDF1302: Decorated box fragment exceeds the usable page area.\nLocation: line 1, column 1.\n', pdf: null };
  assert.equal(classifyDifference(ok('%PDF-1.7 a'), failed), 'orphans-widows-initial-2');
  assert.equal(classifyDifference(failed, ok('%PDF-1.7 a')), 'orphans-widows-initial-2');
  assert.equal(classifyDifference(ok('%PDF-1.7 a'), { ...failed, stderr: 'FPDF1302: Line height exceeds the usable page height.\n' }), null);
});

test('reads Parity-Expect trailers and rejects unknown kinds', () => {
  assert.deepEqual(trailerKinds('Subject\n\nBody.\n\nParity-Expect: location-added\nCo-Authored-By: x\n'), ['location-added']);
  assert.deepEqual(trailerKinds('Subject\n\nParity-Expect: location-added\nParity-Expect: location-added\n'), ['location-added']);
  assert.deepEqual(trailerKinds('Subject\n\nParity-Expect: new-example-rendered\n'), ['new-example-rendered']);
  assert.deepEqual(trailerKinds('Subject mentions Parity-Expect: location-added inline\n'), []);
  assert.throws(() => trailerKinds('Parity-Expect: anything\n'), /unknown expected difference kind "anything"/);
});

test('parses --expect and --expect-from', () => {
  const options = parseArguments(['--expect', 'location-added', '--expect', 'location-added', '--expect-from', 'HEAD^2']);
  assert.deepEqual(options.expect, ['location-added']);
  assert.equal(options.expectFrom, 'HEAD^2');
  assert.deepEqual(parseArguments([]).expect, []);
  assert.equal(parseArguments([]).expectFrom, null);
  assert.throws(() => parseArguments(['--expect', 'bytes']), /unknown expected difference kind/);
});

test('a changed rendered page is the declared orphans/widows initial-value kind', () => {
  assert.equal(classifyDifference(ok('%PDF-1.7 a'), ok('%PDF-1.7 b')), 'orphans-widows-initial-2');
  assert.equal(classifyDifference(ok('a'), { ...ok('b'), stderr: 'warning' }), null, 'diagnostics must not change');
  assert.equal(classifyDifference(ok('a'), { exitCode: 0, stderr: '', pdf: null }), null);
  assert.equal(classifyDifference(ok('a'), { ...ok('b'), exitCode: 3 }), null);
  const moved: Difference = { example: 'a.html', set: 'defaults', reason: 'PDF bytes differ', kind: 'orphans-widows-initial-2' };
  assert.deepEqual(failures([moved], []), { unexpected: [moved], unobserved: [] });
  assert.deepEqual(failures([moved], ['orphans-widows-initial-2']), { unexpected: [], unobserved: [] });
});

test('block-box-model explains rendered differences and lifted box refusals of existing examples', () => {
  const kinds = (b: RunResult, a: RunResult, newExample = false) => classifyDifferences(b, a, newExample, false, false, false, false);
  const before = ok('%PDF-1.7 font-size large was 14.4pt');
  const after = ok('%PDF-1.7 font-size large is 13.5pt');
  assert.ok(kinds(before, after).includes('block-box-model'));
  assert.deepEqual(kinds(before, after, true), [], 'a new example is not an existing one');
  assert.ok(!kinds(before, { ...after, stderr: 'warning\n' }).includes('block-box-model'), 'changed diagnostics are not a layout difference');
  const refused = { exitCode: 3, stderr: "FPDF1201: Height limits apply only to scoped report panels or direct images.\nLocation: line 3, column 1.\n", pdf: null };
  assert.ok(kinds(refused, after).includes('block-box-model'), 'a box declaration the head now renders');
  assert.ok(!kinds(after, refused).includes('block-box-model'), 'a new refusal is not a box model change');
  assert.ok(!kinds({ ...refused, stderr: 'FPDF1302: Line height exceeds the usable page height.\n' }, after).includes('block-box-model'));
  const decoratedAtLine = (line: number): RunResult => ({ exitCode: 3, stderr: `FPDF1302: Decorated box fragment exceeds the usable page area.\nLocation: line ${line}, column 1.\n`, pdf: null });
  assert.ok(kinds(before, decoratedAtLine(3)).includes('block-box-model'), 'border thickness snapping moves decorated bottom overflow');
  assert.ok(kinds(decoratedAtLine(26), decoratedAtLine(3)).includes('block-box-model'), 'snapped borders overflow at a different box fragment');
  const scaledDown: RunResult = { exitCode: 3, stderr: 'FPDF1302: Content wider than the page prints scaled down, which page headers, footers and numbers do not support.\n', pdf: null };
  assert.ok(kinds({ exitCode: 3, stderr: 'FPDF1302: Report outline extends outside the physical PDF page.\nLocation: line 5, column 1.\n', pdf: null },
    scaledDown).includes('block-box-model'));
  assert.ok(kinds(decoratedAtLine(3), scaledDown).includes('block-box-model'), 'border snapping shifts between decorated overflow and scaled-down furniture');
  assert.ok(kinds(scaledDown, decoratedAtLine(19)).includes('block-box-model'), 'snapped narrower border stops scaling down and hits decorated bottom overflow');
});

test('synthesized-font-style explains bold and italic chain refusals the head synthesizes', () => {
  const kinds = (b: RunResult, a: RunResult, newExample = false) => classifyDifferences(b, a, newExample, false, false, false, false);
  const refused = { exitCode: 3, stderr: 'FPDF1507: Supply an explicit font chain for bold text.\nLocation: line 3, column 1.\nHint: old\n', pdf: null };
  const rendered = ok('%PDF-1.7 2 Tr');
  assert.ok(kinds(refused, rendered).includes('synthesized-font-style'), 'the example renders with synthesized bold');
  assert.ok(kinds(refused, { exitCode: 3, stderr: 'FPDF1504: No supplied bold font contains U+56FA.\n', pdf: null }).includes('synthesized-font-style'),
    'a later failure is reached once bold no longer stops the run');
  assert.ok(kinds(refused, { ...refused, stderr: refused.stderr.replace('old', 'new') }).includes('synthesized-font-style'), 'a new hint');
  assert.ok(!kinds(rendered, refused).includes('synthesized-font-style'), 'a new refusal is not a synthesized style');
  assert.ok(!kinds({ ...refused, stderr: 'FPDF1504: No supplied font contains U+56FA.\n' }, rendered).includes('synthesized-font-style'),
    'another refusal the head lifts is not this kind');
  assert.ok(!kinds(refused, rendered, true).includes('synthesized-font-style'), 'a new example is not an existing one');
});

test('text-kerning explains changed glyph positions and shaping refusals', () => {
  const kinds = (b: RunResult, a: RunResult, newExample = false) => classifyDifferences(b, a, newExample, false, false, false, false);
  const before = ok('%PDF-1.7 <0001> Tj');
  const after = ok('%PDF-1.7 [<0001> 63.964844 <0002>] TJ');
  assert.ok(kinds(before, after).includes('text-kerning'), 'kerned text renders differently');
  assert.ok(!kinds(before, after, true).includes('text-kerning'), 'a new example is not an existing one');
  assert.ok(!kinds(before, { ...after, stderr: 'warning\n' }).includes('text-kerning'), 'changed diagnostics are not a shaping difference');
  const refused = { exitCode: 3, stderr: 'FPDF1305: Chrome shapes "of" together with the text next to it.\nLocation: line 1, column 4.\n', pdf: null };
  assert.ok(kinds(before, refused).includes('text-kerning'), 'a ligature across differently painted elements now fails');
  assert.ok(!kinds(before, { ...refused, stderr: 'FPDF1305: U+0301 needs text processing.\n' }).includes('text-kerning'), 'another FPDF1305 is not this kind');
});

test('table-split-between-rows explains a table example that renders differently', () => {
  const kinds = (b: RunResult, a: RunResult, newExample = false, hasTable = true) =>
    classifyDifferences(b, a, newExample, false, false, false, false, false, false, false, hasTable);
  const before = ok('%PDF-1.7 table moved whole');
  const after = ok('%PDF-1.7 table split between rows');
  assert.equal(kinds(before, after)[0], 'table-split-between-rows');
  assert.ok(!kinds(before, after, false, false).includes('table-split-between-rows'), 'an example without a table is never this kind');
  assert.deepEqual(kinds(before, after, true), [], 'a new example is not an existing one');
  assert.ok(!kinds(before, { ...after, stderr: 'warning\n' }).includes('table-split-between-rows'), 'changed diagnostics are not this kind');
  assert.ok(!kinds(before, { ...after, exitCode: 3, pdf: null }).includes('table-split-between-rows'), 'a refusal is not this kind');
});

test('decoration-geometry explains moved decoration lines under unchanged text', () => {
  const page = (rule: string, text = '0041') => ok(`%PDF-1.7 BT <${text}> Tj ET ${rule} re f`);
  const kinds = (b: RunResult, a: RunResult, newExample = false, hasDecoration = true) =>
    classifyDifferences(b, a, newExample, false, false, false, false, false, false, hasDecoration);
  assert.ok(kinds(page('0 9 5 1'), page('0 8 5 1')).includes('decoration-geometry'));
  assert.ok(!kinds(page('0 9 5 1'), page('0 8 5 1'), false, false).includes('decoration-geometry'), 'an example without decorated text is never this kind');
  assert.ok(!kinds(page('0 9 5 1'), page('0 8 5 1', '0042')).includes('decoration-geometry'), 'changed text is not this kind');
  assert.deepEqual(kinds(page('0 9 5 1'), page('0 8 5 1'), true), [], 'a new example is not an existing one');
});

test('overline-ascent explains TrueType overline position changes on examples declaring overline', () => {
  const before = ok('%PDF-1.7 old overline');
  const after = ok('%PDF-1.7 ascent overline');
  const kinds = (b: RunResult, a: RunResult, newExample = false, hasOverline = true) =>
    classifyDifferences(b, a, newExample, false, false, false, false, false, hasOverline);
  assert.ok(kinds(before, after).includes('overline-ascent'));
  assert.ok(!kinds(before, after, false, false).includes('overline-ascent'), 'an example without overline is never this kind');
  assert.deepEqual(kinds(before, after, true), [], 'a new example is not an existing one');
  assert.ok(!kinds(before, { ...after, stderr: 'warning\n' }).includes('overline-ascent'), 'changed diagnostics are not this kind');
  assert.ok(!kinds(before, { ...after, exitCode: 3, pdf: null }).includes('overline-ascent'), 'exit code diff is not this kind');
});
