import { expect, test } from '@playwright/test';

test('overview shows mongot, disk and charts', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1, name: 'Overview' })).toBeVisible();
  // Waits for the first poll, then mongot must be serving in the finished stack.
  await expect(page.getByText(/Search engine \(mongot\):/)).toContainText(/ready|serving/i);
  await expect(page.locator('[data-disk-status]').first()).toBeVisible();
  await expect(page.locator('section.charts')).toBeVisible();
  await expect(page.getByText('Disk used').first()).toBeVisible();
  // mongot's own JVM and CPU series, under the names a live mongot exposes (not the generic Micrometer names).
  await expect(page.getByText('mongot_jvm_memory_used_bytes').first()).toBeVisible({ timeout: 60_000 });
  await expect(page.getByText('mongot_process_cpu_usage').first()).toBeVisible();
});
