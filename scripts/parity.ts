// Byte-parity check: renders every examples/*.html with the CLI built from a
// base commit and the CLI built from the working tree, with three option sets,
// and fails when any exit code, stderr text or PDF byte differs.
//
//   node scripts/parity.ts [--base <ref>] [--work <dir>] [--font <path.ttf>]
//                          [--dotnet <path>] [--python <path>] [--jobs <n>]
//                          [--expect <kind>]... [--expect-from <commit>]
//
// An intended change of a known kind is declared with --expect <kind>, or with
// a "Parity-Expect: <kind>" trailer in the message of the commit named by
// --expect-from (CI passes the PR head). A declared kind accepts only
// differences of exactly that kind, and the run still fails when a declared
// kind is never observed. Kinds: location-added — a failing run's stderr gains
// "Location: line L, column C." lines and is otherwise identical, with the
// same exit code and no PDF on either side. A new-example-rendered change
// is limited to a newly added HTML example absent from the base tree, where
// the old CLI rejects the template and the new CLI emits a real PDF.
// th-default-centred — an example that contains a th element renders a
// different PDF on both sides (both exit 0): th text is centred by default as in
// Chrome's user-agent stylesheet, so such pages move their header text.
// orphans-widows-initial-2 — both CLIs render the example (exit 0, a PDF
// each) and the PDF bytes differ: the declared change of paragraph page
// breaks when CSS orphans/widows take their initial value 2 everywhere. Each
// such example is listed in the PR and its pages are reviewed against Chrome.
// The page and byte counts in the CLI's "Wrote" line may differ with the
// bytes. A decorated box whose bottom padding and border no longer fit (or
// now fit) on the page the moved break leaves fails (or renders) instead, so
// a run changing between exit 0 and FPDF1302 "Decorated box fragment exceeds
// the usable page area." is this kind too.
// inline-replaced-baseline — an existing example with an img or svg renders a
// different PDF on both sides: default-inline images sit on the baseline of
// their line box with the strut's descent below them, as in Chrome.
// list-default-margin — an existing example with a ul, ol or menu renders a
// different PDF on both sides (or a decorated bottom edge now (no longer) fits):
// those lists take Chrome's user-agent margin of 1em above and below, none when
// nested, so the content after each list moves.
// block-margin-collapse — an existing example with block containers (div, section,
// li, hr, table ...) and no list renders a different PDF on both sides (or a decorated
// bottom edge now (no longer) fits): vertical margins collapse as in CSS 2 (siblings,
// parent and first or last child, empty blocks), padding and borders keep them apart,
// margins adjoining an unforced page break are truncated, and a painted parent
// excludes the margin that collapses out through its edge.
// title-written — an existing example with a title element renders a PDF that
// differs only by gaining the document information /Title (the page's title element is the PDF
// Title, as in a browser): both exit 0, with the same diagnostics, and only the head PDF holds /Title.
// ua-stylesheet — an existing example renders a different PDF on both sides (or a decorated
// bottom edge now (no longer) fits): every element takes Chrome's user-agent defaults (the body
// margin, 1em paragraph, heading and block margins, heading sizes, list padding, cell padding,
// font-metric line height ...) below the author's rules, so the content moves. Each example's pages
// are reviewed against Chrome; an author rule that sets the property keeps winning.
// A run that rendered before (or failed for another reason) and now fails FPDF1507 is this kind too: headings and th are bold in
// the sheet, so an example with a heading and no bold font chain needs one (or font-weight:normal).
// overflow-and-line-breaking — an existing example's content that overflowed its box or the page, or whose
// text wrapped differently, now prints as Chrome does: lines break at the Unicode line breaking opportunities
// Chrome uses (after a hyphen before a digit, at a slash, around CJK text), spaces, tabs and the white-space
// values wrap and hang as in CSS Text, and overflowing text, boxes and images overflow instead of failing with
// FPDF1302 (content wider than the page prints scaled down). Both CLIs render and the PDF bytes differ, or the
// base failed FPDF1302 for an overflow the head now renders, or both fail and the head's failure is no longer an overflow one.
// tagged-pdf — an example renders a different PDF on both sides (both exit 0, same diagnostics): the head PDF is Tagged
// PDF (a StructTreeRoot, MarkInfo, marked content, document language and title) and the base PDF is not, and the text
// shown by the two is the same string of glyph codes in the same order, so only the tagging, the metadata and the
// page's marked-content operators changed. Every example changes, so a tagging change declares this kind.
// block-box-model — an existing example's box sizes, lengths, font-size keywords or html/body box now print as Chrome
// does: font-size keywords use Chrome's size table, ex/ch/lh/rlh lengths resolve, box sizes apply to every block, and
// the body background paints the page canvas. Both CLIs render and the PDF bytes differ, or the base refused
// a box declaration (FPDF1201/FPDF1202) that the head now renders.
// synthesized-font-style — an existing example that failed FPDF1507 (no font chain for its bold or italic text) now
// gets that style synthesized from the regular face as Chrome does (stroked bold, skewed italic): it renders, or it
// fails later with another error (or FPDF1507 again, for lack of any font, with a new hint).
// text-kerning — an existing example renders a different PDF on both sides (both exit 0, same diagnostics): text in a
// font with GPOS or kern data is kerned, and gets the default ligatures (liga, clig, calt), as Chrome shapes it, so
// glyph positions, line breaks and the shown glyph codes change. A run that rendered before and now fails FPDF1305
// because a ligature or kerned pair would cross an element boundary that paints differently is this kind too.
// overline-ascent — an existing example with text-decoration overline renders a different PDF on both sides (both exit
// 0, same diagnostics): overlines on TrueType runs sit at the font's ascent rather than the fixed 0.78em Courier line.
// decoration-geometry — an existing example with underlined, struck or overlined text renders a different PDF on both
// sides (both exit 0, same diagnostics) that shows the same glyph codes: decoration lines on embedded fonts take
// Chrome's measured position and thickness.
// table-split-between-rows — an existing example with a table renders a different PDF on both sides (both exit 0, same
// diagnostics): a table that does not fit the rest of its page is split between rows as Chrome prints it, instead of
// moving whole to the next page, and a collapsed grid line at the break is shared in whole CSS pixels.
// hint-reworded — a failing run whose stderr differs only in the text of its "Hint:" line, with the same exit code
// and no PDF on either side: the refusal is the same and its advice names what is now supported.
// Existing examples otherwise retain strict byte-for-byte parity.
//
// --work is a parent folder outside the repository (default: the system temp
// folder); each run builds in a new subfolder of it and nothing else there is
// touched, except that the report is also copied to <work>/parity.json. The
// subfolder is removed when every run is identical.
// Defaults: --base origin/main,
// --font /usr/share/fonts/truetype/dejavu/DejaVuSans.ttf.
import { execFile, execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, realpathSync, rmSync, writeFileSync } from 'node:fs';
import { availableParallelism, tmpdir } from 'node:os';
import { isAbsolute, join, relative, resolve, sep } from 'node:path';

