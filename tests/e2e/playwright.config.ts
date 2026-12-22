import { defineConfig } from '@playwright/test';

// Runs against an already running stack: `docker compose -f compose.yml -f compose.build.yml up -d --build` from the repository root.
// DB_OVERSIGHT_BASE_URL points at the app (default http://127.0.0.1:5080).
export default defineConfig({
  testDir: './tests',
  // One stack, shared state (search indexes, profiler): run the files in order, one at a time.
  workers: 1,
  fullyParallel: false,
  // Fail fast: a page that cannot connect should not hold the run for minutes.
  timeout: 45_000,
  expect: { timeout: 10_000 },
  retries: 0,
  reporter: process.env.CI ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: process.env.DB_OVERSIGHT_BASE_URL ?? 'http://127.0.0.1:5080',
    navigationTimeout: 10_000,
    actionTimeout: 10_000,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
});
