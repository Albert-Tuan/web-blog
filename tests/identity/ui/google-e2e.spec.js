import { test, expect } from '@playwright/test';
import { startServers } from './host';
import { seedUser, seedSql } from './helper';

// TEST-02: Google frontend E2E với provider OAuth giả lập CHỈ trong Testing.
// Kiểm chứng BUG-05 (redirect /account?setup=1), BUG-06 (không nhập proof),
// BUG-07 (GET trạng thái link / POST bắt đầu link), BUG-03 (reauth 5 phút).
let servers;
test.beforeAll(async () => { servers = await startServers(); });
test.afterAll(async () => { await servers?.stop(); });

const password = 'My long test passphrase 2026!';
const setupPassword = 'New passphrase for Google 2026!';
const googleSubject = 'google-e2e-sub-setup';
const googleLinkSubject = 'google-e2e-sub-link';

async function login(page, email, credential = password) {
  await page.goto(servers.web + '/login');
  await page.getByLabel('Email', { exact: true }).fill(email);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(credential);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(servers.web + '/account');
}

async function setupPasswordViaGoogle(page) {
  await page.getByRole('button', { name: 'Bắt đầu thiết lập mật khẩu với Google' }).click();
  await page.waitForURL(servers.web + '/account?setup=1');
  // BUG-06: không có ô nhập mã xác minh Google nào; proof do server quản lý.
  await expect(page.getByLabel('Mã xác minh Google')).toHaveCount(0);
  await page.locator('#setupNewPassword').fill(setupPassword);
  await page.locator('#setupConfirmation').fill(setupPassword);
  await page.getByRole('button', { name: 'Lưu mật khẩu' }).click();
  await page.waitForURL(servers.web + '/login');
}

test('Google-only: /account?setup=1 không hỏi proof, đặt mật khẩu thành công', async ({ page }) => {
  await servers.setGoogleSubject(googleSubject);
  const email = 'google.e2e@example.test';
  seedUser(servers.database, { email, displayName: 'Google E2E', password });
  // Lấy phiên thật rồi chuyển tài khoản thành Google-only (xóa mật khẩu, liên kết Google).
  await login(page, email);
  seedSql(servers.database, [
    "UPDATE Users SET PasswordHash=NULL WHERE NormalizedEmail='GOOGLE.E2E@EXAMPLE.TEST';",
    `INSERT INTO ExternalLogins (UserId,Provider,Subject,CreatedAt)
       SELECT Id,'Google','${googleSubject}',datetime('now') FROM Users WHERE NormalizedEmail='GOOGLE.E2E@EXAMPLE.TEST';`,
  ]);
  await page.reload();
  await expect(page.getByText('Chưa có (tài khoản Google)')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Liên kết Google' })).toBeVisible();

  await setupPasswordViaGoogle(page);
  // Mật khẩu mới hoạt động để đăng nhập lại (đồng thời kiểm chứng dữ liệu đã lưu).
  await login(page, email, setupPassword);
});

test('Login bằng Google, liên kết GET/POST tách biệt và gỡ liên kết', async ({ page }) => {
  await servers.setGoogleSubject(googleLinkSubject);
  await servers.setGoogleEmail('google.link@example.test');
  const email = 'google.link@example.test';
  seedUser(servers.database, { email, displayName: 'Google Link', password });
  seedSql(servers.database, [
    "UPDATE Users SET PasswordHash=NULL WHERE NormalizedEmail='GOOGLE.LINK@EXAMPLE.TEST';",
    `INSERT INTO ExternalLogins (UserId,Provider,Subject,CreatedAt)
       SELECT Id,'Google','${googleLinkSubject}',datetime('now') FROM Users WHERE NormalizedEmail='GOOGLE.LINK@EXAMPLE.TEST';`,
  ]);

  // Đăng nhập Google thật qua OAuth handler + provider giả lập.
  await page.goto(servers.web + '/login');
  await page.getByRole('button', { name: 'Tiếp tục với Google' }).click();
  await page.waitForURL(servers.web + '/account');
  await expect(page.getByText('Tài khoản đã liên kết với Google.')).toBeVisible();

  // BUG-07: mount /account chỉ gọi GET /api/me/google/link, không POST.
  const linkCalls = [];
  page.on('request', req => {
    if (req.url().includes('/api/me/google/link')) linkCalls.push(req.method());
  });
  await page.goto(servers.web + '/account');
  await expect(page.getByText('Tài khoản đã liên kết với Google.')).toBeVisible();
  expect(linkCalls.length).toBeGreaterThanOrEqual(1);
  expect(linkCalls.every(m => m === 'GET')).toBe(true);
  expect(linkCalls).not.toContain('POST');

  // Đặt mật khẩu local cho tài khoản Google-only bằng luồng server-managed proof.
  await setupPasswordViaGoogle(page);

  // Đăng nhập lại bằng mật khẩu local → reauth_time <5 phút cho phép gỡ rồi liên kết lại (BUG-03).
  await login(page, email, setupPassword);
  const unlinkPromise = page.waitForResponse(res => res.url().includes('/api/me/google/link') && res.request().method() === 'DELETE');
  await page.getByRole('button', { name: 'Gỡ liên kết Google' }).click();
  const unlinkResponse = await unlinkPromise;
  expect(unlinkResponse.status()).toBe(204);
  await expect(page.getByText('Đã gỡ liên kết Google.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Liên kết Google' })).toBeVisible();
  expect(linkCalls).toContain('DELETE');

  await page.getByRole('button', { name: 'Liên kết Google' }).click();
  await page.waitForURL(servers.web + '/account');
  await expect(page.getByText('Tài khoản đã liên kết với Google.')).toBeVisible();
  expect(linkCalls.filter(m => m === 'POST').length).toBeGreaterThanOrEqual(1);
});