export interface OptionSet {
  name: string;
  args: readonly string[];
}

export interface RunResult {
  exitCode: number;
  stderr: string;
  pdf: Buffer | null;
}

export interface Difference {
  example: string;
  set: string;
  reason: string;
  /** The known kind of an intended change this difference is, or null. */
  kind: ExpectedKind | null;
  /** Every known kind that explains it (kind is the first); defaults to [kind] when omitted. */
  kinds?: ExpectedKind[];
}

const kindsOf = (difference: Difference): ExpectedKind[] =>
  difference.kinds ?? (difference.kind === null ? [] : [difference.kind]);

export const expectedKinds = ['location-added', 'new-example-rendered', 'th-default-centred', 'orphans-widows-initial-2',
  'inline-replaced-baseline', 'list-default-margin', 'block-margin-collapse', 'ua-stylesheet', 'title-written', 'overflow-and-line-breaking', 'tagged-pdf', 'block-box-model', 'synthesized-font-style',
  'text-kerning', 'overline-ascent', 'decoration-geometry', 'table-split-between-rows', 'hint-reworded'] as const;
export type ExpectedKind = (typeof expectedKinds)[number];

function expectedKind(value: string): ExpectedKind {
  const kind = expectedKinds.find((known) => known === value);
  if (kind === undefined) {
    throw new Error(`unknown expected difference kind ${JSON.stringify(value)} (known: ${expectedKinds.join(', ')})`);
  }
  return kind;
}

export interface ParityOptions {
  base: string;
  work: string;
  font: string;
  dotnet: string;
  python: string;
  jobs: number;
  expect: ExpectedKind[];
  expectFrom: string | null;
}

