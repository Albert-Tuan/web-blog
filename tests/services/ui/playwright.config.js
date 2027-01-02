// UI test của TV3: npx playwright test --config tests/services/ui/playwright.config.js
// Chưa tải Chromium của Playwright thì đặt PW_CHANNEL=msedge (hoặc chrome) để dùng trình duyệt có sẵn.
import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: '.',
  testMatch: '*.spec.js',
  workers: 1, // Một API + một DB tạm cho cả lượt chạy.
  timeout: 60_000,
  reporter: [['list']],
  use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 }, channel: process.env.PW_CHANNEL },
});
