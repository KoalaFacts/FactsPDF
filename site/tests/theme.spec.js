import { test, expect } from '@playwright/test';

const base = '/FactsPDF/';

test('selected area remains readable through filtering, hover and clear', async ({ page }) => {
  await page.goto(base);
  await page.getByRole('searchbox').fill('margin-left');
  await page.getByLabel('区域筛选').selectOption('css');
  await expect(page.getByRole('button', { name: 'margin-left', exact: true })).toBeVisible();
  const selected = page.locator('.sidebar .category.selected');
  await expect(selected).toBeVisible();
  await expect(selected).toHaveCSS('color', 'rgb(36, 29, 22)');
  await expect(selected).toHaveCSS('background-color', 'rgb(217, 119, 54)');
  await selected.hover();
  await expect(selected).toHaveCSS('color', 'rgb(36, 29, 22)');
  await expect(selected).toHaveCSS('background-color', 'rgb(217, 119, 54)');
  await page.getByRole('button', { name: '清除筛选', exact: true }).first().click();
  await expect(page.getByRole('searchbox')).toHaveValue('');
  await expect(selected).toContainText('全部区域');
});

for (const width of [320, 390, 768, 1440]) {
  test(`measured report fits cleanly without sideways scrolling at ${width}px`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 });
    await page.goto(base + '#area=css');
    await expect(page.locator('.table-wrap tbody tr')).toHaveCount(25);
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1)).toBe(true);
    const row = page.locator('.table-wrap tbody tr').first();
    const box = await row.boundingBox();
    expect(box.x + box.width).toBeLessThanOrEqual(width + 1);
    await page.getByRole('button', { name: 'English', exact: true }).click();
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1)).toBe(true);
  });
}

test('status bar buttons keep textual labels and dialog opens via search', async ({ page }) => {
  await page.goto(base);
  for (const status of ['full', 'partial', 'none', 'unverified', 'no-effect']) {
    await expect(page.locator('.stat.' + status)).toHaveAttribute('aria-pressed', 'false');
    await expect(page.locator('.stat.' + status)).not.toHaveText(/^\d+$/);
  }
  await page.keyboard.press('/');
  await expect(page.getByRole('searchbox')).toBeFocused();
  await page.getByRole('searchbox').fill('border-style');
  await page.getByRole('button', { name: 'border-style', exact: true }).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).not.toBeVisible();
});

test('report load failure offers an accessible high-contrast retry action', async ({ page }) => {
  await page.route('**/data/report.json', (route) => route.fulfill({ status: 503, body: 'unavailable' }));
  await page.goto(base);
  const retry = page.getByRole('button', { name: '重试', exact: true });
  await expect(retry).toBeVisible();
  const getContrast = () =>
    retry.evaluate((el) => {
      const style = getComputedStyle(el);
      const luminosity = (color) => {
        const rgb = color.match(/\d+/g).slice(0, 3).map(Number).map((n) => n / 255);
        const linear = rgb.map((n) => (n <= 0.04045 ? n / 12.92 : Math.pow((n + 0.055) / 1.055, 2.4)));
        return linear[0] * 0.2126 + linear[1] * 0.7152 + linear[2] * 0.0722;
      };
      const a = luminosity(style.color);
      const b = luminosity(style.backgroundColor);
      return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
    });
  expect(await getContrast()).toBeGreaterThanOrEqual(4.5);
  await retry.hover();
  expect(await getContrast()).toBeGreaterThanOrEqual(4.5);
  await page.unroute('**/data/report.json');
  await retry.click();
  await expect(page.locator('[data-score]')).toBeVisible();
});