const defaults: ParityOptions = {
  base: 'origin/main',
  work: tmpdir(),
  font: '/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf',
  dotnet: 'dotnet',
  python: 'python3',
  jobs: Math.max(1, Math.min(8, availableParallelism())),
  expect: [],
  expectFrom: null,
};

export function parseArguments(argv: readonly string[]): ParityOptions {
  const options = { ...defaults, expect: [...defaults.expect] };
  for (let i = 0; i < argv.length; i++) {
    const name = argv[i];
    const value = argv[i + 1];
    if (!name.startsWith('--') || value === undefined || value.startsWith('--')) {
      throw new Error(`expected --option value, got ${name}`);
    }
    i++;
    switch (name) {
      case '--base':
      case '--work':
      case '--font':
      case '--dotnet':
      case '--python':
        options[name.slice(2) as 'base' | 'work' | 'font' | 'dotnet' | 'python'] = value;
        break;
      case '--jobs': {
        const jobs = Number(value);
        if (!Number.isInteger(jobs) || jobs < 1) {
          throw new Error(`--jobs must be a positive integer, got ${value}`);
        }
        options.jobs = jobs;
        break;
      }
      case '--expect': {
        const kind = expectedKind(value);
        if (!options.expect.includes(kind)) {
          options.expect.push(kind);
        }
        break;
      }
      case '--expect-from':
        options.expectFrom = value;
        break;
      default:
        throw new Error(`unknown option ${name}`);
    }
  }
  return options;
}

/** The three option sets every example is rendered with. */
export function optionSets(repo: string, font: string, images: string): OptionSet[] {
  const image = (name: string, file: string) => ['--image', `${name}=${join(images, file)}`];
  return [
    { name: 'defaults', args: [] },
    {
      name: 'subset-letter',
      args: [
        '--font', font, '--subset-fonts', '--page-numbers', '--header-text', 'H', '--title', 'T',
        ...image('logo', 'brand-mark.png'), ...image('chart', 'rgb.png'), ...image('quality-chart', 'rgba.png'),
        '--page-size', 'letter', '--landscape', '--margin', '20mm',
      ],
    },
    {
      name: 'furniture-a5',
      args: [
        '--font', font,
        ...image('logo', 'brand-mark.png'), ...image('chart', 'rgb.png'), ...image('quality-chart', 'rgba.png'),
        '--page-furniture', join(repo, 'examples', 'business-page-furniture.json'),
        '--page-width', '148mm', '--page-height', '210mm',
      ],
    },
  ];
}

/** Explains how two runs of the same example and option set differ, or null when identical. */
export function compareRuns(base: RunResult, head: RunResult): string | null {
  if (base.exitCode !== head.exitCode) {
    return `exit code ${base.exitCode} -> ${head.exitCode}`;
  }
  if (base.stderr !== head.stderr) {
    return `stderr differs: ${JSON.stringify(base.stderr.slice(0, 200))} -> ${JSON.stringify(head.stderr.slice(0, 200))}`;
  }
  if ((base.pdf === null) !== (head.pdf === null)) {
    return base.pdf === null ? 'only head wrote a PDF' : 'only base wrote a PDF';
  }
  if (base.pdf !== null && head.pdf !== null && !base.pdf.equals(head.pdf)) {
    const length = Math.min(base.pdf.length, head.pdf.length);
    let offset = 0;
    while (offset < length && base.pdf[offset] === head.pdf[offset]) {
      offset++;
    }
    return `PDF bytes differ at offset ${offset} (${base.pdf.length} -> ${head.pdf.length} bytes)`;
  }
  return null;
}

const locationLine = /^Location: line \d+, column \d+\.$/;

const wroteLine = /^Wrote \d+ page\(s\), \d+ bytes\.$/m;
const withoutWrote = (stderr: string) => stderr.replace(/\r\n/g, '\n').replace(wroteLine, 'Wrote');
/** Both sides render a different PDF with the same diagnostics, or one side fails only at a decorated bottom edge. */
function rendersDifferently(base: RunResult, head: RunResult): boolean {
  const rendered = base.exitCode === 0 && head.exitCode === 0 && base.pdf !== null && head.pdf !== null &&
    head.pdf.subarray(0, 5).toString('latin1') === '%PDF-' && !base.pdf.equals(head.pdf) &&
    withoutWrote(base.stderr) === withoutWrote(head.stderr);
  return rendered || decoratedOverflow(base, head) || decoratedOverflow(head, base);
}

