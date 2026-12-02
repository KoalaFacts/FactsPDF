import { createHash, randomUUID } from 'node:crypto';
import { mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';

const DIGEST_BYTES = 32;

export function hash(...parts: (string | Uint8Array)[]): string {
  const sha = createHash('sha256');
  const lengthPrefix = Buffer.allocUnsafe(8);
  for (const part of parts) {
    const bytes = typeof part === 'string' ? Buffer.from(part, 'utf8') : part;
    lengthPrefix.writeBigUInt64BE(BigInt(bytes.byteLength), 0);
    sha.update(lengthPrefix);
    sha.update(bytes);
  }
  return sha.digest('hex');
}

export class Store {
  private readonly folder: string;

  constructor(folder: string) {
    if (!folder) throw new Error('Store folder must not be empty.');
    this.folder = folder;
  }

  get(key: string): Buffer | undefined {
    const target = this.entryPath(key);
    let raw: Buffer;
    try {
      raw = readFileSync(target);
    } catch (error) {
      const code = (error as NodeJS.ErrnoException).code;
      if (code === 'ENOENT') return undefined;
      throw error;
    }

    if (raw.length < DIGEST_BYTES) return undefined;
    const expected = raw.subarray(0, DIGEST_BYTES);
    const content = raw.subarray(DIGEST_BYTES);
    const actual = createHash('sha256').update(content).digest();
    if (!expected.equals(actual)) return undefined;
    return Buffer.from(content);
  }

  put(key: string, content: Buffer): void {
    const target = this.entryPath(key);
    const directory = dirname(target);
    mkdirSync(directory, { recursive: true });

    const digest = createHash('sha256').update(content).digest();
    const record = Buffer.concat([digest, content]);
    const temporary = join(directory, `.${key}.${process.pid}.${randomUUID()}.tmp`);

    try {
      writeFileSync(temporary, record);
      renameSync(temporary, target);
    } catch (error) {
      try {
        rmSync(temporary, { force: true });
      } catch {
        // Best-effort cleanup of temp file.
      }
      const code = (error as NodeJS.ErrnoException).code;
      if ((code === 'EPERM' || code === 'EACCES' || code === 'EEXIST' || code === 'EBUSY') && this.get(key) !== undefined) {
        return;
      }
      throw error;
    }
  }

  private entryPath(key: string): string {
    if (!/^[A-Za-z0-9_-]{2,}$/.test(key)) {
      throw new Error(`Invalid store key '${key}'.`);
    }
    return join(this.folder, key.slice(0, 2), key);
  }
}
