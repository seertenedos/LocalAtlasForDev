import { expect, test } from '@playwright/test';
import { withMongo } from './stack';

const db = 'e2e_ui';
const coll = 'articles';
const name = 'e2e_default';

test.beforeAll(async () => {
  await withMongo(async (c) => {
    await c.db(db).collection(coll).drop().catch(() => {});
    await c.db(db).collection(coll).insertMany([{ title: 'hello atlas search' }, { title: 'something else' }]);
  });
});

test.afterAll(async () => {
  await withMongo((c) => c.db(db).dropDatabase());
});

test('create, wait for READY, edit and delete a search index', async ({ page }) => {
  test.setTimeout(180_000);
  await page.goto('/search-indexes');
  await expect(page.locator('#si-loading')).toBeHidden();

  // Create from the first template.
  await page.locator('#si-new').click();
  await page.locator('#si-db').fill(db);
  await page.locator('#si-coll').fill(coll);
  await page.locator('#si-name').fill(name);
  await expect(page.locator('#si-save')).toBeEnabled();
  await page.locator('#si-save').click();
  await expect(page.locator('#si-message')).toContainText(`Created ${name}`);

  const row = page.locator(`tr[data-index="${db}.${coll}/${name}"]`);
  await expect(row).toBeVisible();
  // mongot builds it, the page refreshes on its own.
  await expect(row.locator('.si-badge')).toHaveText('READY', { timeout: 60_000 });
  await expect(row).toContainText('Yes');

  // The index really answers $search.
  const hits = await withMongo((c) =>
    c.db(db).collection(coll).aggregate([{ $search: { index: name, text: { query: 'hello', path: 'title' } } }]).toArray());
  expect(hits).toHaveLength(1);

  // Edit: an invalid definition is refused in the editor, a valid one is saved.
  await row.locator('[data-action="edit"]').click();
  await page.locator('#si-json').fill('{ not json');
  await expect(page.locator('#si-errors')).toBeVisible();
  await expect(page.locator('#si-save')).toBeDisabled();
  await page.locator('#si-json').fill('{ "mappings": { "dynamic": false, "fields": { "title": { "type": "string" } } } }');
  await expect(page.locator('#si-save')).toBeEnabled();
  await page.locator('#si-save').click();
  await expect(page.locator('#si-message')).toContainText(`Saved ${name}`);
  await expect(row.locator('.si-badge')).toHaveText('READY', { timeout: 60_000 });

  // Delete asks first.
  await row.locator('[data-action="delete"]').click();
  await row.locator('[data-action="cancel-delete"]').click();
  await expect(row).toBeVisible();
  await row.locator('[data-action="delete"]').click();
  await row.locator('[data-action="confirm-delete"]').click();
  await expect(row).toHaveCount(0, { timeout: 60_000 });
});
