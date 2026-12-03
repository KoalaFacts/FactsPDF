export const STATUSES = ['full', 'partial', 'none', 'unverified', 'no-effect'] as const;
export const AREAS = ['css', 'html', 'attr', 'selector', 'atrule', 'function', 'script'] as const;
export const SECTIONS = ['features', 'wpt', 'product', 'project'] as const;
export const PRODUCT_STATUSES = ['full', 'partial', 'none', 'unknown', 'na'] as const;

export function safeUrl(value: unknown): string | null {
  if (typeof value !== 'string' || !value.startsWith('https://')) return null;
  try {
    const u = new URL(value);
    return u.protocol === 'https:' && !u.username && !u.password ? u.href : null;
  } catch {
    return null;
  }
}

export function safeRelPath(value: unknown): string | null {
  if (typeof value !== 'string' || !value.trim() || value.startsWith('/') || value.includes('\\') || value.includes('..')) {
    return null;
  }
  return /^[a-zA-Z0-9._/@-]+$/.test(value) ? value : null;
}

export function validateReport(data: any) {
  if (!data || data.schemaVersion !== 2 || !data.summary || !Array.isArray(data.features) || data.features.length === 0) {
    throw new Error('Invalid measured compatibility report (expected schemaVersion 2)');
  }
  if (!data.environment?.grammar || !data.environment?.wpt || !data.formatNotice || !Array.isArray(data.wptSpecs) || !Array.isArray(data.product) || !data.projectCases) {
    throw new Error('Missing report environment, product, or WPT metadata');
  }
  if (data.projectCases.uncounted !== true) {
    throw new Error('Project cases must remain explicitly uncounted');
  }

  const ids = new Set<string>();
  const statusTallies = Object.fromEntries(STATUSES.map((s) => [s, 0])) as Record<string, number>;
  let inScore = 0;
  let scoreSum = 0;
  let verified = 0;
  let unverified = 0;
  let noEffect = 0;

  for (const f of data.features) {
    if (!f || typeof f.id !== 'string' || !f.id.length || ids.has(f.id)) {
      throw new Error(`Missing or duplicate feature ID: ${f?.id}`);
    }
    if (!STATUSES.includes(f.status) || !AREAS.includes(f.area)) {
      throw new Error(`Invalid feature status or area: ${f.id}`);
    }
    ids.add(f.id);
    statusTallies[f.status]++;
    if (f.inScore) {
      inScore++;
      if (typeof f.passRate !== 'number' || f.passRate < 0 || f.passRate > 1) {
        throw new Error(`Invalid passRate for in-score feature ${f.id}`);
      }
      scoreSum += f.passRate;
      if (f.status === 'unverified') unverified++;
      else verified++;
    } else {
      if (f.status !== 'no-effect' || f.passRate !== null) {
        throw new Error(`Out-of-score feature ${f.id} must be no-effect with null passRate`);
      }
      noEffect++;
    }
    for (const sample of f.wpt?.failedSamples ?? []) {
      if (!safeUrl(sample.url)) {
        throw new Error(`Unsafe WPT sample URL in ${f.id}`);
      }
    }
  }

  const expectedScore = inScore > 0 ? scoreSum / inScore : 0;
  if (
    data.summary.featuresTotal !== data.features.length ||
    data.summary.featuresInScore !== inScore ||
    data.summary.featuresVerified !== verified ||
    data.summary.featuresUnverified !== unverified ||
    data.summary.featuresNoEffect !== noEffect ||
    Math.abs((data.summary.score ?? -1) - expectedScore) > 1e-9
  ) {
    throw new Error('Report summary counts disagree with feature records');
  }
  for (const s of STATUSES) {
    if (data.summary.statusCounts?.[s] !== statusTallies[s]) {
      throw new Error(`Status count mismatch for ${s}`);
    }
  }

  const prodIds = new Set<string>();
  for (const item of data.product) {
    if (!item || typeof item.id !== 'string' || prodIds.has(item.id) || !PRODUCT_STATUSES.includes(item.status)) {
      throw new Error(`Invalid product entry: ${item?.id}`);
    }
    if (item.workflow && !safeRelPath(item.workflow)) {
      throw new Error(`Unsafe product workflow path: ${item.workflow}`);
    }
    for (const t of item.tests ?? []) {
      if (!safeRelPath(t)) throw new Error(`Unsafe product test path: ${t}`);
    }
    prodIds.add(item.id);
  }

  return data;
}

