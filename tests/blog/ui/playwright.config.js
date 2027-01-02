// Config riêng cho UI test của TV2 (Playwright với API + SQLite + Vite thật).
import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: '.',
  testMatch: '*.spec.js',
  fullyParallel: false,
  workers: 1,
  timeout: 60_000,
  reporter: [['list']],
  use: { ...devices['Desktop Chrome'], viewport: { width: 1280, height: 900 }, channel: process.env.PW_CHANNEL },
});