const boldFailure = /^FPDF1507: Supply an explicit font chain for bold text\.$/m;

/**
 * Whether the head fails because bold text now needs a bold font chain, where the base rendered or failed
 * earlier or later for another reason (a missing CJK font, a decorated edge) or at another place.
 */
function boldChainFailure(base: RunResult, head: RunResult): boolean {
  return (base.exitCode === 0 && base.pdf !== null || base.exitCode === 3 && base.pdf === null) && head.exitCode === 3 && head.pdf === null &&
    boldFailure.test(head.stderr.replace(/\r\n/g, '\n'));
}

const decoratedFailure = /^FPDF1302: Decorated box fragment exceeds the usable page area\.$/m;

// The FPDF1302 messages of content that did not fit its box or the page, which a browser overflows (or prints scaled).
const formerOverflowFailure = new RegExp('^FPDF1302: (?:Box outer width exceeds containing content width|Paragraph horizontal margins exceed ' +
  'containing width|Auto margins cannot fit the specified box width|An unbreakable text segment exceeds the usable page width|' +
  'An individual glyph cannot fit within the report text width|A preserved space cannot fit within the report text width|' +
  'The first word cannot fit after first-line indentation|First-line indentation leaves no usable text width|' +
  'Image content dimensions must be positive and the outer width must fit its containing content|' +
  'Fixed-height report panel content exceeds available height)\\.$', 'm');

/** Whether the base failed because content overflowed where the head renders it or fails differently. */
function overflowChanged(base: RunResult, head: RunResult): boolean {
  if (base.exitCode !== 3 || base.pdf !== null || !formerOverflowFailure.test(base.stderr.replace(/\r\n/g, '\n'))) return false;
  if (head.exitCode === 0) return head.pdf !== null && head.pdf.subarray(0, 5).toString('latin1') === '%PDF-';
  // Another failure now shows where the overflow failure used to stop the run (a later check, or a different box).
  return head.exitCode === 3 && head.pdf === null && /^FPDF\d+: /m.test(head.stderr) &&
    !formerOverflowFailure.test(head.stderr.replace(/\r\n/g, '\n'));
}

/** Whether the base refused a box declaration (FPDF1201 or FPDF1202 about a height, width, length, font size, margin,
 * padding or spacing) that the head renders. */
function refusalLifted(base: RunResult, head: RunResult): boolean {
  return base.exitCode === 3 && base.pdf === null
    && /^FPDF120[12]: .*(height|width|length|font-size|margin|padding|spacing|ex|ch|lh)\b/im.test(base.stderr.replace(/\r\n/g, '\n')) &&
    head.exitCode === 0 && head.pdf !== null && head.pdf.subarray(0, 5).toString('latin1') === '%PDF-';
}

// The FPDF1507 failure of a bold, italic or bold-italic role with no font chain of its own.
const styleChainFailure = /^FPDF1507: Supply an explicit font chain for (?:bold|italic|bold italic|bold-italic) text\.$/m;

/** Whether base failed for a missing bold or italic chain and head, which synthesizes the style, does something else. */
function styleSynthesized(base: RunResult, head: RunResult): boolean {
  if (base.exitCode !== 3 || base.pdf !== null || !styleChainFailure.test(base.stderr.replace(/\r\n/g, '\n'))) return false;
  if (head.exitCode === 0) return head.pdf !== null && head.pdf.subarray(0, 5).toString('latin1') === '%PDF-';
  return head.exitCode === 3 && head.pdf === null && head.stderr !== base.stderr;
}

/** Whether a run that rendered now fails because shaping would cross an element boundary that paints differently. */
function shapingRefusal(base: RunResult, head: RunResult): boolean {
  return base.exitCode === 0 && base.pdf !== null && head.exitCode === 3 && head.pdf === null &&
    /FPDF1305: Chrome shapes /.test(head.stderr);
}

const outlineOutsideFailure = /^FPDF1302: Report outline extends outside the physical PDF page\.$/m;
const scaledDownFurnitureFailure = /^FPDF1302: Content wider than the page prints scaled down, which page headers, footers and numbers do not support\.$/m;

