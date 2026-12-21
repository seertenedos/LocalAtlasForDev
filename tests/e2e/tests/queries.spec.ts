import { expect, test } from '@playwright/test';
import { withMongo } from './stack';

const db = 'e2e_queries';

test.beforeAll(async () => {
  await withMongo(async (c) => {
    const d = c.db(db);
    await d.collection('orders').drop().catch(() => {});
    await d.collection('orders').insertMany(Array.from({ length: 500 }, (_, i) => ({ customerId: i % 25, total: i })));
    // The app turns profiling on for new databases and may recreate system.profile while doing so;
    // wait for that to settle instead of racing it.
    for (let i = 0; i < 20; i++) {
      if ((await d.command({ profile: -1 })).was === 2) break;
      await new Promise((r) => setTimeout(r, 1500));
    }
    await d.collection('orders').find({ customerId: 7 }).sort({ total: -1 }).toArray();
  });
});

test.afterAll(async () => {
  await withMongo((c) => c.db(db).dropDatabase());
});

test('a collection scan shows on Slow queries and gets an index suggestion', async ({ page }) => {
  await page.goto('/slow-queries');
  await expect(page.getByText('customerId').first()).toBeVisible({ timeout: 60_000 });
  await expect(page.getByText('Collection scan').first()).toBeVisible();

  await page.goto('/index-advice');
  await expect(page.getByText('customerId: 1, total: -1').first()).toBeVisible({ timeout: 30_000 });
});

test('clearing the slow query log empties it', async ({ page }) => {
  await page.goto('/slow-queries');
  await page.getByRole('button', { name: 'Clear and start again' }).click();
  await expect(page.getByText('No queries have been profiled yet').first()).toBeVisible();
});
