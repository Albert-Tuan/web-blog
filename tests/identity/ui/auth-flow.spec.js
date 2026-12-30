// UI test tích hợp TV1 P2/P3 trên API thật + SQLite tạm + outbox mail tạm (không mock Authentication API).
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
  await page.getByLabel('Tên hiển thị').fill('Thành viên');
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByLabel('Nhập lại mật khẩu').fill(password);
  await page.getByRole('button', { name: 'Đăng ký', exact: true }).click();
}

async function verifyAndLogin(page, email) {
  const token = await servers.verificationTokenFor(email);
  await page.goto(servers.web + `/verify-email#token=${token}`);
  await page.getByRole('button', { name: 'Xác nhận email' }).click();
  await expect(page.getByText('Email đã được xác minh.')).toBeVisible();
  await page.goto(servers.web + '/login');
  await page.getByLabel('Email', { exact: true }).fill(email);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(servers.web + '/account');
}

test('/login và /register hiển thị đúng', async ({ page }) => {
  await page.goto(servers.web + '/login');
  await expect(page.getByRole('heading', { name: 'Đăng nhập' })).toBeVisible();
  await expect(page.getByLabel('Nhập lại mật khẩu')).toHaveCount(0);
  await page.goto(servers.web + '/register');
  await expect(page.getByLabel('Nhập lại mật khẩu')).toBeVisible();
});

test('Đăng ký 202 → thông báo xác minh, chưa có phiên', async ({ page }) => {
  await register(page, 'an@example.test');
  await expect(page.getByText('Kiểm tra hộp thư', { exact: false })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Gửi lại thư xác minh' })).toBeVisible();
  await page.goto(servers.web + '/account');
  await page.waitForURL(servers.web + '/login');
});

test('Xác minh email → đăng nhập → /account, refresh, logout', async ({ page }) => {
  const email = 'binh@example.test';
  await register(page, email);
  await verifyAndLogin(page, email);
  await expect(page.getByRole('heading', { name: 'Tài khoản của bạn' })).toBeVisible();
  await page.reload();
  await expect(page.getByRole('main').getByText(email)).toBeVisible();
  await page.getByRole('main').getByRole('button', { name: 'Đăng xuất', exact: true }).click();
  await page.waitForURL(servers.web + '/login');
});

test('Trang member khi chưa đăng nhập → /login', async ({ page }) => {
  await page.goto(servers.web + '/account');
  await page.waitForURL(servers.web + '/login');
});

test('Khách vào /blog/new → login → quay lại đúng path và query nội bộ', async ({ page }) => {
  const email = 'chi@example.test';
  await register(page, email);
  await verifyAndLogin(page, email);
  await page.getByRole('main').getByRole('button', { name: 'Đăng xuất', exact: true }).click();
  await page.waitForURL(servers.web + '/login');

  await page.goto(servers.web + '/blog/new?from=identity-test');
  await page.waitForURL(servers.web + '/login');
  await page.getByLabel('Email', { exact: true }).fill(email);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(url => {
    const target = new URL(url);
    return target.origin === new URL(servers.web).origin
      && target.pathname === '/blog/new'
      && target.searchParams.get('from') === 'identity-test';
  });
});

test('Đồng bộ đăng xuất giữa hai tab', async ({ page, context }) => {
  const email = 'dung@example.test';
  await register(page, email);
  await verifyAndLogin(page, email);
  const second = await context.newPage();
  await second.goto(servers.web + '/account');
  await expect(second.getByRole('heading', { name: 'Tài khoản của bạn' })).toBeVisible();
  await page.getByRole('main').getByRole('button', { name: 'Đăng xuất', exact: true }).click();
  await page.waitForURL(servers.web + '/login');
  await second.waitForURL(servers.web + '/login');
});

test('Hồ sơ chỉnh sửa và đổi mật khẩu → đăng xuất', async ({ page }) => {
  const email = 'hanh@example.test';
  await register(page, email);
  await verifyAndLogin(page, email);
  await page.getByRole('button', { name: 'Xem / chỉnh sửa hồ sơ' }).click();
  await page.getByLabel('Tên hiển thị', { exact: true }).fill('Tên Đã Đổi');
  await page.getByRole('button', { name: 'Lưu hồ sơ' }).click();
  await expect(page.getByRole('definition').filter({ hasText: 'Tên Đã Đổi' })).toBeVisible();
  await expect(page.getByRole('definition').filter({ hasText: 'Tên Đã Đổi' })).toBeVisible();

  await page.getByLabel('Mật khẩu hiện tại').fill(password);
  await page.getByLabel('Mật khẩu mới', { exact: true }).fill('Mật khẩu mới cực kỳ an toàn 2026!');
  await page.getByLabel('Nhập lại mật khẩu mới').fill('Mật khẩu mới cực kỳ an toàn 2026!');
  await page.getByRole('button', { name: 'Đổi mật khẩu' }).click();
  await page.waitForURL(servers.web + '/login');
});
