import { expect, test } from '@playwright/test';

test('setup page reports everything set up with the server version', async ({ page }) => {
  await page.goto('/setup');
  await expect(page.getByText('Everything is set up.')).toBeVisible({ timeout: 60_000 });
  await expect(page.locator('[data-test="mongod-version"]')).toHaveText(/^9\./);
});
