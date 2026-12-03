import { spawn, type ChildProcess } from 'node:child_process';
import { resolve } from 'node:path';

export interface Resource {
  kind: 'image' | 'stylesheet' | 'font' | 'asset';
  name: string;
  path: string;
  url?: string;
}

/** Filters to unique host-bindable resources, omitting any (kind, name) collision across distinct files. */
export function selectHostResources(resources: readonly Resource[]): Resource[] {
  const pathsByKey = new Map<string, Set<string>>();
  for (const resource of resources) {
    if (resource.kind === 'asset') continue;
    const key = `${resource.kind}\0${resource.name}`;
    let set = pathsByKey.get(key);
    if (!set) {
      set = new Set<string>();
      pathsByKey.set(key, set);
    }
    set.add(resolve(resource.path));
  }

  const emitted = new Set<string>();
  const selected: Resource[] = [];
  for (const resource of resources) {
    if (resource.kind === 'asset') continue;
    const key = `${resource.kind}\0${resource.name}`;
    if (pathsByKey.get(key)!.size !== 1 || emitted.has(key)) continue;
    emitted.add(key);
    selected.push({ kind: resource.kind, name: resource.name, path: resource.path });
  }
  return selected;
}

export interface HostRequest {
  id: string;
  html: string;
  resources: Resource[];
}

export type Rendered =
  | { kind: 'pdf'; pdf: Buffer }
  | { kind: 'refused'; code: string; message: string }
  | { kind: 'crash'; message: string }
  | { kind: 'timeout' };

interface HostPoolOptions {
  command: string[];
  size: number;
  timeoutMs: number;
}

interface PendingJob {
  request: HostRequest;
  resolve: (value: Rendered) => void;
  reject: (reason: unknown) => void;
}

interface WorkerState {
  child: ChildProcess;
  exited: Promise<void>;
  stdoutBuffer: string;
  stderrTail: string;
  busy: {
    job: PendingJob;
    timer: ReturnType<typeof setTimeout>;
  } | null;
  retired: boolean;
}

const MAX_STDERR = 4096;

export class HostPool {
  private readonly command: string[];
  private readonly size: number;
  private readonly timeoutMs: number;
  private readonly queue: PendingJob[] = [];
  private readonly workers = new Set<WorkerState>();
  private readonly trackedExits = new Set<Promise<void>>();
  private closed = false;

  constructor(options: HostPoolOptions) {
    if (options.command.length === 0) throw new Error('HostPool command must not be empty.');
    if (!Number.isInteger(options.size) || options.size < 1) {
      throw new RangeError('HostPool size must be a positive integer.');
    }
    if (!Number.isFinite(options.timeoutMs) || options.timeoutMs <= 0) {
      throw new RangeError('HostPool timeoutMs must be positive.');
    }
    this.command = [...options.command];
    this.size = options.size;
    this.timeoutMs = options.timeoutMs;
  }

  render(request: HostRequest): Promise<Rendered> {
    if (this.closed) return Promise.reject(new Error('HostPool is closed.'));
    return new Promise<Rendered>((resolve, reject) => {
      this.queue.push({ request, resolve, reject });
      this.pump();
    });
  }

  async close(): Promise<void> {
    if (this.closed) {
      await Promise.all([...this.trackedExits]);
      return;
    }
    this.closed = true;

    while (this.queue.length > 0) {
      const pending = this.queue.shift()!;
      pending.reject(new Error('HostPool closed before request started.'));
    }

    const workers = [...this.workers];
    this.workers.clear();
    for (const worker of workers) {
      this.retireWorker(worker, { kind: 'crash', message: 'HostPool closed.' }, 'SIGTERM');
    }

    await Promise.all([...this.trackedExits]);
  }

  private pump(): void {
    if (this.closed) return;
    while (this.queue.length > 0) {
      let idle: WorkerState | undefined;
      for (const worker of this.workers) {
        if (!worker.retired && !worker.busy) {
          idle = worker;
          break;
        }
      }
      if (!idle) {
        if (this.workers.size >= this.size) break;
        idle = this.spawnWorker();
      }
      const job = this.queue.shift()!;
      this.dispatch(idle, job);
    }
  }

  private spawnWorker(): WorkerState {
    const [exe, ...args] = this.command;
    const child = spawn(exe, args, {
      stdio: ['pipe', 'pipe', 'pipe'],
      windowsHide: true,
    });

    const exited = new Promise<void>((resolve) => {
      child.once('close', () => resolve());
    });
    this.trackedExits.add(exited);
    void exited.finally(() => {
      this.trackedExits.delete(exited);
    });

    const worker: WorkerState = {
      child,
      exited,
      stdoutBuffer: '',
      stderrTail: '',
      busy: null,
      retired: false,
    };
    this.workers.add(worker);

    child.stdout?.setEncoding('utf8');
    child.stdout?.on('data', (chunk: string) => {
      this.onStdout(worker, chunk);
    });

    child.stderr?.setEncoding('utf8');
    child.stderr?.on('data', (chunk: string) => {
      worker.stderrTail = (worker.stderrTail + chunk).slice(-MAX_STDERR);
    });

    child.stdin?.on('error', (err) => {
      this.onFailure(worker, { kind: 'crash', message: `stdin error: ${err.message}` });
    });

    child.once('error', (err) => {
      this.onFailure(worker, { kind: 'crash', message: `spawn error: ${err.message}` });
    });

    child.once('exit', (code, signal) => {
      const detail = worker.stderrTail.trim();
      const status = signal ? `signal ${signal}` : `exit code ${code ?? 'unknown'}`;
      const message = detail ? `Host exited (${status}): ${detail}` : `Host exited (${status}).`;
      this.onFailure(worker, { kind: 'crash', message });
    });

    return worker;
  }

