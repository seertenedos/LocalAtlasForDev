import { expect, test } from '@playwright/test';

test('overview shows mongot, disk and charts', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1, name: 'Overview' })).toBeVisible();
  // Waits for the first poll, then mongot must be serving in the finished stack.
  await expect(page.getByText(/Search engine \(mongot\):/)).toContainText(/ready|serving/i);
  await expect(page.locator('[data-disk-status]').first()).toBeVisible();
  await expect(page.locator('section.charts')).toBeVisible();
  await expect(page.getByText('Disk used').first()).toBeVisible();
});
