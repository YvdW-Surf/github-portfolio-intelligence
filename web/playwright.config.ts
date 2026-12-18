import { defineConfig } from '@playwright/test';

export default defineConfig({
  testDir: 'e2e',
  timeout: 30_000,
  // The tests share one application and build on each other.
  workers: 1,
  forbidOnly: !!process.env.CI,
  reporter: 'list',
  use: {
    baseURL: 'http://localhost:5081',
    // Locally the installed Edge is used, so no browser download is needed.
    channel: process.env.CI ? undefined : (process.env.BROWSER_CHANNEL ?? 'msedge'),
    trace: 'retain-on-failure',
  },
});