  private dispatch(worker: WorkerState, job: PendingJob): void {
    let line: string;
    try {
      line = `${JSON.stringify(job.request)}\n`;
    } catch (err) {
      job.reject(err);
      return;
    }

    const timer = setTimeout(() => {
      this.onFailure(worker, { kind: 'timeout' }, 'SIGKILL');
    }, this.timeoutMs);
    worker.busy = { job, timer };

    try {
      worker.child.stdin!.write(line, 'utf8');
    } catch (err) {
      const message = err instanceof Error ? err.message : String(err);
      this.onFailure(worker, { kind: 'crash', message: `write failed: ${message}` });
    }
  }

  private onStdout(worker: WorkerState, chunk: string): void {
    if (worker.retired || chunk.length === 0) return;
    if (!worker.busy) {
      this.retireWorker(worker, { kind: 'crash', message: 'Unexpected stdout while idle.' }, 'SIGKILL');
      this.pump();
      return;
    }

    const chunkNewline = chunk.indexOf('\n');
    const previousLength = worker.stdoutBuffer.length;
    worker.stdoutBuffer += chunk;
    if (chunkNewline < 0) return;

    const newlineAt = previousLength + chunkNewline;
    const rawLine = worker.stdoutBuffer.slice(0, newlineAt).replace(/\r$/, '');
    worker.stdoutBuffer = worker.stdoutBuffer.slice(newlineAt + 1);

    const active = worker.busy;
    let parsed: unknown;
    try {
      parsed = JSON.parse(rawLine);
    } catch {
      this.onFailure(worker, { kind: 'crash', message: `Invalid JSON from host: ${rawLine.slice(0, 200)}` }, 'SIGKILL');
      return;
    }

    const verdict = parseResponse(parsed, active.job.request.id);
    if (!verdict) {
      this.onFailure(worker, { kind: 'crash', message: `Unexpected response from host: ${rawLine.slice(0, 200)}` }, 'SIGKILL');
      return;
    }

    clearTimeout(active.timer);
    worker.busy = null;
    active.job.resolve(verdict);

    if (worker.stdoutBuffer.length > 0) {
      // Any trailing data after the single answer means the protocol is desynchronised.
      this.retireWorker(worker, { kind: 'crash', message: 'Unexpected trailing stdout after response.' }, 'SIGKILL');
    }

    this.pump();
  }

  private onFailure(worker: WorkerState, result: Rendered, signal: NodeJS.Signals = 'SIGKILL'): void {
    if (worker.retired) return;
    this.retireWorker(worker, result, signal);
    this.pump();
  }

  private retireWorker(worker: WorkerState, result: Rendered, signal: NodeJS.Signals): void {
    if (worker.retired) return;
    worker.retired = true;
    this.workers.delete(worker);

    const active = worker.busy;
    worker.busy = null;
    if (active) {
      clearTimeout(active.timer);
      active.job.resolve(result);
    }

    try {
      worker.child.stdin?.end();
    } catch {
      // Ignore already closed stdin.
    }
    if (worker.child.exitCode === null && worker.child.signalCode === null) {
      try {
        worker.child.kill(signal);
      } catch {
        // Ignore race with process exit.
      }
      if (signal !== 'SIGKILL') {
        const escalation = setTimeout(() => {
          if (worker.child.exitCode === null && worker.child.signalCode === null) {
            try {
              worker.child.kill('SIGKILL');
            } catch {
              // Ignore race with process exit.
            }
          }
        }, 500);
        escalation.unref();
        void worker.exited.finally(() => clearTimeout(escalation));
      }
    }
  }
}

function parseResponse(value: unknown, expectedId: string): Rendered | undefined {
  if (!value || typeof value !== 'object') return undefined;
  const record = value as Record<string, unknown>;
  if (record.id !== expectedId) return undefined;
  if (typeof record.pdf === 'string' && record.code === undefined && record.crash === undefined) {
    return { kind: 'pdf', pdf: Buffer.from(record.pdf, 'base64') };
  }
  if (
    typeof record.code === 'string' &&
    typeof record.message === 'string' &&
    record.pdf === undefined &&
    record.crash === undefined
  ) {
    return { kind: 'refused', code: record.code, message: record.message };
  }
  if (typeof record.crash === 'string' && record.pdf === undefined && record.code === undefined) {
    return { kind: 'crash', message: record.crash };
  }
  return undefined;
}
