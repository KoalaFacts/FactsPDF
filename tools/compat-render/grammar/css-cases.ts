import { readFileSync } from 'node:fs';
import type { Case } from '../cases.ts';
import type { Resource } from '../host.ts';
import { hash } from '../store.ts';
import { buildPropertyDocument, SAMPLE_IMAGE_RESOURCE, selectContexts, type ContextId } from './contexts.ts';
import { expandCssProperties, type Alternative, type ExpandedProperty, type NotGeneratedItem } from './expand.ts';

const resourceDigestCache = new Map<string, string>();

export function hashResourceList(resources: readonly Resource[]): string {
  if (resources.length === 0) return 'none';
  const parts: string[] = [];
  for (const r of resources) {
    let bytesDigest = resourceDigestCache.get(r.path);
    if (!bytesDigest) {
      bytesDigest = hash('resource-bytes-v1', readFileSync(r.path));
      resourceDigestCache.set(r.path, bytesDigest);
    }
    parts.push(r.kind, r.name, bytesDigest);
  }
  return hash(...parts);
}

export interface GeneratedCase extends Case {
  feature: string;
  area: 'css' | 'atrule' | 'selector' | 'function' | 'html' | 'attr' | 'script';
  kind: 'property' | 'atrule' | 'selector' | 'function' | 'element' | 'attribute' | 'script';
  alternative: string;
  context: string;
  cssSupportsTest?: string;
}

function sanitizeCaseSegment(value: string): string {
  return value
    .replace(/[^a-zA-Z0-9._-]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .slice(0, 64) || 'val';
}

function makeCase(
  prop: ExpandedProperty,
  alt: Alternative,
  context: ContextId,
  value: string,
  caseName: string,
  isHome = false,
): GeneratedCase {
  const testDoc = buildPropertyDocument(prop, context, value, true, isHome);
  const ctrlDoc = buildPropertyDocument(prop, context, value, false, isHome);
  const resources: Resource[] = testDoc.usesImage || ctrlDoc.usesImage ? [SAMPLE_IMAGE_RESOURCE] : [];
  return {
    name: caseName,
    feature: `css.${prop.name}`,
    area: 'css',
    kind: 'property',
    alternative: alt.id,
    context,
    cssSupportsTest: `${prop.name}: ${value}`,
    html: testDoc.html,
    control: ctrlDoc.html,
    resources,
    hash: hash('grammar-case-v1', caseName, testDoc.html, ctrlDoc.html, hashResourceList(resources)),
  };
}

export interface CssCasesStats {
  homeOwn: number;
  homeGeneric: number;
  contexts: number;
  total: number;
  properties: number;
  notGenerated: number;
}

export async function generateCssPropertyCases(): Promise<{
  cases: GeneratedCase[];
  properties: ExpandedProperty[];
  notGenerated: NotGeneratedItem[];
  stats: CssCasesStats;
}> {
  const { properties, notGenerated } = await expandCssProperties();
  const cases: GeneratedCase[] = [];
  const usedNames = new Set<string>();
  const stats: CssCasesStats = {
    homeOwn: 0,
    homeGeneric: 0,
    contexts: 0,
    total: 0,
    properties: properties.length,
    notGenerated: notGenerated.length,
  };

  for (const prop of properties) {
    const selected = selectContexts(prop);

    const pushUnique = (
      alt: Alternative,
      context: ContextId,
      value: string,
      prefix: string,
      bucket: 'homeOwn' | 'homeGeneric' | 'contexts',
      isHome = false,
    ): void => {
      const baseName = `css.${prop.name}/${prefix}`;
      let name = baseName;
      let n = 2;
      while (usedNames.has(name)) {
        name = `${baseName}-${n++}`;
      }
      usedNames.add(name);
      cases.push(makeCase(prop, alt, context, value, name, isHome));
      stats[bucket]++;
      stats.total++;
    };

    // 1. All own values and generic values in the property's home context
    for (const alt of prop.alternatives) {
      const bucket = alt.generic ? 'homeGeneric' : 'homeOwn';
      for (const value of alt.values) {
        pushUnique(alt, selected.home, value, `${selected.home}__${alt.id}__${sanitizeCaseSegment(value)}`, bucket, true);
      }
    }

    // 2. One representative value per alternative in every other selected context
    for (const context of selected.others) {
      for (const alt of prop.alternatives) {
        pushUnique(alt, context, alt.representative, `${context}__${alt.id}`, 'contexts');
      }
    }
  }

  return { cases, properties, notGenerated, stats };
}