/** Whether both runs hit decorated bottom overflow at different box positions or border snapping shifts between content scaling and decorated/outline overflow. */
function boxBorderLayoutChanged(base: RunResult, head: RunResult): boolean {
  if (base.exitCode !== 3 || head.exitCode !== 3 || base.pdf !== null || head.pdf !== null) return false;
  const b = base.stderr.replace(/\r\n/g, '\n');
  const h = head.stderr.replace(/\r\n/g, '\n');
  return decoratedFailure.test(b) && decoratedFailure.test(h)
    || outlineOutsideFailure.test(b) && scaledDownFurnitureFailure.test(h)
    || decoratedFailure.test(b) && scaledDownFurnitureFailure.test(h)
    || scaledDownFurnitureFailure.test(b) && decoratedFailure.test(h);
}

/** Whether one side renders and the other fails only at a decorated box's bottom edge. */
function decoratedOverflow(rendered: RunResult, failed: RunResult): boolean {
  return rendered.exitCode === 0 && rendered.pdf !== null && failed.exitCode === 3 && failed.pdf === null &&
    decoratedFailure.test(failed.stderr.replace(/\r\n/g, '\n'));
}

/** The glyph codes every text-showing operator of every page shows, in order, whatever the BT/ET and marked-content shape. */
export function shownText(pdf: Buffer): string {
  const shown: string[] = [];
  for (const block of pdf.toString('latin1').matchAll(/\bBT\b(.*?)\bET\b/gs)) {
    for (const hex of block[1].matchAll(/<([0-9A-Fa-f]+)>/g)) {
      shown.push(hex[1].toUpperCase());
    }
  }
  return shown.join('');
}

/** Whether head is the Tagged PDF of what base wrote untagged: same exit code and diagnostics, same text shown. */
export function onlyTagged(base: RunResult, head: RunResult): boolean {
  if (base.exitCode !== 0 || head.exitCode !== 0 || base.pdf === null || head.pdf === null ||
      head.pdf.subarray(0, 5).toString('latin1') !== '%PDF-' || base.pdf.equals(head.pdf) ||
      withoutWrote(base.stderr) !== withoutWrote(head.stderr)) {
    return false;
  }
  const baseText = base.pdf.toString('latin1');
  const headText = head.pdf.toString('latin1');
  return !baseText.includes('/StructTreeRoot') && headText.includes('/StructTreeRoot') && headText.includes('/MarkInfo') &&
    shownText(base.pdf) === shownText(head.pdf);
}

/** The known kind of an intended change two differing runs show, or null when it is no known kind. */
export function classifyDifference(base: RunResult, head: RunResult, newExample = false, hasTh = false,
  hasReplaced = false, hasList = false, hasBlock = false, hasTitle = false, hasOverline = false, hasDecoration = false,
  hasTable = false): ExpectedKind | null {
  return classifyDifferences(base, head, newExample, hasTh, hasReplaced, hasList, hasBlock, hasTitle, hasOverline, hasDecoration, hasTable)[0] ?? null;
}

/**
 * Every known kind that explains two differing runs, most specific first. A difference is
 * accepted when any of them is declared, so a broad kind never hides a narrower one that a
 * later change declares on its own (a page with both a th and a div stays th-default-centred).
 */
