import { test } from '@playwright/test';

test('debug: why is the circuit not starting', async ({ page }) => {
  page.on('console', (m) => console.log('CONSOLE', m.type(), m.text()));
  page.on('pageerror', (e) => console.log('PAGEERROR', e.message));
  page.on('requestfailed', (r) => console.log('REQFAILED', r.url(), r.failure()?.errorText));
  page.on('response', (r) => { if (r.status() >= 400) console.log('HTTP', r.status(), r.url()); });
  page.on('websocket', (w) => { console.log('WS open', w.url()); w.on('close', () => console.log('WS close')); });
  await page.goto('/search-indexes');
  await page.waitForTimeout(8000);
  console.log('BODY', (await page.locator('main, body').first().innerText()).slice(0, 300));
});
