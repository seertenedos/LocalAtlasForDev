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
  const query = page.getByRole('row').filter({ hasText: `${db}.orders` }).filter({ hasText: 'customerId' }).first();
  await expect(query).toBeVisible({ timeout: 40_000 });
  await expect(query).toContainText('Collection scan');

  await page.goto('/index-advice');
  const card = page.locator('section.card').filter({ hasText: `on ${db}.orders` 
  await page.goto('/');
  const scan = page.locator('#why-slow li', { hasText: 'without an index' });
  await expect(scan).toBeVisible({ timeout: 30_000 });
  await scan.getByRole('link', { name: 'Index advice' }).click();
  await expect(page).toHaveURL(/index-advice$/);
});
  await expect(card).toContainText('customerId: 1, total: -1');
});

test('an index can be created, hidden and unhidden from Index advice', async ({ page }) => {
  const collection = `buttons_${Date.now()}`;
  await withMongo(async (c) => {
    const orders = c.db(db).collection(collection);
    await orders.insertMany(Array.from({ length: 200 }, (_, i) => ({ customerId: i % 20, total: i })));
    await orders.find({ customerId: 7 }).toArray();
  });
  const planFor = () => withMongo(async (c) =>
    JSON.stringify((await c.db(db).collection(collection).find({ customerId: 7 }).explain('queryPlanner')).queryPlanner.winningPlan));
  const row = page.locator(`tr[data-index="${db}.${collection}/customerId_1"]`);
  const message = page.locator('#ix-message');

  // The profiler is read every few seconds, so reload until the suggestion is there.
  const card = page.locator('section.card').filter({ hasText: `${db}.${collection}` });
  await expect(async () => {
    await page.goto('/index-advice');
    await expect(card).toBeVisible({ timeout: 2000 });
  }).toPass({ timeout: 30_000 });
  // The page is readable before it is connected, and a click in that moment is lost, so click until it takes.
  await expect(async () => {
    if (await card.isVisible()) await card.getByRole('button', { name: 'Create index' }).click({ timeout: 1000 });
    await expect(message).toContainText('Created customerId_1', { timeout: 2000 });
  }).toPass({ timeout: 20_000 });
  await expect(card).toHaveCount(0);
  await expect(page.locator('#ix-status')).toBeFocused();
  expect(await planFor()).toContain('IXSCAN');

  // The new index has not been used yet, so it is listed as unused and can be hidden.
  await row.getByRole('button', { name: 'Hide' }).click();
  await expect(message).toContainText('Hid customerId_1');
  await expect(page.locator('#ix-hidden').locator(row)).toContainText('Needed');
  expect(await planFor()).toContain('COLLSCAN');

  await row.getByRole('button', { name: 'Unhide' }).click();
  await expect(message).toContainText('back in use');
  expect(await planFor()).toContain('IXSCAN');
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
