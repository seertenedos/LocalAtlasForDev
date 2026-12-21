import { expect, test } from '@playwright/test';
import { withMongo } from './stack';

const db = 'e2e_queries';

test.beforeAll(async () => {
  test.setTimeout(75_000);
  await withMongo(async (c) => {
    const d = c.db(db);
    await d.collection('orders').drop().catch(() => {});
    await d.collection('orders').insertMany(Array.from({ length: 500 }, (_, i) => ({ customerId: i % 25, total: i })));
    // The app turns profiling on for new databases every 30 seconds, so a database made just after that waits
    // the full 30. A query run before then is never recorded.
    await expect
      .poll(async () => (await d.command({ profile: -1 })).was, { timeout: 60_000, intervals: [1000] })
      .toBe(2);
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

  await page.goto('/');
  const scan = page.locator('#why-slow li', { hasText: 'without an index' });
  await expect(scan).toBeVisible({ timeout: 30_000 });
  await scan.getByRole('link', { name: 'Index advice' }).click();
  await expect(page).toHaveURL(/index-advice$/);
});

test('traffic from the search engine and backup tools is hidden until asked for', async ({ page }) => {
  const c = `internal_${Date.now()}`;
  await withMongo(async (client) => void (await client.db(db).collection(c).insertOne({ a: 1 })));
  await withMongo(async (client) => void (await client.db(db).collection(c).find({}).toArray()), 'mongodump');
  await page.goto('/slow-queries');
  await expect(async () => {
    await page.locator('#sq-internal').setChecked(false);
    await page.locator('#sq-internal').setChecked(true);
    await expect(page.getByText(`${db}.${c}`)).toBeVisible({ timeout: 6000 });
  }).toPass({ timeout: 30_000 });
  await page.locator('#sq-internal').uncheck();
  await expect(page.getByText(`${db}.${c}`)).toHaveCount(0);
});

test('clearing the slow query log empties it', async ({ page }) => {
  await page.goto('/slow-queries');
  // The page is readable before it is connected, and a click in that moment is lost, so click until it takes.
  await expect(async () => {
    await page.getByRole('button', { name: 'Clear and start again' }).click();
    await expect(page.getByText('No queries have been profiled yet').first()).toBeVisible({ timeout: 1000 });
  }).toPass({ timeout: 15_000 });
});
