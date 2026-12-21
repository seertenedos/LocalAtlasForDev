import { expect, test } from '@playwright/test';
import { withMongo } from './stack';

// Documentation screenshots of every page with sample data. Only runs with SCREENSHOTS=1; images go to ./screenshots.
test.skip(!process.env.SCREENSHOTS, 'set SCREENSHOTS=1 to capture screenshots');
test.use({ viewport: { width: 1280, height: 900 } });

const db = 'shop_demo';

test.beforeAll(async () => {
  test.setTimeout(90_000);
  await withMongo(async (c) => {
    const d = c.db(db);
    await d.collection('products').drop().catch(() => {});
    await d.collection('orders').drop().catch(() => {});
    await d.collection('products').insertMany(
      Array.from({ length: 300 }, (_, i) => ({ name: `Widget ${i}`, description: `A useful widget number ${i}`, category: i % 6 })));
    await d.collection('orders').insertMany(Array.from({ length: 800 }, (_, i) => ({ customerId: i % 40, status: i % 3 ? 'paid' : 'open', total: i })));
    await d.collection('products').createSearchIndex({ name: 'products_text', definition: { mappings: { dynamic: true } } });
    await d.collection('products').createSearchIndex({ name: 'products_name', definition: { mappings: { dynamic: false, fields: { name: { type: 'string' } } } } });
    await expect
      .poll(async () => (await d.command({ profile: -1 })).was, { timeout: 60_000, intervals: [1000] })
      .toBe(2);
    await d.collection('orders').find({ customerId: 7, status: 'paid' }).sort({ total: -1 }).toArray();
    await d.collection('orders').find({ status: 'open' }).sort({ total: 1 }).limit(20).toArray();
  });
});

test.afterAll(async () => {
  await withMongo((c) => c.db(db).dropDatabase());
});

test('capture every page', async ({ page }) => {
  test.setTimeout(180_000);
  const shot = (name: string) => page.screenshot({ path: `screenshots/${name}.png`, fullPage: true });

  await page.goto('/search-indexes');
  await expect(page.locator(`tr[data-index^="${db}."] .si-badge`)).toHaveCount(2, { timeout: 30_000 });
  await expect(page.locator(`tr[data-index^="${db}."] .si-badge`).first()).toHaveText('READY', { timeout: 60_000 });
  await expect(page.locator(`tr[data-index^="${db}."] .si-badge`).nth(1)).toHaveText('READY', { timeout: 60_000 });
  await page.waitForTimeout(6000);
  await shot('search-indexes');
  await page.locator('#si-new').click();
  await page.locator('#si-db').fill(db);
  await page.locator('#si-coll').fill('products');
  await page.locator('#si-name').fill('new_index');
  await shot('search-indexes-editor');

  await page.goto(`/search-tester?index=${encodeURIComponent(`${db}.products/products_text`)}`);
  await page.locator('#st-text').fill('useful widget 42');
  await page.locator('#st-run').click();
  await expect(page.locator('#st-timing')).toBeVisible();
  await shot('search-tester');

  await page.goto('/slow-queries');
  await expect(page.getByText('customerId').first()).toBeVisible({ timeout: 60_000 });
  await shot('slow-queries');

  await page.goto('/index-advice');
  await expect(page.getByRole('heading', { name: 'Suggested indexes' })).toBeVisible();
  await expect(page.locator('section.card').first()).toBeVisible({ timeout: 30_000 });
  await shot('index-advice');

  await page.goto('/setup');
  await expect(page.getByText('Everything is set up.')).toBeVisible({ timeout: 60_000 });
  await shot('setup');

  await page.goto('/');
  await expect(page.locator('figure[data-series="mongot:heap_used_bytes"] svg')).toBeVisible({ timeout: 60_000 });
  await page.waitForTimeout(20_000); // a few polls so the charts have lines
  await shot('overview');

  await page.goto('/backups');
  await shot('backups');
});
