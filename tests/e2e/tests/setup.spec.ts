import { expect, test } from '@playwright/test';

test('setup page reports everything set up with the server version', async ({ page }) => {
  await page.goto('/setup');
  await expect(page.getByText('Everything is set up.')).toBeVisible({ timeout: 60_000 });
  await expect(page.locator('[data-test="mongod-version"]')).toHaveText(/^9\./);
});

test.describe('in another time zone', () => {
  test.use({ timezoneId: 'Australia/Sydney' });

  test('times are shown in the time zone of the browser', async ({ page }) => {
    await page.goto('/setup');
    const time = page.locator('time[data-local-time]').first();
    await expect(time).toHaveAttribute('title', / UTC$/);
    // A background check can move the time between two reads, so read both again until they agree.
    await expect(async () => {
      const utc = new Date((await time.getAttribute('datetime'))!);
      const local = new Intl.DateTimeFormat('en-GB', { timeZone: 'Australia/Sydney', timeStyle: 'medium' }).format(utc);
      await expect(time).toHaveText(local, { timeout: 500 });
    }).toPass({ timeout: 10_000 });
  });
});
