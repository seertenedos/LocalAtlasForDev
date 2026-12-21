import { expect, test } from '@playwright/test';
import { mongosh } from './stack';

const db = 'e2e_queries';

test.beforeAll(() => {
  mongosh(`
    const d = db.getSiblingDB('${db}');
    d.orders.drop();
    d.orders.insertMany(Array.from({ length: 500 }, (_, i) => ({ customerId: i % 25, total: i })));
    d.setProfilingLevel(2);
    d.orders.find({ customerId: 7 }).sort({ total: -1 }).toArray();`);
});

test.afterAll(() => {
  mongosh(`db.getSiblingDB('${db}').dropDatabase()`);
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