export function classifyDifferences(base: RunResult, head: RunResult, newExample = false, hasTh = false,
  hasReplaced = false, hasList = false, hasBlock = false, hasTitle = false, hasOverline = false, hasDecoration = false,
  hasTable = false): ExpectedKind[] {
  const kinds: ExpectedKind[] = [];
  if (hasTitle && !newExample && rendersDifferently(base, head) && base.pdf !== null && head.pdf !== null &&
      !base.pdf.includes('/Title <') && head.pdf.includes('/Title <')) {
    kinds.push('title-written');
  }
  if (!newExample && onlyTagged(base, head)) kinds.push('tagged-pdf');
  if (hasTh && !newExample && base.exitCode === 0 && head.exitCode === 0 && base.pdf !== null && head.pdf !== null &&
      head.pdf.subarray(0, 5).toString('latin1') === '%PDF-') {
    kinds.push('th-default-centred');
  }
  if (newExample && base.exitCode === 3 && base.pdf === null &&
      head.exitCode === 0 && head.pdf !== null &&
      head.pdf.subarray(0, 5).toString('latin1') === '%PDF-') {
    kinds.push('new-example-rendered');
  }
  const rendered = base.exitCode === 0 && head.exitCode === 0 && base.pdf !== null && head.pdf !== null &&
    head.pdf.subarray(0, 5).toString('latin1') === '%PDF-' && !base.pdf.equals(head.pdf) &&
    withoutWrote(base.stderr) === withoutWrote(head.stderr);
  if (hasReplaced && !newExample && rendered) {
    kinds.push('inline-replaced-baseline');
  }
  if (hasOverline && !newExample && rendered) {
    kinds.push('overline-ascent');
  }
  if (hasDecoration && !newExample && rendered && shownText(base.pdf!) === shownText(head.pdf!)) {
    kinds.push('decoration-geometry');
  }
  if (hasTable && !newExample && rendered) {
    kinds.push('table-split-between-rows');
  }
  if (!newExample && (rendered || decoratedOverflow(base, head) || decoratedOverflow(head, base))) {
    kinds.push('orphans-widows-initial-2');
  }
  if (!newExample && rendersDifferently(base, head)) {
    if (hasList) kinds.push('list-default-margin');
    if (hasBlock) kinds.push('block-margin-collapse');
    kinds.push('ua-stylesheet');
  }
  if (!newExample && boldChainFailure(base, head)) kinds.push('ua-stylesheet');
  if (!newExample && (rendered || overflowChanged(base, head))) kinds.push('overflow-and-line-breaking');
  if (!newExample && (rendersDifferently(base, head) || refusalLifted(base, head) || boxBorderLayoutChanged(base, head))) kinds.push('block-box-model');
  if (!newExample && styleSynthesized(base, head)) kinds.push('synthesized-font-style');
  if (!newExample && (rendered || shapingRefusal(base, head))) kinds.push('text-kerning');
  if (kinds.length > 0 || base.exitCode !== head.exitCode || base.exitCode === 0 || base.pdf !== null || head.pdf !== null) {
    return kinds;
  }
  const baseLines = base.stderr.split('\n');
  const headLines = head.stderr.split('\n');
  if (baseLines.length === headLines.length && base.stderr !== head.stderr &&
      baseLines.every((line, i) => line === headLines[i] || (line.startsWith('Hint: ') && headLines[i].startsWith('Hint: ')))) {
    kinds.push('hint-reworded');
  }
  if (baseLines.some((line) => locationLine.test(line))) {
    return kinds;
  }
  const remaining = headLines.filter((line) => !locationLine.test(line));
  if (remaining.length === headLines.length || remaining.length !== baseLines.length) {
    return kinds;
  }
  if (remaining.every((line, i) => line === baseLines[i])) kinds.push('location-added');
  return kinds;
}

/** The expected kinds declared by "Parity-Expect: <kind>" trailers in a commit message. */
export function trailerKinds(message: string): ExpectedKind[] {
  const kinds: ExpectedKind[] = [];
  for (const line of message.split('\n')) {
    const match = /^Parity-Expect:\s*(\S+)\s*$/.exec(line);
    if (match !== null) {
      const kind = expectedKind(match[1]);
      if (!kinds.includes(kind)) {
        kinds.push(kind);
      }
    }
  }
  return kinds;
}

/** What fails the run: differences of no declared kind, and declared kinds never observed. */
export function failures(differences: readonly Difference[], expect: readonly ExpectedKind[]): { unexpected: Difference[]; unobserved: ExpectedKind[] } {
  return {
    unexpected: differences.filter((difference) => !kindsOf(difference).some((kind) => expect.includes(kind))),
    unobserved: expect.filter((kind) => !differences.some((difference) => kindsOf(difference).includes(kind))),
  };
}

/** The exit code of a finished process; a launch failure or a signal is an error, never a result. */
export function exitCodeOf(error: { code?: unknown; signal?: unknown } | null): number {
  if (error === null) {
    return 0;
  }
  if (typeof error.code === 'number' && (error.signal === null || error.signal === undefined)) {
    return error.code;
  }
  const cause = error.signal ? `signal ${String(error.signal)}` : `error ${String(error.code)}`;
  throw new Error(`the CLI did not run to completion (${cause})`);
}

function run(file: string, args: readonly string[], cwd: string): Promise<{ code: number; stderr: string }> {
  return new Promise((done, fail) => {
    execFile(file, args, { cwd, maxBuffer: 64 * 1024 * 1024, encoding: 'utf8' }, (error, _stdout, stderr) => {
      try {
        done({ code: exitCodeOf(error), stderr });
      } catch (failure) {
        fail(new Error(`${failure instanceof Error ? failure.message : String(failure)}: ${args.join(' ')}`));
      }
    });
  });
}