export function counts(features: readonly any[]) {
  const tally = Object.fromEntries(STATUSES.map((s) => [s, 0])) as Record<string, number>;
  for (const f of features) tally[f.status]++;
  return tally;
}

export function formatPct(rate: number | null | undefined): string {
  if (typeof rate !== 'number' || !Number.isFinite(rate)) return '—';
  return `${(rate * 100).toFixed(1)}%`;
}

export function featureSearchText(f: any): string {
  return [
    f.id,
    f.name,
    f.area,
    f.kind,
    f.legacyAliasOf,
    ...(f.notGeneratedReasons ?? []),
    ...(f.refusals ?? []).flatMap((r: any) => [r.code, r.message, ...(r.samples ?? [])]),
    ...(f.blockedBy ?? []).map((b: any) => b.cause),
    ...(f.alternatives ?? []).map((a: any) => a.id),
    ...(f.wpt?.failedSamples ?? []).flatMap((s: any) => [s.relPath, s.code]),
  ]
    .filter(Boolean)
    .join(' ')
    .toLowerCase();
}

export function filterFeatures(features: readonly any[], filters: { q?: string; area?: string; status?: string } = {}) {
  const words = (filters.q ?? '').trim().toLowerCase().split(/\s+/u).filter(Boolean);
  return features.filter((f) => {
    if (filters.area && filters.area !== 'all' && filters.area !== f.area) return false;
    if (filters.status && filters.status !== 'all' && filters.status !== f.status) return false;
    if (!words.length) return true;
    const hay = typeof f._search === 'string' ? f._search : featureSearchText(f);
    return words.every((word) => hay.includes(word));
  });
}

export function parseRoute(hash: string, report: any) {
  const p = new URLSearchParams(String(hash ?? '').replace(/^#/, ''));
  const areas = Object.keys(report.summary?.areas ?? {});
  const n = Number(p.get('page'));
  const section = p.get('section');
  return {
    q: (p.get('q') ?? '').slice(0, 200),
    section: SECTIONS.includes(section as any) ? (section as (typeof SECTIONS)[number]) : 'features',
    area: areas.includes(p.get('area') ?? '') ? (p.get('area') as string) : 'all',
    status: STATUSES.includes(p.get('status') as any) ? (p.get('status') as string) : 'all',
    feature: report.features.some((f: any) => f.id === p.get('feature')) ? (p.get('feature') as string) : '',
    page: Number.isSafeInteger(n) && n > 0 ? Math.min(n, 10000) : 1,
  };
}

export function routeHash(s: { q?: string; section?: string; area?: string; status?: string; feature?: string; page?: number }) {
  const p = new URLSearchParams();
  if (s.section && s.section !== 'features') p.set('section', s.section);
  if (s.q) p.set('q', s.q);
  if (s.feature) p.set('feature', s.feature);
  for (const key of ['area', 'status'] as const) {
    if (s[key] && s[key] !== 'all') p.set(key, s[key]!);
  }
  if ((s.page ?? 1) > 1) p.set('page', String(s.page));
  return p.size ? `#${p}` : '';
}

export function pageSlice<T>(items: readonly T[], requested = 1, size = 25) {
  const totalPages = Math.max(1, Math.ceil(items.length / size));
  const page = Math.min(totalPages, Math.max(1, Math.floor(Number(requested)) || 1));
  return { page, totalPages, items: items.slice((page - 1) * size, page * size) };
}

export function csv(features: readonly any[]) {
  const keys = [
    'id',
    'name',
    'area',
    'status',
    'passRate',
    'countedCases',
    'sameCounted',
    'differsCount',
    'refusedCount',
    'inertCount',
    'blockedCount',
    'wptSame',
    'wptTotal',
  ];
  const field = (v: unknown) => {
    let s = Array.isArray(v) ? v.join(' | ') : String(v ?? '');
    if (/^[\s]*[=+@-]|^[\t\r]/.test(s)) s = `'${s}`;
    return `"${s.replaceAll('"', '""')}"`;
  };
  const valueFor = (f: any, key: string) => {
    if (key === 'passRate') return f.passRate === null || f.passRate === undefined ? '' : (f.passRate * 100).toFixed(1) + '%';
    if (key === 'wptSame') return f.wpt?.same ?? 0;
    if (key === 'wptTotal') return f.wpt?.total ?? 0;
    return f[key];
  };
  return `\uFEFF${[keys.map(field).join(','), ...features.map((f) => keys.map((k) => field(valueFor(f, k))).join(','))].join('\r\n')}`;
}
