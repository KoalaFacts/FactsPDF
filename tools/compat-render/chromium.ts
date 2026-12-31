import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { extname, join } from 'node:path';
import { chromium, type Browser, type Page, type Route } from 'playwright';
import type { Raster } from './compare.ts';
import { hostPlatform, writeFontConfig, type Environment } from './environment.ts';
import type { Resource } from './host.ts';
import { embeddedFonts, pageFonts, postScriptName, type PageFonts } from './page-fonts.ts';
import { hash, type Store } from './store.ts';

export const DPI = 144;
export const PRINT_OPTIONS = {
  preferCSSPageSize: true,
  printBackground: true,
  displayHeaderFooter: false,
} as const;

export const WPT_PRINT_OPTIONS = {
  width: '210mm',
  height: '297mm',
  margin: { top: '0.5in', right: '0.5in', bottom: '0.5in', left: '0.5in' },
  preferCSSPageSize: true,
  printBackground: true,
  displayHeaderFooter: false,
} as const;

export interface PrintRequestOptions {
  urlPath?: string;
  contentType?: string;
  printOptions?: Record<string, unknown>;
}

const ORIGIN = 'http://compat.invalid';
const PDFJS_DIR = join(import.meta.dirname, 'node_modules/pdfjs-dist');
const MAX_PDF_BYTES = 64 * 1024 * 1024;
const MAX_RASTER_PAGES = 64;
const MAX_PAGE_PIXELS = 25_000_000;
const MAX_TOTAL_RASTER_BYTES = 256 * 1024 * 1024;

function contentTypeFor(filePath: string): string {
  switch (extname(filePath).toLowerCase()) {
    case '.html':
    case '.htm':
      return 'text/html; charset=utf-8';
    case '.xhtml':
    case '.xht':
      return 'application/xhtml+xml; charset=utf-8';
    case '.png':
      return 'image/png';
    case '.jpg':
    case '.jpeg':
      return 'image/jpeg';
    case '.gif':
      return 'image/gif';
    case '.webp':
      return 'image/webp';
    case '.bmp':
      return 'image/bmp';
    case '.ico':
      return 'image/x-icon';
    case '.svg':
      return 'image/svg+xml';
    case '.css':
      return 'text/css; charset=utf-8';
    case '.woff2':
      return 'font/woff2';
    case '.woff':
      return 'font/woff';
    case '.ttf':
      return 'font/ttf';
    case '.otf':
      return 'font/otf';
    default:
      return 'application/octet-stream';
  }
}

interface ReaderWaiter {
  resolve: (page: Page) => void;
  reject: (reason: unknown) => void;
}

export class Chromium {
  readonly version: string;
  private readonly browser: Browser;
  private readonly env: Environment;
  private readonly platform = hostPlatform();
  private readonly fonts: PageFonts | undefined;
  private readonly store: Store;
  private readonly workDir: string;
  private readonly resourceDigestCache = new Map<string, string>();
  private readonly readerPool: Page[] = [];
  private readonly readerWaiters: ReaderWaiter[] = [];
  private readonly maxReaders: number;
  private activeReaders = 0;
  private closed = false;

  private constructor(browser: Browser, env: Environment, store: Store, workDir: string, maxReaders: number) {
    this.browser = browser;
    this.version = browser.version();
    this.env = env;
    this.fonts = this.platform === 'linux' ? undefined : pageFonts(env, ORIGIN);
    this.store = store;
    this.workDir = workDir;
    this.maxReaders = maxReaders;
  }

  static async launch(
    env: Environment,
    store: Store,
    options: { concurrency?: number } = {},
  ): Promise<Chromium> {
    const maxReaders = options.concurrency ?? 4;
    if (!Number.isInteger(maxReaders) || maxReaders < 1) {
      throw new RangeError('Chromium concurrency must be a positive integer.');
    }

    const workDir = mkdtempSync(join(tmpdir(), 'factspdf-chromium-'));
    try {
      const fcPath = join(workDir, 'fonts.conf');
      writeFontConfig(fcPath, env, join(workDir, 'fc-cache'));

      // Headless Chromium on Linux otherwise rounds glyph advances to whole pixels, which no printed page does.
      const browser = await chromium.launch({
        args: ['--font-render-hinting=none'],
        env: { ...process.env, FONTCONFIG_FILE: fcPath },
      });
      return new Chromium(browser, env, store, workDir, maxReaders);
    } catch (error) {
      rmSync(workDir, { recursive: true, force: true });
      throw error;
    }
  }

  private resourceDigest(filePath: string): string {
    let digest = this.resourceDigestCache.get(filePath);
    if (!digest) {
      digest = hash('chrome-res-v1', readFileSync(filePath));
      this.resourceDigestCache.set(filePath, digest);
    }
    return digest;
  }

