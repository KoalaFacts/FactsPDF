// Freezes downloaded public HTML templates into a corpus for tools/realworld-validate/run.ts: one self-contained
// source.html per document, with local and remote stylesheets inlined, scripts removed, images bound by name
// and every font family mapped to DejaVu for both renderers. The templates themselves stay out of the
// repository; only this script is checked in.
//
//   node tools/realworld-validate/freeze-templates.ts [corpus folder]
//
// The corpus folder (default artifacts/business-corpus/templates, relative to the repository) holds:
//   src/<owner>__<repository>/...   the downloaded repositories, read
//   selection.json                  optional: { "exclude": [[pattern, reason]], "category": [[pattern, name]] },
//                                   regular expressions tested against the path under src/; decide them from
//                                   file names only, before any conversion is run
//   remote-cache/                   downloads of remote stylesheets and images, written
//   docs/<id>/                      the frozen documents, replaced on every run
//   manifest.json, manifest-dev.json, manifest-holdout.json, selection.tsv   written
//
// What one document needs beyond these rules (a fallback font for a script DejaVu Serif lacks, a picture bound by
// hand) is changed in the manifest afterwards and said in that document's notes; a new run replaces it.
//
// A repository is put in the development or the holdout half by a hash of its name, so the split does not
// depend on what converts. Tune the engine on the development half only.
import { createHash } from 'node:crypto';
import { lookup, type LookupAddress } from 'node:dns';
import { existsSync, lstatSync, mkdirSync, readFileSync, readdirSync, realpathSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { request as httpRequest } from 'node:http';
import { request as httpsRequest } from 'node:https';
import { BlockList, isIP, type LookupFunction } from 'node:net';
import { basename, dirname, extname, isAbsolute, join, relative, resolve, sep } from 'node:path';
import { deflateSync, crc32 } from 'node:zlib';

const root = resolve(import.meta.dirname, '../..');
const CORPUS_REL = (process.argv[2] ?? 'artifacts/business-corpus/templates').replaceAll('\\', '/').replace(/\/$/, '');
const here = resolve(root, CORPUS_REL);
const src = join(here, 'src');
const docs = join(here, 'docs');
const cache = join(here, 'remote-cache');
const FONT_DIR = 'tools/compat-render/node_modules/dejavu-fonts-ttf/ttf/';
if (!existsSync(src)) throw new Error(`${CORPUS_REL}/src does not exist: download the template repositories there first.`);

type Rule = [pattern: string, value: string];
const selection: { exclude?: Rule[]; category?: Rule[] } = existsSync(join(here, 'selection.json'))
  ? JSON.parse(readFileSync(join(here, 'selection.json'), 'utf8')) : {};
const rules = (list: Rule[] | undefined, flags: string): [RegExp, string][] => (list ?? []).map(([pattern, value]) => [new RegExp(pattern, flags), value]);
const EXCLUDE: [RegExp, string][] = [
  ...rules(selection.exclude, ''),
  [/\/(book|poster|ticket|brochure|restaurantmenu|resume)[./]/i, 'not a business document type in the target population'],
  [/USLetter/, 'duplicate of the A4 variant'],
];
const CATEGORY: [RegExp, string][] = [
  ...rules(selection.category, 'i'),
  [/statement|payslip|salary/i, 'statement'],
  [/contract|agreement|nda|vertrag|kuendigung|tenancy|work-for-hire/i, 'contract'],
  [/report|proposal|brief|dashboard|catalog|fieldbook|TP53|zeugnis|antrag/i, 'report'],
  [/letter|mahnung|beschwerde|bewerbung/i, 'letter'],
];

function walk(dir: string, out: string[] = []): string[] {
  for (const name of readdirSync(dir)) {
    if (name === '.git' || name === 'node_modules') continue;
    const path = join(dir, name);
    // A link could lead out of the downloaded repository.
    const entry = lstatSync(path);
    if (entry.isSymbolicLink()) continue;
    if (entry.isDirectory()) walk(path, out);
    else if (/\.html?$/i.test(name)) out.push(path);
  }
  return out;
}
const sha = (data: string | Uint8Array) => createHash('sha256').update(data).digest('hex');
// Removes every match, again until none is left: taking one out can join the pieces of another.
function withoutAll(text: string, pattern: RegExp): string {
  for (let before = ''; before !== text;) { before = text; text = text.replace(pattern, ''); }
  return text;
}
// Removes every match, again until none is left: taking one out can join the pieces of another.
function withoutAll(text: string, pattern: RegExp, removed?: () => void): string {
  for (let before = ''; before !== text;) {
    before = text;
    text = text.replace(pattern, () => { removed?.(); return ''; });
  }
  return text;
}
// Script elements, then the start tags left over, which have no end.
function withoutScripts(html: string, removed: () => void): string {
  for (let before = ''; before !== html;) {
    before = html;
    html = withoutAll(html, /<script\b[\s\S]*?<\/script\b[^>]*>/gi, removed);
    html = withoutAll(html, /<script\b[^>]*>/gi);
  }
  return html;
}
const isRemote = (url: string) => /^(https?:)?\/\//i.test(url);

// The templates are downloaded, so what they name is not trusted: a local reference is read only from inside
// the template's own repository folder, and a remote one only from a public http(s) address.
function localFile(docDir: string, repoDir: string, reference: string): string | null {
  let target: string;
  try { target = decodeURIComponent(reference.split(/[?#]/)[0]); } catch { return null; }
  if (target === '' || target.includes('\\') || target.includes('\0') || target.startsWith('//') || /^[a-z]:/i.test(target) || isAbsolute(target)) return null;
  const file = resolve(docDir, target);
  if (!existsSync(file) || !statSync(file).isFile()) return null;
  const real = realpathSync(file);
  return real.startsWith(realpathSync(repoDir) + sep) ? real : null;
}
// Compared as numbers, and closed by default: an IPv6 address counts as public only inside global unicast, so
// the IPv4-mapped, translated and tunnelled forms of an inside address do not pass.
const inside4 = new BlockList();
for (const [net, bits] of [['0.0.0.0', 8], ['10.0.0.0', 8], ['100.64.0.0', 10], ['127.0.0.0', 8], ['169.254.0.0', 16], ['172.16.0.0', 12],
  ['192.0.0.0', 24], ['192.0.2.0', 24], ['192.168.0.0', 16], ['198.18.0.0', 15], ['198.51.100.0', 24], ['203.0.113.0', 24], ['224.0.0.0', 3]] as const)
  inside4.addSubnet(net, bits, 'ipv4');
const global6 = new BlockList();
global6.addSubnet('2000::', 3, 'ipv6');
const inside6 = new BlockList();
for (const [net, bits] of [['2001::', 23], ['2001:db8::', 32], ['2002::', 16]] as const) inside6.addSubnet(net, bits, 'ipv6');
function publicAddress(address: string): boolean {
  const family = isIP(address);
  if (family === 4) return !inside4.check(address, 'ipv4');
  return family === 6 && global6.check(address, 'ipv6') && !inside6.check(address, 'ipv6');
}
function publicUrl(url: string): URL | null {
  if (/[\s<>"'\\]/.test(url)) return null;
  let parsed: URL;
  try { parsed = new URL(url); } catch { return null; }
  if (parsed.protocol !== 'https:' && parsed.protocol !== 'http:' || parsed.username || parsed.password) return null;
  // No name is looked up for an address written out, so it is checked here.
  const host = parsed.hostname.replace(/^\[|\]$/g, '');
  return isIP(host) && !publicAddress(host) ? null : parsed;
}
// The check is made where the connection is: the socket gets only addresses that passed, so a name that
// resolves differently a moment later changes nothing.
const guardedLookup: LookupFunction = (hostname, options, callback) => {
  lookup(hostname, { ...options, all: true }, (error, found) => {
    const addresses = found as LookupAddress[] | undefined;
    if (error || !addresses || addresses.length === 0 || !addresses.every((entry) => publicAddress(entry.address)))
      return callback(error ?? new Error('not a public address'), '', 0);
    if (options.all) (callback as (error: null, addresses: LookupAddress[]) => void)(null, addresses);
    else callback(null, addresses[0].address, addresses[0].family);
  });
};
function request(url: URL): Promise<{ status: number; location: string | null; body: Buffer }> {
  return new Promise((done, fail) => {
    const call = (url.protocol === 'https:' ? httpsRequest : httpRequest)(url,
      { lookup: guardedLookup, headers: { 'user-agent': 'corpus-fetch' }, timeout: 20000 }, (response) => {
        const chunks: Buffer[] = [];
        let size = 0;
        response.on('data', (chunk: Buffer) => { size += chunk.length; if (size > 8_000_000) call.destroy(new Error('too large')); else chunks.push(chunk); });
        response.on('end', () => done({ status: response.statusCode ?? 0, location: response.headers.location ?? null, body: Buffer.concat(chunks) }));
        response.on('error', fail);
      });
    call.on('timeout', () => call.destroy(new Error('timeout')));
    call.on('error', fail);
    call.end();
  });
}
async function fetchCached(url: string): Promise<Buffer | null> {
  const full = url.startsWith('//') ? 'https:' + url : url;
  mkdirSync(cache, { recursive: true });
  let first: URL;
  try { first = new URL(full); } catch { return null; }
  const file = join(cache, sha(full).slice(0, 24) + (/^\.[a-z0-9]{1,5}$/i.test(extname(first.pathname)) ? extname(first.pathname) : '.bin'));
  if (existsSync(file)) return readFileSync(file);
  if (existsSync(file + '.fail')) return null;
  try {
    // Every hop is checked: a redirect must not lead to an address inside the network either.
    let next = full;
    let bytes: Buffer | null = null;
    for (let hop = 0; hop < 5 && bytes === null; hop++) {
      const checked = publicUrl(next);
      if (!checked) throw new Error('not a public http(s) address');
      const response = await request(checked);
      if (response.status >= 300 && response.status < 400 && response.location) next = new URL(response.location, checked).href;
      else if (response.status >= 200 && response.status < 300) bytes = response.body;
      else throw new Error(String(response.status));
    }
    if (!bytes) throw new Error('too many redirects');
    writeFileSync(file, bytes);
    return bytes;
  } catch (error) {
    writeFileSync(file + '.fail', String(error));
    return null;
  }
}
function fontClass(name: string): 'serif' | 'mono' | 'sans' {
  if (/mono|courier|consol|menlo|monaco|fixed|typewriter/i.test(name)) return 'mono';
  if (/times|georgia|garamond|cambria|palatino|serif|book|baskerville|didot|bodoni|merriweather|playfair|lora|crimson|caslon|minion/i.test(name) && !/sans/i.test(name)) return 'serif';
  return 'sans';
}
const FACES = {
  sans: ['DejaVuSans.ttf', 'DejaVuSans-Bold.ttf', 'DejaVuSans-Oblique.ttf', 'DejaVuSans-BoldOblique.ttf'],
  serif: ['DejaVuSerif.ttf', 'DejaVuSerif-Bold.ttf', 'DejaVuSerif-Italic.ttf', 'DejaVuSerif-BoldItalic.ttf'],
  mono: ['DejaVuSansMono.ttf', 'DejaVuSansMono-Bold.ttf', 'DejaVuSansMono-Oblique.ttf', 'DejaVuSansMono-BoldOblique.ttf'],
};
const GENERIC = new Set(['serif', 'sans-serif', 'monospace', 'cursive', 'fantasy', 'system-ui', 'math', 'inherit', 'initial', 'unset', 'revert', 'ui-sans-serif', 'ui-serif', 'ui-monospace', 'emoji']);

if (existsSync(docs)) rmSync(docs, { recursive: true });
mkdirSync(docs, { recursive: true });
type Binding = { kind: string; name: string; path: string; cli?: boolean };
type Case = {
  id: string; title: string; category: string; split: string; source: string; description: string; sourceSha256: string;
  fonts: { family: string; path: string; weight: number; style: string }[]; defaultFontRoles: boolean; cliArgs: string[];
  referenceCss: string; bindings: Binding[]; notes: string; families: string[];
};
const cases: Case[] = [];
const log: string[] = [];
const usedIds = new Set<string>();

for (const path of walk(src).sort()) {
  const rel = relative(src, path).replaceAll('\\', '/');
  const excluded = EXCLUDE.find(([pattern]) => pattern.test(rel));
  if (excluded) { log.push(`EXCLUDED\t${rel}\t${excluded[1]}`); continue; }
  let html = readFileSync(path, 'utf8');
  if (/\{\{|\{%|<\?php|@Model\.|<%=/.test(html)) { log.push(`EXCLUDED\t${rel}\tunrendered template placeholders`); continue; }
  const repo = rel.split('/')[0];
  const notes: string[] = [];
  const docDir = realpathSync(dirname(path));
  const repoDir = join(src, repo);

  html = withoutScripts(html, () => notes.push('script removed'));

  // Stylesheets: inline local and remote ones; drop web-font services (fonts are mapped to DejaVu on both sides).
  const links = [...html.matchAll(/<link\b[^>]*>/gi)].map((m) => m[0]);
  for (const tag of links) {
    const href = /href\s*=\s*["']?([^"'\s>]+)/i.exec(tag)?.[1];
    const isSheet = /rel\s*=\s*["']?stylesheet/i.test(tag);
    if (!isSheet || !href) { if (/rel\s*=\s*["']?(preconnect|preload|icon|shortcut icon|dns-prefetch|manifest|apple-touch-icon)/i.test(tag)) html = html.replace(tag, ''); continue; }
    if (/fonts\.googleapis|fonts\.bunny|use\.typekit|font-awesome|fontawesome|use\.fontawesome/i.test(href)) { html = html.replace(tag, ''); notes.push(`font service link removed: ${href}`); continue; }
    let css: string | null = null;
    let cssDir: string | null = null;
    if (isRemote(href)) { css = (await fetchCached(href))?.toString('utf8') ?? null; }
    else {
      const file = localFile(docDir, repoDir, href);
      if (file) { css = readFileSync(file, 'utf8'); cssDir = dirname(file); }
    }
    if (css === null) { html = html.replace(tag, ''); notes.push(`stylesheet unavailable, link removed: ${href}`); continue; }
    if (cssDir && cssDir !== docDir) {
      css = css.replace(/url\(\s*(['"]?)([^'")]+)\1\s*\)/g, (whole, _q, target) => (isRemote(target) || target.startsWith('data:')) ? whole
        : `url("${relative(docDir, resolve(cssDir!, target.split(/[?#]/)[0])).replaceAll('\\', '/')}")`);
    }
    css = css.replace(/@import\s+(url\()?\s*["']?[^"');]*fonts\.googleapis[^;]*;/gi, '');
    html = html.replace(tag, () => `<style>\n/* inlined from ${href} */\n${css!.replaceAll('</style', '<\\/style')}\n</style>`);
    notes.push(`stylesheet inlined: ${href}`);
  }
  html = html.replace(/@import\s+(url\()?\s*["']?[^"');]*fonts\.googleapis[^;]*;/gi, () => { notes.push('font service import removed'); return ''; });

  const visible = html.replace(/<(style|head|title)\b[\s\S]*?<\/\1>/gi, ' ').replace(/<[^>]+>/g, ' ').replace(/&\w+;/g, ' ');
  const words = visible.split(/\s+/).filter((w) => /\w/.test(w)).length;
  if (words < 12) { log.push(`EXCLUDED\t${rel}\tfewer than 12 visible words (${words})`); continue; }

  let id = (repo.split('__')[1] + '-' + basename(path).replace(/\.html?$/i, '').replace(/\.A4$/, '')).toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 60);
  while (usedIds.has(id)) id += '-x';
  usedIds.add(id);
  const out = join(docs, id);
  mkdirSync(out, { recursive: true });

  // Images and other url() resources: copy next to the document under a bare name and bind raster images.
  const bindings: Binding[] = [];
  const names = new Map<string, string>();
  async function bind(target: string): Promise<string> {
    if (target.startsWith('data:') || target.startsWith('#') || target === '') return target;
    if (names.has(target)) return names.get(target)!;
    let bytes: Buffer | null = null;
    let ext = '';
    if (isRemote(target)) { bytes = await fetchCached(target); try { ext = extname(new URL(target.startsWith('//') ? 'https:' + target : target).pathname); } catch { ext = ''; } }
    else {
      const file = localFile(docDir, repoDir, target);
      if (file) { bytes = readFileSync(file); ext = extname(file); }
    }
    ext = ext.toLowerCase();
    // A dead link or missing file is part of the frozen document: both sides get the same grey placeholder.
    if (!bytes && !/\.(ttf|otf|woff2?|css)$/.test(ext)) { bytes = placeholderPng(); ext = '.png'; notes.push(`resource unavailable, placeholder image used: ${target}`); }
    // The address does not always name the format: go by the content.
    if (bytes) { const sniffed = sniff(bytes); if (sniffed) ext = sniffed; }
    const name = `res-${names.size + 1}${ext || '.bin'}`;
    names.set(target, name);
    if (!bytes) { notes.push(`resource unavailable: ${target}`); return name; }
    writeFileSync(join(out, name), bytes);
    const kind = /\.(png|jpe?g|svg)$/.test(ext) ? 'image' : /\.(ttf|otf|woff2?)$/.test(ext) ? 'fontResource' : null;
    if (kind === 'image') bindings.push({ kind, name, path: `${CORPUS_REL}/docs/${id}/${name}` });
    else if (kind === 'fontResource') notes.push(`web font not bound (mapped to DejaVu): ${target}`);
    else { bindings.push({ kind: 'image', name, path: `${CORPUS_REL}/docs/${id}/${name}`, cli: false }); notes.push(`image format ${ext || '?'} cannot be supplied to the CLI: ${target}`); }
    return name;
  }
  // src in double quotes, single quotes or without quotes.
  const imgSrc = /(<img\b[^>]*?\ssrc\s*=\s*)(?:"([^"]*)"|'([^']*)'|([^\s"'>]+))/gi;
  const sources = new Map<string, string>();
  for (const m of html.matchAll(imgSrc)) { const target = m[2] ?? m[3] ?? m[4]; if (!sources.has(target)) sources.set(target, await bind(target)); }
  html = html.replace(imgSrc, (_all, head, a, b, c) => `${head}"${sources.get(a ?? b ?? c)}"`);
  // @font-face rules are dropped on both sides: every family is mapped to DejaVu below.
  html = html.replace(/@font-face\s*\{[^}]*\}/gi, () => { notes.push('@font-face removed'); return ''; });
  const urls = [...html.matchAll(/url\(\s*(['"]?)([^'")]+)\1\s*\)/g)].map((m) => m[2]);
  for (const target of new Set(urls)) { if (target.startsWith('data:')) continue; const name = await bind(target); html = html.replaceAll(target, name); }

  // Fonts: every named family becomes DejaVu Sans, Serif or Mono for both renderers.
  const families = new Set<string>();
  for (const m of html.matchAll(/font(?:-family)?\s*:\s*([^;}"<]+)/gi)) {
    for (const part of m[1].split(',')) {
      const name = part.trim().replace(/!important/i, '').trim().replace(/^['"]|['"]$/g, '').replace(/&quot;/g, '').trim();
      const last = name.split(/\s+/).slice(m[0].toLowerCase().startsWith('font-family') ? 0 : -1).join(' ');
      if (m[0].toLowerCase().startsWith('font-family')) { if (name && !GENERIC.has(name.toLowerCase()) && !/^var\(|^-apple|^BlinkMac/i.test(name) && /^[\w .-]+$/.test(name)) families.add(name); }
      else if (/^[A-Z][\w .-]+$/.test(last) && !GENERIC.has(last.toLowerCase())) families.add(last);
    }
  }
  for (const m of html.matchAll(/face\s*=\s*["']([^"']+)["']/gi)) for (const part of m[1].split(',')) if (part.trim() && !GENERIC.has(part.trim().toLowerCase())) families.add(part.trim());
  for (const m of html.matchAll(/font-family\s*:\s*([^;}"<]+)/gi)) {
    // Shorthand `font:` family lists are caught above only by their last word; take quoted names too.
    for (const q of m[1].matchAll(/['"]([^'"]+)['"]/g)) families.add(q[1]);
  }
  for (const m of html.matchAll(/font\s*:\s*[^;}"<]*?(?:px|pt|em|rem|%)(?:\/[\w.%]+)?\s+([^;}"<]+)/gi)) {
    for (const part of m[1].split(',')) { const name = part.replace(/!important/i, '').trim().replace(/^['"]|['"]$/g, '').replace(/&quot;/g, '').trim(); if (name && !GENERIC.has(name.toLowerCase()) && /^[\w .-]+$/.test(name)) families.add(name); }
  }
  const fonts = (['serif', 'sans', 'mono'] as const).flatMap((cls) => FACES[cls].map((file, index) => ({
    family: cls === 'serif' ? 'DejaVu Serif' : cls === 'sans' ? 'DejaVu Sans' : 'DejaVu Sans Mono',
    path: FONT_DIR + file, weight: index % 2 ? 700 : 400, style: index >= 2 ? 'italic' : 'normal',
  })));
  // The default chain is DejaVu Sans first? No: browsers default to serif, so serif leads (first regular face wins).
  const cliArgs = ['--subset-fonts', '--strict', 'false', '--font-generic', 'serif=DejaVu Serif', '--font-generic', 'sans-serif=DejaVu Sans',
    '--font-generic', 'monospace=DejaVu Sans Mono', '--font-generic', 'system-ui=DejaVu Sans'];
  const aliasCss: string[] = [];
  // The CLI takes at most 32 registered fonts: 12 DejaVu faces plus five aliased families, the most used ones first.
  const uses = (f: string) => html.split(f).length - 1;
  // The reference has no such limit and resolves a name it does not know to DejaVu Serif, so its CSS
  // aliases every family; the CLI skips the names past its five.
  [...families].filter((f) => !/^DejaVu/i.test(f)).sort((x, y) => uses(y) - uses(x)).forEach((family, rank) => {
    const cls = fontClass(family);
    FACES[cls].forEach((file, index) => {
      if (rank < 5) cliArgs.push('--font-family', `${family}=${FONT_DIR}${file}`);
      const dejavu = cls === 'serif' ? 'DejaVu Serif' : cls === 'sans' ? 'DejaVu Sans' : 'DejaVu Sans Mono';
      if (index === 0) aliasCss.push(`/* ${family} -> ${dejavu} */`);
      aliasCss.push(`@font-face { font-family: "${family.replaceAll('"', '')}"; src: local("${dejavu}${['', ' Bold', cls === 'serif' ? ' Italic' : ' Oblique', cls === 'serif' ? ' Bold Italic' : ' Bold Oblique'][index]}"); font-weight: ${index % 2 ? 700 : 400}; font-style: ${index >= 2 ? 'italic' : 'normal'}; }`);
    });
  });

  // Once more on what is written: the steps above take tags out and put stylesheets in, either of which
  // could leave a script where there was none.
  html = withoutScripts(html, () => notes.push('script removed'));
  writeFileSync(join(out, 'source.html'), html);
  const category = CATEGORY.find(([pattern]) => pattern.test(rel))?.[1] ?? 'invoice';
  const split = parseInt(sha(repo).slice(0, 2), 16) % 2 === 0 ? 'holdout' : 'dev';
  cases.push({
    id, title: rel, category, split, source: `${CORPUS_REL}/docs/${id}/source.html`,
    description: `Public template ${rel}, frozen by freeze-templates.ts.`, sourceSha256: sha(html),
    fonts, defaultFontRoles: true, cliArgs, referenceCss: aliasCss.join('\n'), bindings, notes: notes.join('; '), families: [...families],
  });
  log.push(`INCLUDED\t${split}\t${category}\t${id}\t${rel}\t${words} words\t${notes.length} notes`);
}

// What the two renderers do with font names differs, so the manifest evens it out. One rule for every
// document; none is looked at.
const frozen = (c: Case) => readFileSync(join(docs, c.id, 'source.html'), 'utf8');
const ttf = FONT_DIR;
{
  // A font-family list that starts with a double-quoted name: the scan above misses it in a style element.
  const kinds = {
    sans: { local: 'DejaVu Sans', files: FACES.sans, names: ['', ' Bold', ' Oblique', ' Bold Oblique'] },
    serif: { local: 'DejaVu Serif', files: FACES.serif, names: ['', ' Bold', ' Italic', ' Bold Italic'] },
    mono: { local: 'DejaVu Sans Mono', files: FACES.mono, names: ['', ' Bold', ' Oblique', ' Bold Oblique'] },
  };
  for (const c of cases) {
    const html = withoutAll(frozen(c), /<[^>]+style\s*=\s*"[^"]*"/g);
    const have = new Set(c.families.map((f) => f.toLowerCase()));
    const aliased = c.cliArgs.filter((a) => /=.*\.ttf$/.test(a)).length / 4;
    let room = 5 - aliased;
    for (const m of html.matchAll(/font-family\s*:\s*([^;}<]+)/gi)) {
      const list = m[1].split(',').map((p) => p.replace(/!important/i, '').trim());
      const kind = list.some((p) => /^monospace$/i.test(p)) ? kinds.mono : list.some((p) => /^serif$/i.test(p)) ? kinds.serif : kinds.sans;
      for (const part of list) {
        const q = /^"([\w .-]+)"$/.exec(part);
        if (!q || have.has(q[1].toLowerCase()) || /^DejaVu/i.test(q[1]) || room <= 0) continue;
        have.add(q[1].toLowerCase()); room--;
        c.families = [...c.families, q[1]];
        for (const file of kind.files) c.cliArgs.push('--font-family', `${q[1]}=${ttf}${file}`);
        c.referenceCss = [c.referenceCss, `/* ${q[1]} -> ${kind.local} */`, ...kind.names.map((n, i) =>
          `@font-face { font-family: "${q[1]}"; src: local("${kind.local}${n}"); font-weight: ${i % 2 ? 700 : 400}; font-style: ${i > 1 ? 'italic' : 'normal'}; }`)].filter(Boolean).join('\n');
      }
    }
  }
}
{
  // The reference Chrome (Playwright container) draws every family it cannot resolve, system-ui and
  // -apple-system included, in DejaVu Serif and stops reading the list there. The CLI skips unknown names,
  // so the manifest tells it the same: system-ui is DejaVu Serif, and the two system names are aliased to it.
  const serif = FACES.serif;
  for (const c of cases) {
    const args = c.cliArgs;
    for (let i = 0; i < args.length; i++) if (args[i] === 'system-ui=DejaVu Sans') { args[i] = 'system-ui=DejaVu Serif'; }
    const html = frozen(c);
    for (const name of ['-apple-system', 'BlinkMacSystemFont']) {
      if (!html.includes(name) || args.some((a) => a.startsWith(name + '='))) continue;
      // At most five aliased families fit beside the twelve DejaVu faces: the last one gives way.
      while (args.filter((a) => /=.*\.ttf$/.test(a)).length / 4 >= 5) {
        const last = args.findLastIndex((a) => /=.*\.ttf$/.test(a));
        const family = args[last].split('=')[0];
        for (let i = args.length - 1; i > 0; i--) if (args[i]?.startsWith(family + '=') && args[i - 1] === '--font-family') { args.splice(i - 1, 2); i--; }
        c.families = c.families.filter((f) => f !== family);
      }
      for (const file of serif) args.push('--font-family', `${name}=${ttf}${file}`);
    }
  }
}
{
  // The limit of five aliased families does not hold for the reference: its CSS aliases every named family
  // to the DejaVu face of its class, or a list led by a sixth name would print serif in Chrome and sans-serif
  // in the CLI. The names the CLI skips fall through to the next name or generic of the same list.
  const GENERIC_NAME = /^(serif|sans-serif|monospace|cursive|fantasy|system-ui|math|inherit|initial|unset|revert|ui-sans-serif|ui-serif|ui-monospace|emoji)$/i;
  const local = { sans: 'DejaVu Sans', serif: 'DejaVu Serif', mono: 'DejaVu Sans Mono' };
  for (const c of cases) {
    const html = frozen(c);
    const names = new Set<string>();
    for (const m of html.matchAll(/font-family\s*:\s*([^;}<]+)/gi)) {
      for (const part of m[1].split(',')) {
        const name = part.replace(/!important/i, '').trim().replace(/^['"]|['"]$/g, '').replace(/&quot;/g, '').trim();
        if (name && /^[\w .-]+$/.test(name) && !GENERIC_NAME.test(name) && !/^DejaVu/i.test(name) && !/^(-apple-system|BlinkMacSystemFont)$/i.test(name)) names.add(name);
      }
    }
    const css: string[] = c.referenceCss ? [c.referenceCss] : [];
    let changed = false;
    for (const name of names) {
      if (c.referenceCss.includes(`font-family: "${name}"`)) continue;
      const cls = fontClass(name);
      const slant = cls === 'serif' ? 'Italic' : 'Oblique';
      css.push(`/* ${name} -> ${local[cls]} (reference only) */`, ...['', ' Bold', ` ${slant}`, ` Bold ${slant}`].map((suffix, i) =>
        `@font-face { font-family: "${name}"; src: local("${local[cls]}${suffix}"); font-weight: ${i % 2 ? 700 : 400}; font-style: ${i > 1 ? 'italic' : 'normal'}; }`));
      changed = true;
    }
    if (changed) { c.referenceCss = css.join('\n'); }
  }
}
{
  // The two system names keep no alias in the reference CSS: Chrome resolves them itself, to the serif face
  // the CLI was given for them above.
  for (const c of cases) {
    if (!c.referenceCss) continue;
    const kept = c.referenceCss.split('\n').filter((line) =>
      !/^\/\* (-apple-system|BlinkMacSystemFont) -> /.test(line) && !/font-family: "(-apple-system|BlinkMacSystemFont)"/.test(line));
    const next = kept.join('\n');
    if (next !== c.referenceCss) c.referenceCss = next;
  }
}

const manifest = (kind: string, split: string | null) => ({
  schemaVersion: 1, kind, name: `Public business templates${split ? ' (' + split + ')' : ''}`,
  description: 'Public HTML business-document templates downloaded from GitHub and frozen by freeze-templates.ts. Split by repository hash before any conversion.',
  cases: cases.filter((c) => !split || c.split === split),
});
writeFileSync(join(here, 'manifest.json'), JSON.stringify(manifest('public-real-sample', null), null, 1));
writeFileSync(join(here, 'manifest-dev.json'), JSON.stringify(manifest('public-real-sample', 'dev'), null, 1));
writeFileSync(join(here, 'manifest-holdout.json'), JSON.stringify(manifest('public-real-sample', 'holdout'), null, 1));
writeFileSync(join(here, 'selection.tsv'), log.join('\n') + '\n');
const count = (split: string) => cases.filter((c) => c.split === split).length;
console.log(`${cases.length} documents: dev ${count('dev')}, holdout ${count('holdout')}`);
const byCat: Record<string, number> = {};
for (const c of cases) byCat[`${c.split}/${c.category}`] = (byCat[`${c.split}/${c.category}`] ?? 0) + 1;
console.log(byCat);
console.log(log.filter((l) => l.startsWith('EXCLUDED')).join('\n'));

function sniff(bytes: Buffer): string | null {
  if (bytes.length > 8 && bytes[0] === 0x89 && bytes.toString('latin1', 1, 4) === 'PNG') return '.png';
  if (bytes.length > 3 && bytes[0] === 0xff && bytes[1] === 0xd8) return '.jpg';
  if (bytes.toString('latin1', 0, 4) === 'GIF8') return '.gif';
  if (bytes.toString('latin1', 0, 4) === 'RIFF' && bytes.toString('latin1', 8, 12) === 'WEBP') return '.webp';
  return null;
}

// A 120x40 opaque grey PNG.
function placeholderPng(): Buffer {
  const w = 120, h = 40;
  const raw = Buffer.alloc((w * 3 + 1) * h, 0xcc);
  for (let y = 0; y < h; y++) raw[y * (w * 3 + 1)] = 0;
  const chunk = (type: string, data: Buffer) => { const len = Buffer.alloc(4); len.writeUInt32BE(data.length); const body = Buffer.concat([Buffer.from(type, 'latin1'), data]); const crc = Buffer.alloc(4); crc.writeUInt32BE(crc32(body) >>> 0); return Buffer.concat([len, body, crc]); };
  const head = Buffer.alloc(13); head.writeUInt32BE(w, 0); head.writeUInt32BE(h, 4); head[8] = 8; head[9] = 2;
  return Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', head), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}
