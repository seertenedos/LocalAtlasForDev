import { expect, test } from '@playwright/test';

test('backups page renders', async ({ page }) => {
  await page.goto('/backups');
  await expect(page.getByRole('heading', { level: 1, name: 'Backups' })).toBeVisible();
});
