import { readFileSync } from 'node:fs';
import { chromium, expect } from '@playwright/test';
import { createServer } from 'vite';

const password = readFileSync(0, 'utf8');
process.env.VITE_API_BASE_URL = '/api';
process.env.VITE_PROXY_TARGET = process.argv[2];
const vite = await createServer({ server: { host: '127.0.0.1', port: 0, strictPort: false } });
let browser;
try {
  await vite.listen();
  browser = await chromium.launch();
  const page = await browser.newPage({ baseURL: vite.resolvedUrls.local[0] });
  page.setDefaultTimeout(10000);
  await page.goto('/blog');
  const legacy = page.locator('article.post-card').filter({ hasText: 'Legacy article' });
  await expect(legacy).toBeVisible();
  const cardEmail = (await legacy.locator('.post-meta').innerText()).includes('Legacy@example.com');
  await legacy.getByRole('link', { name: 'Đọc tiếp' }).click();
  await expect(page.getByRole('heading', { name: 'Legacy article' })).toBeVisible();
  const detailEmail = (await page.locator('.post-detail-header .post-meta').innerText()).includes('Legacy@example.com');
  console.log('REL-04 legacy email visible to guest', { cardEmail, detailEmail });
  await page.goto('/admin/login');
  await page.getByLabel('Email', { exact: true }).fill('bob@example.com');
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL('**/account');
  await page.goto('/admin/users');
  await expect(page.getByRole('heading', { name: 'Quản lý người dùng' })).toBeVisible();
  console.log('INT-05 UI PASS');
} finally {
  await browser?.close();
  await vite.close();
}
