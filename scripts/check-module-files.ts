// Module file check: checked-in scripts are TypeScript (Node 24 runs it directly) or browser .js, never .mjs or .mts.
//
//   node scripts/check-module-files.ts
import { execFileSync } from 'node:child_process';

export function forbiddenModuleFiles(files: readonly string[]): string[] {
  return files.filter((file) => /\.m[jt]s$/i.test(file));
}

if (import.meta.main) {
  const tracked = execFileSync('git', ['ls-files', '-z'], { encoding: 'utf8', maxBuffer: 1 << 26 }).split('\0').filter(Boolean);
  const forbidden = forbiddenModuleFiles(tracked);
  for (const file of forbidden) {
    console.error(`${file}: use .ts (or .js for a file a browser loads) instead of .mjs or .mts`);
  }
  if (forbidden.length > 0) {
    process.exit(1);
  }
  console.log(`check-module-files: ${tracked.length} files, no problems`);
}