  pageKey(html: string, resources: readonly Resource[] = [], options?: PrintRequestOptions): string {
    const key = this.linuxPageKey(html, resources, options);
    return this.fonts ? hash('page-fonts-v2', this.platform, JSON.stringify(this.fonts.rules), key) : key;
  }

  private linuxPageKey(html: string, resources: readonly Resource[], options?: PrintRequestOptions): string {
    if (!options) {
      const parts: (string | Uint8Array)[] = [
        'chrome-pdf-v1',
        this.version,
        this.env.fontsHash,
        JSON.stringify(PRINT_OPTIONS),
        html,
      ];
      for (const resource of resources) {
        parts.push(resource.kind, resource.name, readFileSync(resource.path));
      }
      return hash(...parts);
    }

    const printOptions = options.printOptions ?? PRINT_OPTIONS;
    const parts: (string | Uint8Array)[] = [
      'chrome-pdf-wpt-v1',
      this.version,
      this.env.fontsHash,
      options.urlPath ?? '/',
      options.contentType ?? 'text/html; charset=utf-8',
      JSON.stringify(printOptions),
      html,
    ];
    for (const resource of resources) {
      parts.push(resource.kind, resource.name, resource.url ?? '', this.resourceDigest(resource.path));
    }
    return hash(...parts);
  }

