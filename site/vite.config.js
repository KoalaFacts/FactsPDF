import { defineConfig } from 'vite';
import { purity } from '@purityjs/vite-plugin';

export default defineConfig({
  base: '/FactsPDF/',
  plugins: [
    purity(),
    {
      name: 'measured-report-asset',
      configureServer(server) {
        server.middlewares.use('/FactsPDF/data/report.json', async (_req, res) => {
          const [{ validateReport }, { buildRepoReport }] = await Promise.all([
            import('./src/model.ts'),
            import('./scripts/report-source.ts'),
          ]);
          const report = validateReport(buildRepoReport());
          res.setHeader('Content-Type', 'application/json; charset=utf-8');
          res.end(`${JSON.stringify(report)}\n`);
        });
      },
      async generateBundle() {
        const [{ validateReport }, { buildRepoReport, collectDifferPngAssets }] = await Promise.all([
          import('./src/model.ts'),
          import('./scripts/report-source.ts'),
        ]);
        const differsDir = process.env.FACTSPDF_DIFFERS_DIR || undefined;
        const report = validateReport(buildRepoReport({ differsDir }));
        this.emitFile({
          type: 'asset',
          fileName: 'data/report.json',
          source: `${JSON.stringify(report)}\n`,
        });
        for (const asset of collectDifferPngAssets(differsDir)) {
          this.emitFile({
            type: 'asset',
            fileName: asset.fileName,
            source: asset.source,
          });
        }
      },
    },
  ],
  define: { __SITE_COMMIT__: JSON.stringify(process.env.GITHUB_SHA || 'local') },
  build: { target: 'es2022', sourcemap: false },
});
