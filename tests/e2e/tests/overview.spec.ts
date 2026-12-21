import { expect, test } from '@playwright/test';

test('overview shows mongot, disk and charts', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1, name: 'Overview' })).toBeVisible();
  // Waits for the first poll, then mongot must be serving in the finished stack.
  await expect(page.getByText(/Search engine \(mongot\):/)).toContainText(/:\s*ready/i);
  await expect(page.locator('[data-disk-status]').first()).toBeVisible();
  await expect(page.locator('section.charts')).toBeVisible();
  await expect(page.getByText('Disk used').first()).toBeVisible();
  // mongot's own JVM and CPU series, under the names a live mongot exposes (not the generic Micrometer names),
  // shown with short readable titles.
  await expect(page.locator('figure[data-series^="mongot:mongot_jvm_memory_used_bytes"]').first()).toBeVisible({ timeout: 60_000 });
  await expect(page.locator('figure[data-series^="mongot:mongot_process_cpu_usage"]').first()).toBeVisible();
  await expect(page.getByText(/^mongot heap: /).first()).toBeVisible();
  await expect(page.getByText('mongot_jvm_memory_used_bytes')).toHaveCount(0);
  // Memory and disk, database vs search, read from a live mongod and mongot.
  const resources = page.locator('#resources');
  await expect(resources.locator('tr[data-row="resident"] td').nth(0)).toHaveText(/\d+(\.\d)? (MB|GB)/, { timeout: 60_000 });
  await expect(resources.locator('tr[data-row="resident"] td').nth(1)).toHaveText(/\d+(\.\d)? (MB|GB)/);
  await expect(resources.locator('tr[data-row="cache"] td').nth(1)).toContainText(' of ');
});
