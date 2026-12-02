import { createRequire } from 'node:module';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { hash } from '../store.ts';
import { generateAtRuleCases } from './atrules.ts';
import { generateCssPropertyCases, type CssCasesStats, type GeneratedCase } from './css-cases.ts';
import { MAX_COMBINATIONS_PER_PROPERTY, MAX_VALUES_PER_ALTERNATIVE, type NotGeneratedItem } from './expand.ts';
import { loadPinnedScriptFonts } from './fonts.ts';
import { generateFunctionCases } from './functions.ts';
import { generateHtmlAndAttributeCases } from './html.ts';
import { generateScriptCases } from './scripts.ts';
import { generateSelectorCases } from './selectors.ts';

const require = createRequire(import.meta.url);

export interface FeatureMetadata {
  area: GeneratedCase['area'];
  kind: GeneratedCase['kind'];
  alternatives: Record<string, string[]>;
  legacyAliasOf?: string;
}

export interface GrammarManifest {
  versions: {
    webrefCss: string;
    webrefElements: string;
    htmlElementAttributes: string;
    cssTree: string;
  };
  scriptFonts: { script: string; packageName: string; packageVersion: string; fontFile: string }[];
  generatorHash: string;
  thinning: {
    maxValuesPerAlternative: number;
    maxCombinationsPerProperty: number;
    note: string;
  };
  counts: {
    total: number;
    byArea: Record<string, number>;
    cssStats: CssCasesStats;
    notGenerated: number;
  };
  notGenerated: NotGeneratedItem[];
  features: Record<string, FeatureMetadata>;
}

function readDepVersion(pkg: string): string {
  const pkgPath = join(import.meta.dirname, '..', 'node_modules', ...pkg.split('/'), 'package.json');
  return (JSON.parse(readFileSync(pkgPath, 'utf8')) as { version: string }).version;
}

function computeGeneratorHash(): string {
  const files = readdirSync(import.meta.dirname)
    .filter((file) => file.endsWith('.ts') && !file.endsWith('.test.ts'))
    .sort();
  const parts: (string | Uint8Array)[] = ['grammar-gen-v1'];
  for (const file of files) {
    parts.push(file, readFileSync(join(import.meta.dirname, file)));
  }
  const assetsDir = join(import.meta.dirname, 'assets');
  for (const asset of readdirSync(assetsDir).sort()) {
    parts.push(asset, readFileSync(join(assetsDir, asset)));
  }
  return hash(...parts);
}

export async function generateGrammarSuite(): Promise<{
  cases: GeneratedCase[];
  manifest: GrammarManifest;
}> {
  void require;
  const { spec } = await (async () => {
    const cssAll = require('@webref/css') as { listAll(): Promise<any> };
    return { spec: await cssAll.listAll() };
  })();

  const cssRes = await generateCssPropertyCases();
  const atRuleRes = generateAtRuleCases(spec);
  const selectorRes = generateSelectorCases(spec);
  const functionRes = generateFunctionCases(spec);
  const htmlRes = await generateHtmlAndAttributeCases();
  const scriptRes = generateScriptCases();

  const allCases: GeneratedCase[] = [
    ...cssRes.cases,
    ...atRuleRes.cases,
    ...selectorRes.cases,
    ...functionRes.cases,
    ...htmlRes.elementCases,
    ...htmlRes.attributeCases,
    ...scriptRes.cases,
  ].sort((a, b) => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0));

  const seen = new Set<string>();
  const byArea: Record<string, number> = {};
  const featureMeta = new Map<string, FeatureMetadata>();
  const propByName = new Map(cssRes.properties.map((p) => [p.name, p]));

  for (const item of allCases) {
    if (seen.has(item.name)) {
      throw new Error(`Duplicate generated case name: ${item.name}`);
    }
    seen.add(item.name);
    byArea[item.area] = (byArea[item.area] ?? 0) + 1;

    let meta = featureMeta.get(item.feature);
    if (!meta) {
      const legacyAliasOf = item.area === 'css' ? propByName.get(item.feature.slice(4))?.legacyAliasOf : undefined;
      meta = {
        area: item.area,
        kind: item.kind,
        alternatives: {},
        ...(legacyAliasOf ? { legacyAliasOf } : {}),
      };
      featureMeta.set(item.feature, meta);
    }
    (meta.alternatives[item.alternative] ??= []).push(item.name);
  }

  const features: Record<string, FeatureMetadata> = {};
  for (const key of [...featureMeta.keys()].sort()) {
    features[key] = featureMeta.get(key)!;
  }

  const notGenerated = [
    ...cssRes.notGenerated,
    ...atRuleRes.notGenerated,
    ...selectorRes.notGenerated,
    ...functionRes.notGenerated,
    ...htmlRes.notGenerated,
    ...scriptRes.notGenerated,
  ].sort((a, b) => (a.kind + a.name < b.kind + b.name ? -1 : a.kind + a.name > b.kind + b.name ? 1 : 0));

  const manifest: GrammarManifest = {
    versions: {
      webrefCss: readDepVersion('@webref/css'),
      webrefElements: readDepVersion('@webref/elements'),
      htmlElementAttributes: readDepVersion('html-element-attributes'),
      cssTree: readDepVersion('css-tree'),
    },
    scriptFonts: loadPinnedScriptFonts().map((font) => ({
      script: font.script,
      packageName: font.packageName,
      packageVersion: font.packageVersion,
      fontFile: font.fontFile,
    })),
    generatorHash: computeGeneratorHash(),
    thinning: {
      maxValuesPerAlternative: MAX_VALUES_PER_ALTERNATIVE,
      maxCombinationsPerProperty: MAX_COMBINATIONS_PER_PROPERTY,
      note: 'Combinations are capped uniformly per property while keeping every alternative and shared context intact.',
    },
    counts: {
      total: allCases.length,
      byArea,
      cssStats: cssRes.stats,
      notGenerated: notGenerated.length,
    },
    notGenerated,
    features,
  };

  return { cases: allCases, manifest };
}
