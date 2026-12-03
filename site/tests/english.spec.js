import { test, expect } from '@playwright/test';
import { readFile } from 'node:fs/promises';

const base = '/FactsPDF/';
const han = /[\u3400-\u9fff]/u;

// Even a Chinese browser starts in English unless the visitor explicitly chooses Chinese.
test.use({ locale: 'zh-CN', storageState: { cookies: [], origins: [] } });

test('first visit is English across headline metrics, table, and methodology', async ({ page }) => {
  const errors = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await page.goto(base);
  await expect(page).toHaveTitle('FactsPDF · Can I Render');
  await expect(page.locator('html')).toHaveAttribute('lang', 'en');
  await expect(page.locator('[data-score]')).toBeVisible();
  await expect(page.getByRole('searchbox')).toHaveAttribute('placeholder', /Search/);
  await expect(page.getByRole('button', { name: '中文', exact: true })).toBeVisible();
  expect(await page.locator('.table-wrap tbody').innerText()).not.toMatch(han);
  await page.locator('.method summary').click();
  expect(await page.locator('.method').innerText()).not.toMatch(han);
  expect(errors).toEqual([]);
});

test('English feature detail displays alternatives, diagnostics, WPT links, and closes cleanly', async ({ page }) => {
  await page.goto(base + '#feature=css.letter-spacing');
  const dialog = page.getByRole('dialog');
  await expect(dialog).toBeVisible();
  await expect(dialog).toContainText('css.letter-spacing');
  for (const selector of ['.detail-head', '.detail-grid']) {
    expect(await dialog.locator(selector).innerText()).not.toMatch(han);
  }
  await page.getByRole('button', { name: 'Close details', exact: true }).click();
  await expect(dialog).not.toBeVisible();
  await page.screenshot({ path: 'test-results/can-i-render-english-default.png', fullPage: true });
});

test('explicit language choice survives refresh and blocked storage still renders English', async ({ page }) => {
  await page.goto(base);
  await page.getByRole('button', { name: '中文', exact: true }).click();
  await expect(page.locator('html')).toHaveAttribute('lang', 'zh-CN');
  await page.reload();
  await expect(page.locator('html')).toHaveAttribute('lang', 'zh-CN');
  await page.getByRole('button', { name: 'English', exact: true }).click();
  await expect(page.locator('html')).toHaveAttribute('lang', 'en');
});

test('blocked localStorage does not stop English startup or toggling', async ({ page }) => {
  await page.addInitScript(() => {
    Object.defineProperty(window, 'localStorage', {
      get() {
        throw new DOMException('Storage blocked', 'SecurityError');
      },
    });
  });
  await page.goto(base);
  await expect(page.locator('[data-score]')).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('lang', 'en');
  await page.getByRole('button', { name: '中文', exact: true }).click();
  await expect(page.locator('html')).toHaveAttribute('lang', 'zh-CN');
});

test('load failures and retry use English for a new visitor', async ({ page }) => {
  await page.route('**/data/report.json', (route) => route.fulfill({ status: 503, body: 'unavailable' }));
  await page.goto(base);
  await expect(page.getByRole('alert')).toContainText('Unable to load compatibility report');
  expect(await page.getByRole('alert').innerText()).not.toMatch(han);
  await page.unroute('**/data/report.json');
  await page.getByRole('button', { name: 'Retry', exact: true }).click();
  await expect(page.locator('[data-score]')).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('lang', 'en');
});

test('downloaded report JSON matches built artifact bytes', async ({ page }) => {
  await page.goto(base);
  const pending = page.waitForEvent('download');
  await page.getByRole('link', { name: /Download measured report JSON/ }).click();
  const download = await pending;
  expect(download.suggestedFilename()).toBe('FactsPDF-report.json');
  expect(await readFile(await download.path())).toEqual(
    await readFile(new URL('../dist/data/report.json', import.meta.url)),
  );
});