async function render(dotnet: string, cli: string, input: string, set: OptionSet, cwd: string): Promise<RunResult> {
  mkdirSync(cwd, { recursive: true });
  const output = join(cwd, 'out.pdf');
  rmSync(output, { force: true });
  // A relative output path keeps any diagnostic text identical between base and head.
  const result = await run(dotnet, [cli, input, 'out.pdf', '--overwrite', ...set.args], cwd);
  return { exitCode: result.code, stderr: result.stderr, pdf: existsSync(output) ? readFileSync(output) : null };
}

function buildCli(dotnet: string, source: string, output: string): string {
  execFileSync(
    dotnet,
    ['build', join(source, 'src', 'FactsPDF.Cli', 'FactsPDF.Cli.csproj'), '-c', 'Release', '-o', output, '-nologo', '-v', 'q'],
    { stdio: ['ignore', 'ignore', 'inherit'] },
  );
  return join(output, 'FactsPDF.Cli.dll');
}

async function pool<T>(items: readonly T[], jobs: number, work: (item: T) => Promise<void>): Promise<void> {
  let next = 0;
  const workers = Array.from({ length: Math.min(jobs, items.length) }, async () => {
    while (next < items.length) {
      await work(items[next++]);
    }
  });
  await Promise.all(workers);
}

/** Rejects a --work folder inside the repository, which the run would litter or clobber. */
export function workParent(repo: string, work: string): string {
  const parent = resolve(work);
  const real = (path: string) => (existsSync(path) ? realpathSync(path) : path);
  const inside = relative(real(resolve(repo)), real(parent));
  if (inside === '' || (inside !== '..' && !inside.startsWith(`..${sep}`) && !isAbsolute(inside))) {
    throw new Error(`--work must be outside the repository: ${parent}`);
  }
  return parent;
}

