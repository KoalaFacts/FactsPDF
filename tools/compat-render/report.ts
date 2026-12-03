import { existsSync, mkdirSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';

export const REPORT_SCHEMA_VERSION = 2;

export type FeatureStatus = 'full' | 'partial' | 'none' | 'unverified' | 'no-effect';
export type Outcome = 'same' | 'differs' | 'refused' | 'crash' | 'timeout' | 'no judge';

export interface Verdict {
  outcome: Outcome;
  code?: string;
  message?: string;
  inert?: true;
  ignored?: true;
  blocked?: string;
}

export interface NotGeneratedItem {
  kind: 'property' | 'atrule' | 'selector' | 'function' | 'element' | 'script';
  name: string;
  reason: string;
}

export interface GrammarFeatureMetadata {
  area: 'css' | 'atrule' | 'selector' | 'function' | 'html' | 'attr' | 'script';
  kind: 'property' | 'atrule' | 'selector' | 'function' | 'element' | 'attribute' | 'script';
  alternatives: Record<string, string[]>;
  legacyAliasOf?: string;
}

export interface GrammarManifestInput {
  environment: { chromium: string; pdfjs: string; comparator: string; fonts: string };
  versions: Record<string, string>;
  scriptFonts?: { script: string; packageName: string; packageVersion: string; fontFile: string }[];
  generatorHash: string;
  thinning: { maxValuesPerAlternative: number; maxCombinationsPerProperty: number; note: string };
  counts: {
    total: number;
    byArea: Record<string, number>;
    cssStats: {
      homeOwn: number;
      homeGeneric: number;
      contexts: number;
      total: number;
      properties: number;
      notGenerated: number;
    };
    notGenerated: number;
  };
  notGenerated: NotGeneratedItem[];
  features: Record<string, GrammarFeatureMetadata>;
}

export interface WptManifestInput {
  environment: { chromium: string; pdfjs: string; comparator: string; fonts: string };
  wptCommit: string;
  importerHash: string;
  counts: {
    discovered: number;
    imported: number;
    skippedSupport: number;
    excludedTotal: number;
    byKind: Record<'reftest' | 'print-reftest' | 'visual', number>;
    bySpec: Record<string, { total: number; reftest: number; 'print-reftest': number; visual: number }>;
  };
  excluded: Record<string, number>;
  byFeature: Record<string, string[]>;
  printReftests: string[];
  visualTests: string[];
}

export interface ProductItem {
  id: string;
  group: 'runtime' | 'pdf';
  name: string;
  nameZh: string;
  status: 'full' | 'partial' | 'none' | 'unknown' | 'na';
  tests: string[];
  workflow?: string;
}

export interface ProductCatalog {
  schemaVersion: number;
  items: ProductItem[];
}

export interface ProjectCasesSummary {
  uncounted: true;
  rows: number;
  cases: number;
  knownGaps: number;
}

export interface DifferMeta {
  case: string;
  key: string;
  chromePages: number;
  factspdfPages: number;
}

export interface AlternativeReport {
  id: string;
  generic: boolean;
  supported: boolean;
  total: number;
  counted: number;
  inert: number;
  same: number;
  differs: number;
  refused: number;
  blocked: number;
  passRate: number | null;
}

export interface RefusalGroup {
  code: string;
  message: string;
  count: number;
  samples: string[];
}

export interface DifferSample {
  case: string;
  key: string;
  inert: boolean;
  ignored: boolean;
  blocked?: string;
  pages?: { chrome: number; factspdf: number };
}

export interface WptFailureSample {
  case: string;
  relPath: string;
  outcome: Outcome;
  code?: string;
  url: string;
  inert: boolean;
}

export interface FeatureReport {
  id: string;
  name: string;
  area: string;
  kind: string;
  legacyAliasOf?: string;
  status: FeatureStatus;
  inScore: boolean;
  supported: boolean;
  hasPrintedEffect: boolean;
  passRate: number | null;
  totalCases: number;
  countedCases: number;
  sameCounted: number;
  inertCount: number;
  ignoredCount: number;
  blockedCount: number;
  differsCount: number;
  refusedCount: number;
  notGeneratedReasons: string[];
  alternatives: AlternativeReport[];
  refusals: RefusalGroup[];
  blockedBy: { cause: string; count: number }[];
  differsTotal: number;
  differs: DifferSample[];
  wpt: {
    total: number;
    nonInert: number;
    same: number;
    nonInertSame: number;
    differs: number;
    refused: number;
    noJudge: number;
    inert: number;
    failedSamples: WptFailureSample[];
  };
}

export interface WptSpecReport {
  spec: string;
  total: number;
  reftest: number;
  printReftest: number;
  visual: number;
  same: number;
  nonInertTotal: number;
  nonInertSame: number;
  passRate: number | null;
  differs: number;
  refused: number;
  noJudge: number;
  inert: number;
}

export interface Report {
  schemaVersion: number;
  commit: string;
  formatNotice: string;
  environment: {
    grammar: GrammarManifestInput['environment'];
    wpt: WptManifestInput['environment'];
    versions: Record<string, string>;
    thinning: GrammarManifestInput['thinning'];
  };
  summary: {
    score: number;
    featuresTotal: number;
    featuresInScore: number;
    featuresVerified: number;
    featuresUnverified: number;
    featuresNoEffect: number;
    statusCounts: Record<FeatureStatus, number>;
    areas: Record<string, number>;
    silentDifferences: {
      grammar: number;
      grammarNonInertUnblocked: number;
      grammarInert: number;
      grammarIgnored: number;
      wpt: number;
    };
    grammar: {
      total: number;
      same: number;
      differs: number;
      refused: number;
      crash: number;
      timeout: number;
      noJudge: number;
      inert: number;
      ignored: number;
      blocked: number;
      notGeneratedCount: number;
    };
    wpt: {
      commit: string;
      discovered: number;
      imported: number;
      skippedSupport: number;
      excludedTotal: number;
      shareRun: number;
      same: number;
      nonInertTotal: number;
      nonInertSame: number;
      passRate: number;
      overallPassRate: number;
      differs: number;
      refused: number;
      noJudge: number;
      inert: number;
      excluded: Record<string, number>;
      byKind: Record<'reftest' | 'print-reftest' | 'visual', number>;
    };
  };
  features: FeatureReport[];
  wptSpecs: WptSpecReport[];
  notGenerated: NotGeneratedItem[];
  product: ProductItem[];
  projectCases: ProjectCasesSummary;
}

export interface ComputeReportInput {
  grammarManifest: GrammarManifestInput;
  support: Record<string, boolean>;
  grammarOutcomes: Record<string, Verdict>;
  wptManifest: WptManifestInput;
  wptOutcomes: Record<string, Verdict>;
  product: ProductItem[];
  projectCases: ProjectCasesSummary;
  differPages?: Map<string, { chrome: number; factspdf: number }>;
  commit?: string;
}

function compareText(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/** Maps a grammar notGenerated item to its canonical feature identifier. */
export function notGeneratedFeatureId(item: NotGeneratedItem): string {
  switch (item.kind) {
    case 'property':
      return `css.${item.name}`;
    case 'atrule':
      return `atrule.${item.name}`;
    case 'selector':
      return `selector.${item.name}`;
    case 'function':
      return `function.${item.name}`;
    case 'element':
      return `html.${item.name}`;
    case 'script':
      return `script.${item.name}`;
  }
}

/** Derives an inferred area and kind when a WPT-only feature originates from notGenerated. */
function metaFromNotGenerated(item: NotGeneratedItem): GrammarFeatureMetadata {
  switch (item.kind) {
    case 'property':
      return { area: 'css', kind: 'property', alternatives: {} };
    case 'atrule':
      return { area: 'atrule', kind: 'atrule', alternatives: {} };
    case 'selector':
      return { area: 'selector', kind: 'selector', alternatives: {} };
    case 'function':
      return { area: 'function', kind: 'function', alternatives: {} };
    case 'element':
      return { area: 'html', kind: 'element', alternatives: {} };
    case 'script':
      return { area: 'script', kind: 'script', alternatives: {} };
  }
}

function displayNameForFeature(id: string): string {
  const dot = id.indexOf('.');
  return dot >= 0 ? id.slice(dot + 1) : id;
}

function conciseCaseLabel(caseName: string): string {
  const slash = caseName.indexOf('/');
  if (slash < 0) return caseName;
  const suffix = caseName.slice(slash + 1);
  const parts = suffix.split('__');
  if (parts.length === 3) {
    return `${parts[2]} (${parts[0]})`;
  }
  if (parts.length === 2) {
    return `${parts[1]} (${parts[0]})`;
  }
  return suffix;
}

function specOfWptCase(caseName: string): string {
  const rel = caseName.startsWith('wpt/') ? caseName.slice(4) : caseName;
  const segments = rel.split('/');
  if (segments.length >= 2) return `${segments[0]}/${segments[1]}`;
  return segments[0] ?? 'wpt';
}

const MAX_REFUSAL_GROUPS = 24;
const MAX_REFUSAL_SAMPLES = 8;
const MAX_DIFFERS_PER_FEATURE = 24;
const MAX_WPT_FAILURE_SAMPLES = 12;

/** Computes the complete Can I Render report purely from rendered baselines and catalogs. */
export function computeReport(input: ComputeReportInput): Report {
  const { grammarManifest, support, grammarOutcomes, wptManifest, wptOutcomes, product, projectCases, differPages } =
    input;
  const commit = input.commit ?? 'local';

  // Build canonical case-insensitive map for grammar features so WPT lowercased anchors attach properly.
  const lowerToFeature = new Map<string, string>();
  for (const id of Object.keys(grammarManifest.features)) {
    lowerToFeature.set(id.toLowerCase(), id);
  }

  const notGenReasonsByLower = new Map<string, string[]>();
  const notGenItemByLower = new Map<string, NotGeneratedItem>();
  for (const ng of grammarManifest.notGenerated) {
    const id = notGeneratedFeatureId(ng);
    const lower = id.toLowerCase();
    const list = notGenReasonsByLower.get(lower) ?? [];
    list.push(ng.reason);
    notGenReasonsByLower.set(lower, list);
    if (!notGenItemByLower.has(lower)) {
      notGenItemByLower.set(lower, ng);
    }
  }

  // Group WPT cases per feature (attached case-insensitively to grammar features when present).
  const wptCasesByFeature = new Map<string, Set<string>>();
  for (const [rawFeat, cases] of Object.entries(wptManifest.byFeature)) {
    const lower = rawFeat.toLowerCase();
    const ngItem = notGenItemByLower.get(lower);
    const targetId = lowerToFeature.get(lower) ?? (ngItem ? notGeneratedFeatureId(ngItem) : rawFeat);
    let bucket = wptCasesByFeature.get(targetId);
    if (!bucket) {
      bucket = new Set<string>();
      wptCasesByFeature.set(targetId, bucket);
    }
    for (const name of cases) {
      bucket.add(name);
    }
  }

  // Feature universe: all generated grammar features plus any ungenerated features with non-inert WPT evidence.
  const featureMetaMap = new Map<string, GrammarFeatureMetadata>(Object.entries(grammarManifest.features));
  for (const ng of grammarManifest.notGenerated) {
    const id = notGeneratedFeatureId(ng);
    const lower = id.toLowerCase();
    if (lowerToFeature.has(lower)) continue;
    const attached = wptCasesByFeature.get(id);
    if (attached && [...attached].some((name) => wptOutcomes[name] && !wptOutcomes[name].inert)) {
      featureMetaMap.set(id, metaFromNotGenerated(ng));
    }
  }

  const featureIds = [...featureMetaMap.keys()].sort(compareText);
  const statusCounts: Record<FeatureStatus, number> = {
    full: 0,
    partial: 0,
    none: 0,
    unverified: 0,
    'no-effect': 0,
  };
  const areaCounts: Record<string, number> = {};

  let inScoreCount = 0;
  let scoreSum = 0;
  let verifiedCount = 0;
  let unverifiedCount = 0;
  let noEffectCount = 0;

  const features: FeatureReport[] = [];

  for (const fid of featureIds) {
    const meta = featureMetaMap.get(fid)!;
    areaCounts[meta.area] = (areaCounts[meta.area] ?? 0) + 1;

    const featureSupported = fid in support ? support[fid] : true;
    const wptSet = wptCasesByFeature.get(fid);
    const wptCases = wptSet ? [...wptSet].sort(compareText) : [];
    const notGeneratedReasons = [...new Set(notGenReasonsByLower.get(fid.toLowerCase()) ?? [])];

    let totalCases = 0;
    let countedCases = 0;
    let sameCounted = 0;
    let inertCount = 0;
    let ignoredCount = 0;
    let blockedCount = 0;
    let differsCount = 0;
    let refusedCount = 0;
    let anyAcceptedAltMissing = false;
    let allGrammarSame = true;

    const refusalMap = new Map<string, { code: string; message: string; count: number; samples: string[] }>();
    const blockedByMap = new Map<string, number>();
    const allDiffers: DifferSample[] = [];
    const altReports: AlternativeReport[] = [];

    let altRateSum = 0;
    let altRateCount = 0;

    const altIds = Object.keys(meta.alternatives).sort(compareText);
    for (const altId of altIds) {
      const caseNames = meta.alternatives[altId];
      const altSupported = `${fid}::${altId}` in support ? support[`${fid}::${altId}`] : featureSupported;
      if (altSupported && caseNames.length === 0) {
        anyAcceptedAltMissing = true;
      }

      let altCounted = 0;
      let altInert = 0;
      let altSameCounted = 0;
      let altDiffersCounted = 0;
      let altRefusedCounted = 0;
      let altBlocked = 0;

      for (const caseName of caseNames) {
        const verdict = grammarOutcomes[caseName];
        if (!verdict) {
          allGrammarSame = false;
          continue;
        }
        totalCases++;
        if (verdict.inert) inertCount++;
        if (verdict.ignored) ignoredCount++;
        if (verdict.blocked) {
          blockedCount++;
          altBlocked++;
          blockedByMap.set(verdict.blocked, (blockedByMap.get(verdict.blocked) ?? 0) + 1);
        }
        if (verdict.outcome !== 'same' || verdict.blocked || verdict.ignored) {
          allGrammarSame = false;
        }

        if (verdict.outcome === 'differs') {
          differsCount++;
          const key = caseName.replaceAll('/', '__');
          const pages = differPages?.get(key);
          allDiffers.push({
            case: caseName,
            key,
            inert: Boolean(verdict.inert),
            ignored: Boolean(verdict.ignored),
            ...(verdict.blocked ? { blocked: verdict.blocked } : {}),
            ...(pages ? { pages } : {}),
          });
        } else if (verdict.outcome === 'refused') {
          refusedCount++;
          const code = verdict.code ?? 'FPDF';
          const message = verdict.message ?? '';
          const groupKey = `${code}\0${message}`;
          let grp = refusalMap.get(groupKey);
          if (!grp) {
            grp = { code, message, count: 0, samples: [] };
            refusalMap.set(groupKey, grp);
          }
          grp.count++;
          if (grp.samples.length < MAX_REFUSAL_SAMPLES) {
            grp.samples.push(conciseCaseLabel(caseName));
          }
        }

        if (verdict.inert) {
          altInert++;
        } else {
          countedCases++;
          altCounted++;
          if (verdict.outcome === 'same') {
            sameCounted++;
            altSameCounted++;
          } else if (verdict.outcome === 'differs') {
            altDiffersCounted++;
          } else if (verdict.outcome === 'refused') {
            altRefusedCounted++;
          }
        }
      }

      const altPassRate = altCounted > 0 ? altSameCounted / altCounted : null;
      if (altPassRate !== null) {
        altRateSum += altPassRate;
        altRateCount++;
      }

      altReports.push({
        id: altId,
        generic: altId === 'generic',
        supported: altSupported,
        total: caseNames.length,
        counted: altCounted,
        inert: altInert,
        same: altSameCounted,
        differs: altDiffersCounted,
        refused: altRefusedCounted,
        blocked: altBlocked,
        passRate: altPassRate,
      });
    }

    // WPT stats for this feature
    let wptNonInert = 0;
    let wptSame = 0;
    let wptNonInertSame = 0;
    let wptDiffers = 0;
    let wptRefused = 0;
    let wptNoJudge = 0;
    let wptInert = 0;
    let allWptSame = true;
    const wptFailed: WptFailureSample[] = [];

    for (const wptCase of wptCases) {
      const verdict = wptOutcomes[wptCase];
      if (!verdict) {
        allWptSame = false;
        continue;
      }
      if (verdict.inert) wptInert++;
      else wptNonInert++;

      if (verdict.outcome === 'same') {
        wptSame++;
        if (!verdict.inert) wptNonInertSame++;
      } else {
        allWptSame = false;
        if (verdict.outcome === 'differs') wptDiffers++;
        else if (verdict.outcome === 'refused') wptRefused++;
        else if (verdict.outcome === 'no judge') wptNoJudge++;

        if (wptFailed.length < MAX_WPT_FAILURE_SAMPLES) {
          const relPath = wptCase.startsWith('wpt/') ? wptCase.slice(4) : wptCase;
          wptFailed.push({
            case: wptCase,
            relPath,
            outcome: verdict.outcome,
            ...(verdict.code ? { code: verdict.code } : {}),
            url: `https://github.com/web-platform-tests/wpt/blob/${wptManifest.wptCommit}/${relPath}`,
            inert: Boolean(verdict.inert),
          });
        }
      }
    }

    const hasPrintedEffect = featureSupported && (countedCases > 0 || wptNonInert > 0);
    let status: FeatureStatus;
    let inScore: boolean;
    let passRate: number | null;

    if (!hasPrintedEffect) {
      status = 'no-effect';
      inScore = false;
      passRate = null;
      noEffectCount++;
    } else if (countedCases === 0) {
      status = 'unverified';
      inScore = true;
      passRate = 0;
      inScoreCount++;
      unverifiedCount++;
    } else {
      inScore = true;
      inScoreCount++;
      verifiedCount++;
      passRate = altRateCount > 0 ? altRateSum / altRateCount : 0;
      scoreSum += passRate;

      if (
        allGrammarSame &&
        totalCases > 0 &&
        !anyAcceptedAltMissing &&
        notGeneratedReasons.length === 0 &&
        allWptSame
      ) {
        status = 'full';
      } else if (sameCounted > 0) {
        status = 'partial';
      } else {
        status = 'none';
      }
    }

    statusCounts[status]++;

    const refusals = [...refusalMap.values()]
      .sort((a, b) => b.count - a.count || compareText(a.code, b.code) || compareText(a.message, b.message))
      .slice(0, MAX_REFUSAL_GROUPS);

    const blockedBy = [...blockedByMap.entries()]
      .map(([cause, count]) => ({ cause, count }))
      .sort((a, b) => b.count - a.count || compareText(a.cause, b.cause));

    allDiffers.sort((a, b) => Number(a.inert) - Number(b.inert) || compareText(a.case, b.case));

    features.push({
      id: fid,
      name: displayNameForFeature(fid),
      area: meta.area,
      kind: meta.kind,
      ...(meta.legacyAliasOf ? { legacyAliasOf: meta.legacyAliasOf } : {}),
      status,
      inScore,
      supported: featureSupported,
      hasPrintedEffect,
      passRate,
      totalCases,
      countedCases,
      sameCounted,
      inertCount,
      ignoredCount,
      blockedCount,
      differsCount,
      refusedCount,
      notGeneratedReasons,
      alternatives: altReports,
      refusals,
      blockedBy,
      differsTotal: allDiffers.length,
      differs: allDiffers.slice(0, MAX_DIFFERS_PER_FEATURE),
      wpt: {
        total: wptCases.length,
        nonInert: wptNonInert,
        same: wptSame,
        nonInertSame: wptNonInertSame,
        differs: wptDiffers,
        refused: wptRefused,
        noJudge: wptNoJudge,
        inert: wptInert,
        failedSamples: wptFailed,
      },
    });
  }

  // Grammar global outcome counts across all 37,882 cases.
  let gTotal = 0;
  let gSame = 0;
  let gDiffers = 0;
  let gRefused = 0;
  let gCrash = 0;
  let gTimeout = 0;
  let gNoJudge = 0;
  let gInert = 0;
  let gIgnored = 0;
  let gBlocked = 0;
  let gNonInertUnblockedDiffers = 0;
  let gInertDiffers = 0;

  for (const verdict of Object.values(grammarOutcomes)) {
    gTotal++;
    if (verdict.inert) gInert++;
    if (verdict.ignored) gIgnored++;
    if (verdict.blocked) gBlocked++;
    if (verdict.outcome === 'same') gSame++;
    else if (verdict.outcome === 'differs') {
      gDiffers++;
      if (verdict.inert) gInertDiffers++;
      else if (!verdict.blocked) gNonInertUnblockedDiffers++;
    } else if (verdict.outcome === 'refused') gRefused++;
    else if (verdict.outcome === 'crash') gCrash++;
    else if (verdict.outcome === 'timeout') gTimeout++;
    else if (verdict.outcome === 'no judge') gNoJudge++;
  }

  // WPT global and per-spec metrics across all 23,671 cases.
  let wSame = 0;
  let wDiffers = 0;
  let wRefused = 0;
  let wNoJudge = 0;
  let wInert = 0;
  let wNonInertTotal = 0;
  let wNonInertSame = 0;

  const printSet = new Set(wptManifest.printReftests);
  const visualSet = new Set(wptManifest.visualTests);
  const specAcc = new Map<
    string,
    {
      spec: string;
      total: number;
      reftest: number;
      printReftest: number;
      visual: number;
      same: number;
      nonInertTotal: number;
      nonInertSame: number;
      differs: number;
      refused: number;
      noJudge: number;
      inert: number;
    }
  >();

  for (const [spec, counts] of Object.entries(wptManifest.counts.bySpec)) {
    specAcc.set(spec, {
      spec,
      total: counts.total,
      reftest: counts.reftest,
      printReftest: counts['print-reftest'],
      visual: counts.visual,
      same: 0,
      nonInertTotal: 0,
      nonInertSame: 0,
      differs: 0,
      refused: 0,
      noJudge: 0,
      inert: 0,
    });
  }

  for (const [caseName, verdict] of Object.entries(wptOutcomes)) {
    const spec = specOfWptCase(caseName);
    let row = specAcc.get(spec);
    if (!row) {
      const isPrint = printSet.has(caseName);
      const isVisual = visualSet.has(caseName);
      row = {
        spec,
        total: 0,
        reftest: 0,
        printReftest: 0,
        visual: 0,
        same: 0,
        nonInertTotal: 0,
        nonInertSame: 0,
        differs: 0,
        refused: 0,
        noJudge: 0,
        inert: 0,
      };
      if (isPrint) row.printReftest++;
      else if (isVisual) row.visual++;
      else row.reftest++;
      row.total++;
      specAcc.set(spec, row);
    }

    if (verdict.inert) {
      wInert++;
      row.inert++;
    } else {
      wNonInertTotal++;
      row.nonInertTotal++;
    }

    if (verdict.outcome === 'same') {
      wSame++;
      row.same++;
      if (!verdict.inert) {
        wNonInertSame++;
        row.nonInertSame++;
      }
    } else if (verdict.outcome === 'differs') {
      wDiffers++;
      row.differs++;
    } else if (verdict.outcome === 'refused') {
      wRefused++;
      row.refused++;
    } else if (verdict.outcome === 'no judge') {
      wNoJudge++;
      row.noJudge++;
    }
  }

  const wptSpecs: WptSpecReport[] = [...specAcc.values()]
    .sort((a, b) => compareText(a.spec, b.spec))
    .map((s) => ({
      ...s,
      passRate: s.nonInertTotal > 0 ? s.nonInertSame / s.nonInertTotal : null,
    }));

  const score = inScoreCount > 0 ? scoreSum / inScoreCount : 0;

  return {
    schemaVersion: REPORT_SCHEMA_VERSION,
    commit,
    formatNotice:
      'Measured Compatibility Report v2: generated mechanically from container baselines; replaces hand-written v1 snapshot schema.',
    environment: {
      grammar: grammarManifest.environment,
      wpt: wptManifest.environment,
      versions: {
        ...grammarManifest.versions,
        wptCommit: wptManifest.wptCommit,
      },
      thinning: grammarManifest.thinning,
    },
    summary: {
      score,
      featuresTotal: features.length,
      featuresInScore: inScoreCount,
      featuresVerified: verifiedCount,
      featuresUnverified: unverifiedCount,
      featuresNoEffect: noEffectCount,
      statusCounts,
      areas: areaCounts,
      silentDifferences: {
        grammar: gDiffers,
        grammarNonInertUnblocked: gNonInertUnblockedDiffers,
        grammarInert: gInertDiffers,
        grammarIgnored: gIgnored,
        wpt: wDiffers,
      },
      grammar: {
        total: gTotal,
        same: gSame,
        differs: gDiffers,
        refused: gRefused,
        crash: gCrash,
        timeout: gTimeout,
        noJudge: gNoJudge,
        inert: gInert,
        ignored: gIgnored,
        blocked: gBlocked,
        notGeneratedCount: grammarManifest.notGenerated.length,
      },
      wpt: {
        commit: wptManifest.wptCommit,
        discovered: wptManifest.counts.discovered,
        imported: wptManifest.counts.imported,
        skippedSupport: wptManifest.counts.skippedSupport,
        excludedTotal: wptManifest.counts.excludedTotal,
        shareRun:
          wptManifest.counts.discovered > 0 ? wptManifest.counts.imported / wptManifest.counts.discovered : 0,
        same: wSame,
        nonInertTotal: wNonInertTotal,
        nonInertSame: wNonInertSame,
        passRate: wNonInertTotal > 0 ? wNonInertSame / wNonInertTotal : 0,
        overallPassRate: wptManifest.counts.imported > 0 ? wSame / wptManifest.counts.imported : 0,
        differs: wDiffers,
        refused: wRefused,
        noJudge: wNoJudge,
        inert: wInert,
        excluded: wptManifest.excluded,
        byKind: wptManifest.counts.byKind,
      },
    },
    features,
    wptSpecs,
    notGenerated: [...grammarManifest.notGenerated].sort(
      (a, b) => compareText(a.kind, b.kind) || compareText(a.name, b.name),
    ),
    product,
    projectCases,
  };
}

function readJson<T>(path: string): T {
  return JSON.parse(readFileSync(path, 'utf8')) as T;
}

function readOutcomeShards(dir: string, skipFiles: Set<string>): Record<string, Verdict> {
  const outcomes: Record<string, Verdict> = {};
  const files = readdirSync(dir)
    .filter((f) => f.endsWith('.json') && !skipFiles.has(f))
    .sort(compareText);
  for (const file of files) {
    const parsed = readJson<{ outcomes?: Record<string, Verdict> }>(join(dir, file));
    if (parsed.outcomes) {
      Object.assign(outcomes, parsed.outcomes);
    }
  }
  return outcomes;
}

function readDifferPages(differsDir: string | undefined): Map<string, { chrome: number; factspdf: number }> {
  const result = new Map<string, { chrome: number; factspdf: number }>();
  if (!differsDir || !existsSync(differsDir)) return result;
  for (const entry of readdirSync(differsDir, { withFileTypes: true })) {
    if (!entry.isDirectory()) continue;
    const metaPath = join(differsDir, entry.name, 'meta.json');
    if (!existsSync(metaPath)) continue;
    const meta = readJson<DifferMeta>(metaPath);
    if (meta.chromePages > 0 || meta.factspdfPages > 0) {
      result.set(meta.key, { chrome: meta.chromePages, factspdf: meta.factspdfPages });
    }
  }
  return result;
}

function readProjectCases(projectDir: string | undefined): ProjectCasesSummary {
  if (!projectDir || !existsSync(projectDir)) {
    return { uncounted: true, rows: 0, cases: 0, knownGaps: 0 };
  }
  let rows = 0;
  let cases = 0;
  let knownGaps = 0;
  for (const file of readdirSync(projectDir).sort(compareText)) {
    if (!file.endsWith('.json')) continue;
    if (file === 'known-gaps.json') {
      knownGaps = Object.keys(readJson<Record<string, unknown>>(join(projectDir, file))).length;
      continue;
    }
    const content = readJson<Record<string, Record<string, unknown>>>(join(projectDir, file));
    for (const rowCases of Object.values(content)) {
      rows++;
      cases += Object.keys(rowCases).length;
    }
  }
  return { uncounted: true, rows, cases, knownGaps };
}

export interface BuildReportOptions {
  baselineDir: string;
  wptBaselineDir: string;
  productPath: string;
  projectDir?: string;
  differsDir?: string;
  commit?: string;
}

/** Reads committed baseline directories and catalogs from disk and builds the report object. */
export function buildReportFromDisk(options: BuildReportOptions): Report {
  const grammarManifest = readJson<GrammarManifestInput>(join(options.baselineDir, 'manifest.json'));
  const support = readJson<Record<string, boolean>>(join(options.baselineDir, 'support.json'));
  const grammarOutcomes = readOutcomeShards(options.baselineDir, new Set(['manifest.json', 'support.json']));
  const wptManifest = readJson<WptManifestInput>(join(options.wptBaselineDir, 'manifest.json'));
  const wptOutcomes = readOutcomeShards(options.wptBaselineDir, new Set(['manifest.json']));
  const productCatalog = readJson<ProductCatalog>(options.productPath);
  const projectCases = readProjectCases(options.projectDir);
  const differPages = readDifferPages(options.differsDir);

  return computeReport({
    grammarManifest,
    support,
    grammarOutcomes,
    wptManifest,
    wptOutcomes,
    product: productCatalog.items,
    projectCases,
    differPages,
    commit: options.commit,
  });
}

function main(): void {
  const { values } = parseArgs({
    options: {
      out: { type: 'string' },
      baseline: { type: 'string', default: 'compat/baseline' },
      'wpt-baseline': { type: 'string', default: 'compat/baseline/wpt' },
      product: { type: 'string', default: 'compat/product.json' },
      project: { type: 'string', default: 'tests/compat' },
      differs: { type: 'string' },
      commit: { type: 'string', default: process.env.GITHUB_SHA || 'local' },
    },
  });

  if (!values.out) {
    throw new Error('Missing required --out <path> option.');
  }

  const report = buildReportFromDisk({
    baselineDir: resolve(values.baseline!),
    wptBaselineDir: resolve(values['wpt-baseline']!),
    productPath: resolve(values.product!),
    projectDir: values.project ? resolve(values.project) : undefined,
    differsDir: values.differs ? resolve(values.differs) : undefined,
    commit: values.commit,
  });

  const outPath = resolve(values.out);
  mkdirSync(dirname(outPath), { recursive: true });
  writeFileSync(outPath, `${JSON.stringify(report)}\n`, 'utf8');

  const s = report.summary;
  console.log(
    `report v${report.schemaVersion}: score=${(s.score * 100).toFixed(2)}% ` +
      `(${s.featuresInScore} scored / ${s.featuresTotal} total, ${s.featuresNoEffect} no-effect, ` +
      `full=${s.statusCounts.full} partial=${s.statusCounts.partial} none=${s.statusCounts.none} unverified=${s.statusCounts.unverified}), ` +
      `wpt=${(s.wpt.passRate * 100).toFixed(2)}% non-inert (${s.wpt.nonInertSame}/${s.wpt.nonInertTotal}, ` +
      `run ${(s.wpt.shareRun * 100).toFixed(1)}%), differs(grammar=${s.silentDifferences.grammar}, wpt=${s.silentDifferences.wpt}) -> ${outPath}`,
  );
}

const isEntrypoint = process.argv[1] && resolve(process.argv[1]) === resolve(fileURLToPath(import.meta.url));
if (isEntrypoint) {
  main();
}
