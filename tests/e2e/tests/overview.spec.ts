import { expect, test } from '@playwright/test';

test('overview shows the state of the stack and live charts', async ({ page }) => {
  test.setTimeout(120_000);
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1, name: 'Overview' })).toBeVisible();
  // Waits for the first poll, then both must be up in the finished stack.
  await expect(page.locator('[data-card="Database"]')).toContainText('Running', { timeout: 60_000 });
  await expect(page.locator('[data-card="Search"]')).toContainText('Ready', { timeout: 60_000 });
  await expect(page.locator('[data-card="Disk"]')).toContainText('% used');
  await expect(page.locator('[data-card="Needs attention"]')).toBeVisible();
  // Figures read from a live mongod and mongot, under the names those versions really use.
  for (const series of ['mongod:commands_per_second', 'mongod:docs_examined_per_second', 'mongod:connections',
    'mongod:cache_used_bytes', 'mongod:queued', 'mongot:heap_used_bytes', 'mongot:cpu_percent']) {
    await expect(page.locator(`figure[data-series="${series}"] path[data-points*=" "]`).first()).toBeAttached({ timeout: 40_000 });
  }
  await expect(page.locator('figure[data-series="mongot:heap_used_bytes"] [data-chart-latest]')).toHaveText(/ of \d/);
  // mongot's own series sit in a closed section, with short readable titles.
  await page.locator('#more-search-charts summary').click();
  await expect(page.locator('figure[data-series^="mongot:mongot_jvm_memory_used_bytes"]').first()).toBeVisible();
  await expect(page.getByText(/^mongot heap: /).first()).toBeVisible();
  await expect(page.getByText('mongot_jvm_memory_used_bytes')).toHaveCount(0);
  // Memory and disk, database vs search, read from a live mongod and mongot.
  const resources = page.locator('#resources');
  await expect(resources.locator('tr[data-row="resident"] td').nth(0)).toHaveText(/\d+(\.\d)? (MB|GB)/, { timeout: 60_000 });
  await expect(resources.locator('tr[data-row="resident"] td').nth(1)).toHaveText(/\d+(\.\d)? (MB|GB)/);
  await expect(resources.locator('tr[data-row="cache"] td').nth(1)).toContainText(' of ');
});

test('charts show values under the pointer and for the arrow keys, and change range', async ({ page }) => {
  await page.goto('/');
  const chart = page.locator('figure[data-series="mongod:connections"] svg');
  await chart.hover({ timeout: 40_000 });
  await expect(page.locator('.chart-tip')).toHaveText(/^\d\d:\d\d:\d\d\d+$/);
  await page.mouse.move(0, 0);
  await expect(page.locator('.chart-tip')).toHaveCount(0);

  const range = page.getByRole('button', { name: '15 minutes' });
  await expect(async () => {
    await range.click();
    await expect(range).toHaveAttribute('aria-pressed', 'true', { timeout: 1000 });
  }).toPass({ timeout: 15_000 });

  // The left arrow steps back from the newest point. The chart may refresh in between, so try again until it matches.
  await expect(async () => {
    await chart.focus();
    await page.keyboard.press('Escape');
    await page.keyboard.press('ArrowLeft');
    const expected = await chart.evaluate((svg: SVGElement) => {
      const points = svg.querySelector<SVGElement>('path[data-points]')!.dataset.points!.split(' ');
      const at = new Date((Number(svg.dataset.from) + Number(points[points.length - 2].split(',')[0])) * 1000);
      return [at.getHours(), at.getMinutes(), at.getSeconds()].map((n) => String(n).padStart(2, '0')).join(':');
    });
    await expect(page.locator('.chart-tip div').first()).toHaveText(expected, { timeout: 500 });
  }).toPass({ timeout: 15_000 });
});

test('overview fits a phone screen', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 800 });
  await page.goto('/');
  await expect(page.locator('#resources table').first()).toBeVisible({ timeout: 40_000 });
  expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0);
});
