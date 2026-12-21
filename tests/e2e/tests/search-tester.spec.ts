import { expect, test } from '@playwright/test';
import { withMongo } from './stack';

const db = 'e2e_tester';
const dims = 1536;

test.beforeAll(async () => {
  test.setTimeout(120_000);
  await withMongo(async (c) => {
    const items = c.db(db).collection('items');
    await items.drop().catch(() => {});
    await items.insertMany(
      Array.from({ length: 30 }, (_, i) => ({
        _id: `item-${i}` as never,
        title: i % 3 ? `blue widget ${i}` : `red gadget ${i}`,
        embedding: Array.from({ length: dims }, (_, d) => Math.sin(i * 7 + d)),
      })),
    );
    await items.createSearchIndex({ name: 'text', definition: { mappings: { dynamic: true } } });
    await items.createSearchIndex({
      name: 'vec', type: 'vectorSearch',
      definition: { fields: [{ type: 'vector', path: 'embedding', numDimensions: dims, similarity: 'cosine' }] },
    });
    await expect
      .poll(async () => (await items.listSearchIndexes().toArray()).filter((i) => (i as { queryable?: boolean }).queryable).length,
        { timeout: 90_000, intervals: [1000] })
      .toBe(2);
  });
});

test.afterAll(async () => {
  await withMongo((c) => c.db(db).dropDatabase());
});

test('test a text index from the Search indexes page', async ({ page }) => {
  await page.goto('/search-indexes');
  await page.locator(`tr[data-index="${db}.items/text"] [data-action="test"]`).click();
  await expect(page.locator('#st-index')).toHaveValue(`${db}.items/text`);

  await page.locator('#st-text').fill('gadgt');
  await page.locator('#st-fuzzy').check();
  await page.locator('#st-text').press('Enter');
  await expect(page.locator('#st-summary')).toContainText('10 matches');
  await expect(page.locator('#st-hits mark').first()).toHaveText('gadget');
  await expect(page.locator('#st-timing')).toBeVisible();
});

test('find similar documents, then edit the long vector query as JSON', async ({ page }) => {
  await page.goto(`/search-tester?index=${encodeURIComponent(`${db}.items/vec`)}`);
  await expect(page.locator('#st-vector-path')).toHaveValue('embedding');
  await page.locator('#st-similar').fill('item-4');
  await page.locator('#st-run').click();
  await expect(page.locator('#st-hits tbody tr').first()).toContainText('item-4');

  // About 30 KB of JSON goes back to the server here, which the default SignalR limit would refuse.
  await page.locator('#st-toggle-json').click();
  const json = await page.locator('#st-json').inputValue();
  expect(json.length).toBeGreaterThan(25_000);
  await page.locator('#st-json').fill(json + ' '.repeat(40_000));
  await page.locator('#st-run').click();
  await expect(page.locator('#st-summary')).toContainText('10 results');

  await page.locator('#st-json').fill('{ "queryVector": [1], "path": "embedding", "numCandidates": 10, "limit": 1 }');
  await page.locator('#st-run').click();
  await expect(page.locator('#st-errors')).toContainText('1536 dimensions');
});