  async print(
    html: string,
    resources: readonly Resource[] = [],
    options?: PrintRequestOptions,
  ): Promise<Buffer | undefined> {
    if (this.closed) throw new Error('Chromium is closed.');
    const key = this.pageKey(html, resources, options);
    const cached = this.store.get(key);
    if (cached !== undefined) return cached;

    const urlPath = (options?.urlPath ?? '').replace(/^\/+/, '');
    const pageUrl = new URL(urlPath, `${ORIGIN}/`).href;
    const contentType = options?.contentType ?? 'text/html; charset=utf-8';
    const pdfOptions = options?.printOptions ?? PRINT_OPTIONS;

    let pdf: Buffer | undefined;
    for (let attempt = 0; attempt < 2; attempt++) {
      if (this.closed) throw new Error('Chromium is closed.');
      let page: Page | undefined;
      try {
        page = await this.openPrinter(
          resources,
          options ? { url: pageUrl, contentType, body: html } : undefined,
        );
        if (options) {
          await page.goto(pageUrl, { waitUntil: 'load' });
        } else {
          await page.goto(`${ORIGIN}/`);
          await page.setContent(html, { waitUntil: 'load' });
        }
        if (this.fonts) {
          for (const frame of page.frames()) {
            await frame.evaluate(async (rules) => {
              // Adopted sheets win over the document's own, so leave the families it declares itself alone.
              const own = new Set([...document.fonts].map((face) => face.family.replace(/^["']|["']$/g, '').toLowerCase()));
              const sheet = new CSSStyleSheet();
              sheet.replaceSync(rules.filter((rule) => !own.has(rule.family.toLowerCase())).map((rule) => rule.css).join('\n'));
              document.adoptedStyleSheets = [sheet, ...document.adoptedStyleSheets];
              // Lay out once, so that the fonts the document uses start loading.
              document.documentElement?.getBoundingClientRect();
              await document.fonts.ready;
            }, this.fonts.rules);
          }
        }
        await page.evaluate(() => document.fonts.ready.then(() => undefined));
        pdf = await page.pdf(pdfOptions);
        break;
      } catch {
        // Retry once on transient Playwright print failure, then return undefined.
      } finally {
        if (page) await page.close().catch(() => undefined);
      }
    }
    if (pdf === undefined || pdf.length > MAX_PDF_BYTES) return undefined;
    if (this.foreignFonts(pdf, resources).length === 0) this.store.put(key, pdf);
    return pdf;
  }

  /** Fonts Chrome printed with that neither the environment nor the case supplied; always none on Linux, where Fontconfig offers no others. */
  foreignFonts(pdf: Buffer, resources: readonly Resource[] = []): string[] {
    if (!this.fonts) return [];
    const supplied = resources.filter((resource) => resource.kind === 'font').map((resource) => postScriptName(resource.path));
    return embeddedFonts(pdf).filter((name) => !this.fonts!.names.has(name) && !supplied.includes(name));
  }

  /** `offset` moves the page by that many raster pixels to the right and down. */
  async raster(pdf: Buffer, pageNumbers?: readonly number[], offset = 0): Promise<Raster[]> {
    if (this.closed) throw new Error('Chromium is closed.');
    if (pdf.length > MAX_PDF_BYTES) {
      throw new Error(`PDF exceeds ${MAX_PDF_BYTES} bytes (${pdf.length}).`);
    }
    const reader = await this.borrowReader();
    try {
      try {
        const numPages = await reader.evaluate(
          async ({ base64 }) => {
            const state = globalThis as Record<string, any>;
            if (state.__activePdf?.loading) {
              await state.__activePdf.loading.destroy().catch(() => undefined);
              state.__activePdf = undefined;
            }
            const library = state.pdfjs;
            const bytes = Uint8Array.from(atob(base64), (character) => character.charCodeAt(0));
            const loading = library.getDocument({ data: bytes, disableFontFace: true });
            const pdfDocument = await loading.promise;
            state.__activePdf = { loading, pdfDocument };
            return pdfDocument.numPages as number;
          },
          { base64: pdf.toString('base64') },
        );

        if (!pageNumbers && numPages > MAX_RASTER_PAGES) {
          throw new Error(`PDF exceeds ${MAX_RASTER_PAGES} pages (${numPages}).`);
        }
        const selected = pageNumbers ?? Array.from({ length: numPages }, (_, index) => index + 1);
        for (const number of selected) {
          if (!Number.isInteger(number) || number < 1 || number > numPages) {
            throw new Error(`Raster page ${number} is outside PDF page count ${numPages}.`);
          }
        }

        const rasters: Raster[] = [];
        let totalBytes = 0;
        for (const number of selected) {
          const page = await reader.evaluate(
            async ({ pageNumber, dpi, maxPagePixels, offset }) => {
              const state = globalThis as Record<string, any>;
              const pdfDocument = state.__activePdf.pdfDocument;
              const pdfPage = await pdfDocument.getPage(pageNumber);
              try {
                const viewport = pdfPage.getViewport({ scale: dpi / 72 });
                const width = Math.round(viewport.width);
                const height = Math.round(viewport.height);
                if (width <= 0 || height <= 0 || width * height > maxPagePixels) {
                  throw new Error(`Page ${pageNumber} raster dimensions exceed safe limit (${width}x${height}).`);
                }
                const canvas = document.createElement('canvas');
                canvas.width = width;
                canvas.height = height;
                await pdfPage.render({ canvas, viewport, transform: offset === 0 ? undefined : [1, 0, 0, 1, offset, offset] }).promise;
                const pixels = canvas.getContext('2d')!.getImageData(0, 0, canvas.width, canvas.height).data;
                let binary = '';
                for (let at = 0; at < pixels.length; at += 32768) {
                  binary += String.fromCharCode(...pixels.subarray(at, at + 32768));
                }
                return { width: canvas.width, height: canvas.height, base64: btoa(binary) };
              } finally {
                pdfPage.cleanup();
              }
            },
            { pageNumber: number, dpi: DPI, maxPagePixels: MAX_PAGE_PIXELS, offset },
          );

          const data = Buffer.from(page.base64, 'base64');
          totalBytes += data.length;
          if (totalBytes > MAX_TOTAL_RASTER_BYTES) {
            throw new Error(`PDF rasterized bytes exceed ${MAX_TOTAL_RASTER_BYTES} (${totalBytes}).`);
          }
          rasters.push({ width: page.width, height: page.height, data });
        }
        return rasters;
      } finally {
        await reader
          .evaluate(async () => {
            const state = globalThis as Record<string, any>;
            const active = state.__activePdf;
            state.__activePdf = undefined;
            await active?.loading?.destroy();
          })
          .catch(() => undefined);
      }
    } finally {
      this.releaseReader(reader);
    }
  }

  async supports(queries: Readonly<Record<string, string>>): Promise<Record<string, boolean>> {
    if (this.closed) throw new Error('Chromium is closed.');
    const reader = await this.borrowReader();
    try {
      return await reader.evaluate((entries) => {
        const result: Record<string, boolean> = {};
        for (const [key, query] of entries) {
          try {
            result[key] = query.startsWith('selector(') ? CSS.supports(query) : CSS.supports(`(${query})`);
          } catch {
            result[key] = false;
          }
        }
        return result;
      }, Object.entries(queries));
    } finally {
      this.releaseReader(reader);
    }
  }

  async close(): Promise<void> {
    if (this.closed) return;
    this.closed = true;
    while (this.readerWaiters.length > 0) {
      const waiter = this.readerWaiters.shift()!;
      waiter.reject(new Error('Chromium closed while waiting for reader.'));
    }
    this.readerPool.length = 0;
    try {
      await this.browser.close();
    } finally {
      rmSync(this.workDir, { recursive: true, force: true });
    }
  }

  private async openPrinter(
    resources: readonly Resource[],
    documentRoute?: { url: string; contentType: string; body: string },
  ): Promise<Page> {
    const page = await this.browser.newPage();
    try {
      const baseUrl = documentRoute?.url ?? `${ORIGIN}/`;
      const resourceMap = new Map<string, string>();
      for (const resource of resources) {
        if (resource.url) {
          try {
            resourceMap.set(new URL(resource.url, `${ORIGIN}/`).href, resource.path);
          } catch {
            // Ignore malformed URLs.
          }
          continue;
        }
        resourceMap.set(resource.name, resource.path);
        try {
          resourceMap.set(new URL(resource.name, baseUrl).href, resource.path);
        } catch {
          // Ignore non-URL resource names.
        }
      }

      if (this.fonts) {
        const session = await page.context().newCDPSession(page);
        await session.send('Page.setFontFamilies', { fontFamilies: this.fonts.families });
      }
      await page.route('**/*', async (route: Route) => {
        const url = route.request().url();
        const font = this.fonts?.files.get(url.slice(ORIGIN.length));
        if (font !== undefined) return route.fulfill({ path: font, contentType: 'font/ttf' });
        if (documentRoute && url === documentRoute.url) {
          return route.fulfill({ contentType: documentRoute.contentType, body: documentRoute.body });
        }
        if (!documentRoute && url === `${ORIGIN}/`) {
          return route.fulfill({ contentType: 'text/html', body: '<!doctype html>' });
        }
        const mapped = resourceMap.get(url);
        if (mapped !== undefined) {
          return route.fulfill({ path: mapped, contentType: contentTypeFor(mapped) });
        }
        return route.abort();
      });
      return page;
    } catch (error) {
      await page.close().catch(() => undefined);
      throw error;
    }
  }

  private borrowReader(): Promise<Page> {
    if (this.closed) return Promise.reject(new Error('Chromium is closed.'));
    return new Promise<Page>((resolve, reject) => {
      this.readerWaiters.push({ resolve, reject });
      this.pumpReaders();
    });
  }

  private releaseReader(page: Page): void {
    if (this.closed || page.isClosed()) {
      this.activeReaders = Math.max(0, this.activeReaders - 1);
      if (!page.isClosed()) void page.close().catch(() => undefined);
    } else {
      this.readerPool.push(page);
    }
    this.pumpReaders();
  }

  private pumpReaders(): void {
    while (!this.closed && this.readerWaiters.length > 0) {
      const pooled = this.readerPool.pop();
      if (pooled) {
        if (pooled.isClosed()) {
          this.activeReaders = Math.max(0, this.activeReaders - 1);
          continue;
        }
        this.readerWaiters.shift()!.resolve(pooled);
        continue;
      }

      if (this.activeReaders >= this.maxReaders) return;
      this.activeReaders++;
      void this.createReader().then(
        (page) => {
          if (this.closed) {
            this.activeReaders = Math.max(0, this.activeReaders - 1);
            void page.close().catch(() => undefined);
            return;
          }
          const waiter = this.readerWaiters.shift();
          if (waiter) waiter.resolve(page);
          else this.readerPool.push(page);
          this.pumpReaders();
        },
        (error) => {
          this.activeReaders = Math.max(0, this.activeReaders - 1);
          const waiter = this.readerWaiters.shift();
          if (waiter) waiter.reject(error);
          this.pumpReaders();
        },
      );
      return;
    }
  }

  private async createReader(): Promise<Page> {
    const page = await this.browser.newPage();
    try {
      await page.route('**/*', async (route: Route) => {
        const url = new URL(route.request().url());
        if (url.origin !== ORIGIN) return route.abort();
        if (url.pathname === '/') return route.fulfill({ contentType: 'text/html', body: '<!doctype html>' });
        const [, folder, ...rest] = url.pathname.split('/');
        if (folder !== 'pdfjs' || rest.includes('..')) return route.fulfill({ status: 404 });
        return route.fulfill({
          path: join(PDFJS_DIR, ...rest),
          contentType:
            url.pathname.endsWith('js') || url.pathname.endsWith('mjs')
              ? 'text/javascript'
              : 'application/octet-stream',
        });
      });
      await page.goto(`${ORIGIN}/`);
      await page.evaluate(async (origin) => {
        const library = await import(`${origin}/pdfjs/build/pdf.min.mjs`);
        library.GlobalWorkerOptions.workerSrc = `${origin}/pdfjs/build/pdf.worker.min.mjs`;
        (globalThis as Record<string, unknown>).pdfjs = library;
      }, ORIGIN);
      return page;
    } catch (error) {
      await page.close().catch(() => undefined);
      throw error;
    }
  }
}
