// Config riêng cho UI test của TV1 (không dùng chung với smoke-browser.mjs của TV3).
import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: '.',
  testMatch: '*.spec.js',
  fullyParallel: false, // Một API + một DB tạm cho cả lượt chạy.
  workers: 1,
  timeout: 60_000,
  reporter: [['list']],
  use: { ...devices['Desktop Chrome'], viewport: { width: 1280, height: 900 }, channel: process.env.PW_CHANNEL },
});
