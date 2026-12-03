import { test, expect } from '@playwright/test';
import { readFile } from 'node:fs/promises';

const base = '/FactsPDF/';

test('loads computed report using local npm-built assets without console errors', async ({ page }) => {
  const errors = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await page.goto(base);
  await expect(page.getByRole('heading', { name: 'Can I Render', exact: true })).toBeVisible();
  await expect(page).toHaveTitle('FactsPDF · Can I Render');

  const report = JSON.parse(await readFile(new URL('../dist/data/report.json', import.meta.url), 'utf8'));
  await expect(page.locator('[data-score]')).toHaveText(`${(report.summary.score * 100).toFixed(1)}%`);
  await expect(page.locator('[data-feature-count]')).toHaveText(String(report.summary.featuresTotal));
  await expect(page.getByRole('searchbox')).toBeVisible();
  await expect(page.locator('.table-wrap tbody tr')).toHaveCount(25);
  expect(errors).toEqual([]);
});

test('deep detail links and reload preserve feature dialog', async ({ page }) => {
  await page.goto(base);
  await page.getByRole('searchbox').fill('border-style');
  await page.getByRole('button', { name: 'border-style', exact: true }).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await expect(page.locator('#detail-title')).toHaveText('border-style');
  await page.reload();
  await expect(page.getByRole('dialog')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).not.toBeVisible();
  expect(page.url()).not.toContain('feature=');
});

test('literal search cannot inject markup and empty state resets cleanly', async ({ page }) => {
  await page.goto(base);
  await page.getByRole('searchbox').fill('<img src=x onerror=alert(1)>');
  await expect(page.getByTestId('empty')).toBeVisible();
  await expect(page.locator('img')).toHaveCount(0);
  await page.getByRole('button', { name: '清除筛选', exact: true }).first().click();
  await expect(page.locator('.table-wrap tbody tr')).toHaveCount(25);
});

test('area, status filters, language switch, and CSV export work together', async ({ page }) => {
  await page.goto(base);
  await page.getByLabel('区域筛选').selectOption('css');
  await page.getByLabel('支持状态筛选').selectOption('partial');
  const count = Number(await page.locator('.results-heading h2 span').textContent());
  expect(count).toBeGreaterThan(0);

  await page.getByRole('button', { name: 'English', exact: true }).click();
  await expect(page.getByRole('searchbox')).toHaveAttribute('placeholder', /Search/);
  const downloadPromise = page.waitForEvent('download');
  await page.getByRole('button', { name: 'Export filtered CSV ↓', exact: true }).click();
  const saved = await downloadPromise;
  expect(saved.suggestedFilename()).toMatch(/\.csv$/);

  const { csv, filterFeatures } = await import('../src/model.ts');
  const report = JSON.parse(await readFile(new URL('../dist/data/report.json', import.meta.url), 'utf8'));
  const expected = csv(filterFeatures(report.features, { area: 'css', status: 'partial' }));
  expect(await readFile(await saved.path(), 'utf8')).toBe(expected);
});

test('WPT specs, Product, and Project sections render verified data outside score', async ({ page }) => {
  await page.goto(base);
  await page.getByRole('tab', { name: /WPT/ }).click();
  await expect(page.locator('.data-table tbody tr')).toHaveCount(68);
  await page.getByRole('tab', { name: /产品能力/ }).click();
  await expect(page.locator('.data-table tbody tr')).toHaveCount(36);
  await expect(page.locator('.data-table a[href*="github.com/KoalaFacts/FactsPDF"]').first()).toBeVisible();
  await page.getByRole('tab', { name: /项目用例/ }).click();
  await expect(page.getByText('tests/compat/known-gaps.json')).toBeVisible();
});

test('report load failure is visible and retry recovers', async ({ page }) => {
  await page.route('**/data/report.json', (r) => r.fulfill({ status: 500, body: 'error' }));
  await page.goto(base);
  await expect(page.getByRole('alert')).toContainText('无法加载');
  await page.unroute('**/data/report.json');
  await page.getByRole('button', { name: '重试', exact: true }).click();
  await expect(page.locator('[data-score]')).toBeVisible();
});

test('mobile report JSON download remains visible and byte-identical', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(base);
  const link = page.getByRole('link', { name: /下载实测报告 JSON/ });
  await expect(link).toBeVisible();
  const pending = page.waitForEvent('download');
  await link.click();
  const download = await pending;
  expect(download.suggestedFilename()).toBe('FactsPDF-report.json');
  expect(await readFile(await download.path())).toEqual(
    await readFile(new URL('../dist/data/report.json', import.meta.url)),
  );
  await page.screenshot({ path: 'test-results/compatibility-mobile.png', fullPage: true });
});

test('detail Back and Forward restore the filtered list and dialog', async ({ page }) => {
  await page.goto(base);
  await page.getByRole('searchbox').fill('border-style');
  await page.getByRole('button', { name: 'border-style', exact: true }).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await page.goBack();
  await expect(page.getByRole('dialog')).not.toBeVisible();
  await expect(page.getByRole('searchbox')).toHaveValue('border-style');
  await page.goForward();
  await expect(page.getByRole('dialog')).toBeVisible();
  await expect(page.locator('#detail-title')).toHaveText('border-style');
});

test('uppercase identifier search works in Turkish locale', async ({ browser }) => {
  const context = await browser.newContext({ locale: 'tr-TR' });
  try {
    const page = await context.newPage();
    await page.goto('http://127.0.0.1:4173' + base);
    await page.getByRole('searchbox').fill('CSS.WIDTH');
    await expect(page.getByRole('button', { name: 'width', exact: true })).toBeVisible();
  } finally {
    await context.close();
  }
});
