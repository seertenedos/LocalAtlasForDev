import { defineConfig } from '@playwright/test';

// Runs against an already running stack: `docker compose up -d --build` from the repository root.
// LOCALATLAS_BASE_URL points at the app (default http://127.0.0.1:5080).
export default defineConfig({
  testDir: './tests',
  // One stack, shared state (search indexes, profiler): run the files in order, one at a time.
  workers: 1,
  fullyParallel: false,
  timeout: 120_000,
  expect: { timeout: 20_000 },
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: process.env.LOCALATLAS_BASE_URL ?? 'http://127.0.0.1:5080',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
});