export async function checkParity(repo: string, options: ParityOptions): Promise<{ runs: number; report: string; exitCodes: Record<string, Record<string, number>>; differences: Difference[] }> {
  if (!existsSync(options.font)) {
    throw new Error(`font not found: ${options.font} (pass --font)`);
  }
  const baseCommit = execFileSync('git', ['rev-parse', '--verify', `${options.base}^{commit}`], { cwd: repo, encoding: 'utf8' }).trim();
  const parent = workParent(repo, options.work);
  mkdirSync(parent, { recursive: true });
  const work = mkdtempSync(join(parent, 'factspdf-parity-'));
  const tree = join(work, 'base-tree');
  let identical = false;
  execFileSync('git', ['worktree', 'prune'], { cwd: repo });
  execFileSync('git', ['worktree', 'add', '--detach', tree, baseCommit], { cwd: repo, stdio: 'ignore' });
  try {
    console.log(`parity: base ${baseCommit.slice(0, 12)} vs working tree`);
    const baseCli = buildCli(options.dotnet, tree, join(work, 'base-cli'));
    const headCli = buildCli(options.dotnet, repo, join(work, 'head-cli'));
    const images = join(work, 'images');
    execFileSync(options.python, [join(repo, 'scripts', 'png_fixtures.py'), '--output', images], { stdio: 'ignore' });

    const examples = readdirSync(join(repo, 'examples'))
      .filter((name) => name.endsWith('.html'))
      .sort();
    const sets = optionSets(repo, resolve(options.font), images);
    const baseExamples = new Set(readdirSync(join(tree, 'examples'))
      .filter((name) => name.endsWith('.html')));
    const removedExamples = [...baseExamples].filter((name) => !examples.includes(name));
    if (removedExamples.length !== 0) {
      throw new Error(`parity would lose existing examples: ${removedExamples.join(', ')}`);
    }
    const cases = examples.flatMap((example) => sets.map((set) => ({ example, set })));
    const differences: Difference[] = [];
    const exitCodes: Record<string, Record<string, number>> = {};
    await pool(cases, options.jobs, async ({ example, set }) => {
      const input = join(repo, 'examples', example);
      const id = `${example}.${set.name}`;
      const base = await render(options.dotnet, baseCli, input, set, join(work, 'runs', 'base', id));
      const head = await render(options.dotnet, headCli, input, set, join(work, 'runs', 'head', id));
      const tally = (exitCodes[set.name] ??= {});
      tally[head.exitCode] = (tally[head.exitCode] ?? 0) + 1;
      const reason = compareRuns(base, head);
      if (reason !== null) {
        const isNewExample = !baseExamples.has(example);
        const source = readFileSync(input, 'utf8');
        const kinds = classifyDifferences(base, head, isNewExample, /<th[\s>]/i.test(source), /<(img|svg)[\s>]/i.test(source),
          /<(ul|ol|menu)[\s>]/i.test(source),
          /<(div|section|article|header|footer|main|nav|aside|blockquote|figure|figcaption|address|dl|dt|dd|li|hr|table)[\s>]/i.test(source),
          /<title[\s>]/i.test(source), /\boverline\b/i.test(source),
          /\b(underline|line-through|overline)\b|<(a|u|s|del|ins|abbr)[\s>]/i.test(source), /<table[\s>]/i.test(source));
        const kind = kinds[0] ?? null;
        if (isNewExample && kind === null) {
          // A new fixture is not silently exempt from parity: report why
          // its expected old-error to real-PDF conversion was not classified.
          console.error(`unclassified new example ${example} [${set.name}]: ` +
            `base exit=${base.exitCode}, base PDF bytes=${base.pdf?.length ?? 'none'}, ` +
            `head exit=${head.exitCode}, head PDF prefix=${head.pdf?.subarray(0, 5).toString('latin1') ?? 'none'}, ` +
            `head stderr bytes=${head.stderr.length}`);
        }
        differences.push({ example, set: set.name, reason, kind, kinds });
      }
    });
    for (const set of sets) {
      if ((exitCodes[set.name]?.['0'] ?? 0) === 0) {
        throw new Error(`no example rendered with the ${set.name} option set, so it checks nothing`);
      }
    }
    differences.sort((a, b) => `${a.example}.${a.set}`.localeCompare(`${b.example}.${b.set}`));
    const report = JSON.stringify({ base: baseCommit, runs: cases.length, declared: options.expect, exitCodes, differences }, null, 2) + '\n';
    writeFileSync(join(work, 'parity.json'), report);
    writeFileSync(join(parent, 'parity.json'), report);
    identical = differences.length === 0;
    return { runs: cases.length, report: join(parent, 'parity.json'), exitCodes, differences };
  } finally {
    try {
      execFileSync('git', ['worktree', 'remove', '--force', tree], { cwd: repo, stdio: 'ignore' });
    } catch (error) {
      console.error(`parity: could not remove the worktree ${tree}: ${error instanceof Error ? error.message : String(error)}`);
    }
    if (identical) {
      // Only the subfolder this run created; keep it for inspection when anything differs.
      rmSync(work, { recursive: true, force: true });
    }
  }
}

if (import.meta.main) {
  const repo = resolve(import.meta.dirname, '..');
  try {
    const options = parseArguments(process.argv.slice(2));
    const expect = [...options.expect];
    if (options.expectFrom !== null) {
      // Only the commit's trailer block counts, as git parses it; --end-of-options keeps the ref a ref.
      const message = execFileSync('git', ['log', '-1', '--format=%(trailers:key=Parity-Expect)', '--end-of-options', options.expectFrom], { cwd: repo, encoding: 'utf8' });
      for (const kind of trailerKinds(message)) {
        if (!expect.includes(kind)) {
          expect.push(kind);
        }
      }
    }
    const { runs, report, exitCodes, differences } = await checkParity(repo, { ...options, expect });
    for (const [set, tally] of Object.entries(exitCodes)) {
      console.log(`parity: ${set} exit codes ${JSON.stringify(tally)}`);
    }
    for (const difference of differences) {
      const accepted = kindsOf(difference).find((kind) => expect.includes(kind));
      console.error(`${difference.example} [${difference.set}]: ${accepted ? `expected ${accepted}: ` : ''}${difference.reason}`);
    }
    const { unexpected, unobserved } = failures(differences, expect);
    for (const kind of unobserved) {
      console.error(`parity: expected difference ${kind} was declared but never observed`);
    }
    const expected = differences.length - unexpected.length;
    console.log(`parity: ${runs - differences.length}/${runs} runs identical, ${expected} expected (${expect.join(', ') || 'none declared'}), ${unexpected.length} unexpected (report: ${report})`);
    process.exit(unexpected.length === 0 && unobserved.length === 0 ? 0 : 1);
  } catch (error) {
    console.error(`parity: ${error instanceof Error ? error.message : String(error)}`);
    process.exit(2);
  }
}
