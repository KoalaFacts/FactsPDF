import { readdirSync, readFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import type { Resource } from './host.ts';
import { hash } from './store.ts';

export const PAGE_STYLE = '@page{size:300pt 400pt;margin:20pt}';

export interface Case {
  name: string;
  html: string;
  control?: string;
  resources: Resource[];
  hash: string;
}

interface CaseObjectEntry {
  html: string;
  control?: string;
  resources?: Resource[];
}

export function documentOf(body: string): string {
  return `<!doctype html><html><head><meta charset="utf-8"><title>case</title><style>${PAGE_STYLE}</style></head><body>${body}</body></html>`;
}

export function inShard(name: string, index: number, count: number): boolean {
  if (!Number.isInteger(count) || count < 1) throw new RangeError(`Invalid shard count ${count}.`);
  if (!Number.isInteger(index) || index < 1 || index > count) {
    throw new RangeError(`Invalid shard index ${index} for count ${count}.`);
  }
  const bucket = parseInt(hash('shard', name).slice(0, 8), 16) % count;
  return bucket === index - 1;
}

export function readCases(folder: string): Case[] {
  const root = resolve(folder);
  const byName = new Map<string, Case>();
  const files = readdirSync(root)
    .filter((file) => file.endsWith('.json') && file !== 'known-gaps.json')
    .sort();

  for (const file of files) {
    const rows = JSON.parse(readFileSync(join(root, file), 'utf8')) as Record<
      string,
      Record<string, string | CaseObjectEntry>
    >;
    for (const [row, entries] of Object.entries(rows)) {
      for (const [entryName, raw] of Object.entries(entries)) {
        const name = `${row}/${entryName}`;
        if (byName.has(name)) throw new Error(`Duplicate case ${name}`);
        const parsed = typeof raw === 'string' ? { html: raw } : raw;
        const resources: Resource[] = (parsed.resources ?? []).map((resource) => ({
          kind: resource.kind,
          name: resource.name,
          path: resolve(root, resource.path),
        }));

        const hashParts: (string | Uint8Array)[] = [
          'case-v1',
          parsed.html,
          parsed.control !== undefined ? '1' : '0',
          parsed.control ?? '',
        ];
        for (const resource of resources) {
          hashParts.push(resource.kind, resource.name, readFileSync(resource.path));
        }

        byName.set(name, {
          name,
          html: parsed.html,
          ...(parsed.control !== undefined ? { control: parsed.control } : {}),
          resources,
          hash: hash(...hashParts),
        });
      }
    }
  }

  return [...byName.values()].sort((a, b) => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0));
}
