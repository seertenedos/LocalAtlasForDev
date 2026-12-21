import { expect, test } from '@playwright/test';

// Mirrors Core's NavItems.All: every page, its link text and its heading.
const pages = [
  { link: 'Overview', path: '/', heading: 'Overview' },
  { link: 'Setup', path: '/setup', heading: 'Setup' },
  { link: 'Search indexes', path: '/search-indexes', heading: 'Search indexes' },
  { link: 'Search tester', path: '/search-tester', heading: 'Search tester' },
  { link: 'Slow queries', path: '/slow-queries', heading: 'Slow queries' },
  { link: 'Index advice', path: '/index-advice', heading: 'Index advice' },
  { link: 'Backups', path: '/backups', heading: 'Backups' },
];

test('every nav link opens its page', async ({ page }) => {
  await page.goto('/');
  for (const p of pages) {
    await page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: p.link }).click();
    await expect(page).toHaveURL(new RegExp(`${p.path === '/' ? '/$' : p.path + '$'}`));
    await expect(page.getByRole('heading', { level: 1, name: p.heading })).toBeVisible();
  }
});

test('an unknown address shows the not found page', async ({ page }) => {
  const response = await page.goto('/no-such-page');
  expect(response?.status()).toBe(404);
});

test('health endpoints answer', async ({ request }) => {
  for (const path of ['/healthz', '/healthz/mongot', '/healthz/setup']) {
    const r = await request.get(path);
    expect(r.ok(), `${path} returned ${r.status()}`).toBeTruthy();
  }
});
