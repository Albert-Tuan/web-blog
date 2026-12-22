// UI test tích hợp TV1 trên API thật + SQLite tạm (không mock Authentication API).
import { test, expect } from '@playwright/test';
import { startServers } from './host.js';

let servers;
const password = 'Browser test passphrase 2026!';
test.beforeAll(async () => { servers = await startServers(); });
test.afterAll(async () => { await servers?.stop(); });

async function register(page, email) {
  await page.goto(servers.web + '/register');
  await expect(page.getByRole('heading', { name: 'Tạo tài khoản' })).toBeVisible();
  await page.getByLabel('Email', { exact: true }).fill(email);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByLabel('Nhập lại mật khẩu').fill(password);
  await page.getByRole('button', { name: 'Đăng ký', exact: true }).click();
}

test('/login hiển thị đúng', async ({ page }) => {
  await page.goto(servers.web + '/login');
  await expect(page.getByRole('heading', { name: 'Đăng nhập' })).toBeVisible();
  await expect(page.getByLabel('Email', { exact: true })).toBeVisible();
  await expect(page.getByLabel('Mật khẩu', { exact: true })).toBeVisible();
  await expect(page.getByLabel('Nhập lại mật khẩu')).toHaveCount(0);
});

test('/register hiển thị đúng', async ({ page }) => {
  await page.goto(servers.web + '/register');
  await expect(page.getByRole('heading', { name: 'Tạo tài khoản' })).toBeVisible();
  await expect(page.getByLabel('Nhập lại mật khẩu')).toBeVisible();
});

test('Đăng ký hợp lệ → /account, refresh giữ phiên, logout', async ({ page }) => {
  await register(page, 'an@example.test');
  await page.waitForURL(servers.web + '/account'); // Register 201 tạo phiên (F0).
  await expect(page.getByRole('heading', { name: 'Tài khoản của bạn' })).toBeVisible();

  await page.reload(); // Phiên hợp lệ phải sống qua reload.
  await expect(page.getByRole('heading', { name: 'Tài khoản của bạn' })).toBeVisible();
  await expect(page.getByRole('main').getByText('an@example.test')).toBeVisible();

  await page.getByRole('main').getByRole('button', { name: 'Đăng xuất', exact: true }).click(); // Header cũng có nút Đăng xuất; chỉ chọn nút trong nội dung trang.
  await page.waitForURL(servers.web + '/login');
  await page.goto(servers.web + '/account');
  await page.waitForURL(servers.web + '/login'); // Đã đăng xuất thì không vào member.
});

test('Trang member khi chưa đăng nhập → /login', async ({ page }) => {
  await page.goto(servers.web + '/account');
  await page.waitForURL(servers.web + '/login');
});

test('Đăng nhập lại và redirect nội bộ theo returnUrl', async ({ page }) => {
  await register(page, 'binh@example.test');
  await page.waitForURL(servers.web + '/account');
  await page.getByRole('main').getByRole('button', { name: 'Đăng xuất', exact: true }).click(); // Header cũng có nút Đăng xuất; chỉ chọn nút trong nội dung trang.
  await page.waitForURL(servers.web + '/login');

  await page.goto(servers.web + '/account'); // Bị đẩy về login kèm returnUrl nội bộ.
  await page.waitForURL(servers.web + '/login');
  await page.getByLabel('Email', { exact: true }).fill('binh@example.test');
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(servers.web + '/account');
});

test('Khách vào /blog/new → login → quay lại đúng path và query nội bộ', async ({ page }) => {
  // Tạo tài khoản tổng hợp riêng (register tạo phiên ở F0), rồi đăng xuất để có phiên khách.
  await register(page, 'binh2@example.test');
  await page.waitForURL(servers.web + '/account');
  await page.getByRole('main').getByRole('button', { name: 'Đăng xuất', exact: true }).click(); // Header cũng có nút Đăng xuất; chỉ chọn nút trong nội dung trang.
  await page.waitForURL(servers.web + '/login');

  await page.goto(servers.web + '/blog/new?from=identity-test');
  await page.waitForURL(servers.web + '/login');
  // returnUrl được giữ qua state.from, không nằm trong URL login.
  await expect(page.getByRole('heading', { name: 'Đăng nhập' })).toBeVisible();

  await page.getByLabel('Email', { exact: true }).fill('binh2@example.test');
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();

  await page.waitForURL(url => {
    const target = new URL(url);
    return target.origin === new URL(servers.web).origin
      && target.pathname === '/blog/new'
      && target.searchParams.get('from') === 'identity-test';
  });
  await expect(page.getByRole('alert')).toHaveCount(0);
});

test('Đồng bộ đăng xuất giữa hai tab', async ({ page, context }) => {
  await register(page, 'chi@example.test');
  await page.waitForURL(servers.web + '/account');

  const second = await context.newPage();
  await second.goto(servers.web + '/account');
  await expect(second.getByRole('heading', { name: 'Tài khoản của bạn' })).toBeVisible();

  await page.getByRole('main').getByRole('button', { name: 'Đăng xuất', exact: true }).click(); // Header cũng có nút Đăng xuất; chỉ chọn nút trong nội dung trang.
  await page.waitForURL(servers.web + '/login');
  await second.waitForURL(servers.web + '/login'); // Tab còn lại cập nhật qua sự kiện storage.
});
