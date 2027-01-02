// P2/P3-R1: 14 luồng UI bổ sung (independent test schema, official migration của TV3 vẫn chờ).
import { test, expect } from '@playwright/test';
import { startServers } from './host.js';
import { seedSql, seedUser } from './helper.js';

let servers;
const password = 'Browser test passphrase 2026!';
const newPassword = 'Mật khẩu mới cực kỳ an toàn 2026!';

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

async function login(page, email, pass = password) {
  await page.goto(servers.web + '/login');
  await page.getByLabel('Email', { exact: true }).fill(email);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(pass);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
}

async function verifyAndLogin(page, email) {
  const token = await servers.verificationTokenFor(email);
  await page.goto(servers.web + `/verify-email#token=${token}`);
  await page.getByRole('button', { name: 'Xác nhận email' }).click();
  await expect(page.getByText('Email đã được xác minh.')).toBeVisible();
  await login(page, email);
  await page.waitForURL(servers.web + '/account');
}

// 1. Register → 202 → chưa đăng nhập (không cookie, không cache user).
test('R1-01 Register 202 không cấp phiên, không cache user', async ({ page }) => {
  const email = 'r1-01@example.test';
  await register(page, email);
  await expect(page.getByText('Kiểm tra hộp thư', { exact: false })).toBeVisible();
  const cookies = await page.context().cookies();
  expect(cookies.some(c => c.name === 'WebBlog.Auth')).toBe(false);
  expect(await page.evaluate(() => localStorage.getItem('webblog.user'))).toBe(null);
  await page.goto(servers.web + '/account');
  await page.waitForURL(servers.web + '/login');
});

// 2. Verify email → đăng nhập thành công.
test('R1-02 Verify email → đăng nhập → /account', async ({ page }) => {
  const email = 'r1-02@example.test';
  await register(page, email);
  await verifyAndLogin(page, email);
  await expect(page.getByRole('heading', { name: 'Tài khoản của bạn' })).toBeVisible();
  await expect(page.getByRole('main').getByText(email)).toBeVisible();
});

// 3. Token không hợp lệ hoặc hết hạn / đã dùng.
test('R1-03 Token không hợp lệ hoặc đã tiêu thụ bị từ chối', async ({ page }) => {
  const email = 'r1-03@example.test';
  await register(page, email);
  const token = await servers.verificationTokenFor(email);
  await page.goto(servers.web + '/verify-email#token=invalid-token-value');
  await page.getByRole('button', { name: 'Xác nhận email' }).click();
  await expect(page.getByRole('alert')).toContainText('Mã xác minh không hợp lệ');
  await page.goto(servers.web + '/verify-email');
  await page.getByLabel('Mã xác minh').fill(token);
  await page.getByRole('button', { name: 'Xác nhận email' }).click();
  await expect(page.getByText('Email đã được xác minh.')).toBeVisible();
  await page.goto(servers.web + '/verify-email');
  await page.getByLabel('Mã xác minh').fill(token);
  await page.getByRole('button', { name: 'Xác nhận email' }).click();
  await expect(page.getByRole('alert')).toContainText('Mã xác minh không hợp lệ');
});

// 4. Resend và cooldown (429) → sau cooldown gửi tiếp được.
test('R1-04 Resend cooldown 429 và phục hồi sau 60s', async ({ page }) => {
  const email = 'r1-04@example.test';
  await register(page, email);
  await page.getByRole('button', { name: 'Gửi lại thư xác minh' }).click();
  await expect(page.getByRole('alert')).toContainText('quá nhiều lần');
  seedSql(servers.database, [`UPDATE EmailVerifications SET CreatedAt = datetime('now', '-2 minutes') WHERE UserId = (SELECT Id FROM Users WHERE NormalizedEmail = '${email.toUpperCase()}');`]);
  await page.getByRole('button', { name: 'Gửi lại thư xác minh' }).click();
  await expect(page.getByRole('status')).toContainText('Đã gửi lại email xác minh.');
});

// 5. Login chưa xác nhận email → 403 email_unconfirmed.
test('R1-05 Login chưa xác nhận email bị chặn', async ({ page }) => {
  const email = 'r1-05@example.test';
  await register(page, email);
  await login(page, email);
  await expect(page.getByRole('alert')).toContainText('Email hoặc mật khẩu không đúng.');
  expect((await page.context().cookies()).some(c => c.name === 'WebBlog.Auth')).toBe(false);
});

// 6 & 7. Admin login đúng quyền; User thường không vào được Admin.
test('R1-06/07 Admin login đúng quyền, User thường bị từ chối', async ({ page }) => {
  const adminEmail = 'r1-admin@example.test';
  const userEmail = 'r1-user@example.test';
  seedUser(servers.database, { email: adminEmail, displayName: 'Quản Trị', roleId: 2, password });
  seedUser(servers.database, { email: userEmail, displayName: 'Thành Viên', roleId: 1, password });

  await page.goto(servers.web + '/admin/login');
  await page.getByLabel('Email', { exact: true }).fill(userEmail);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await expect(page.getByRole('alert')).toHaveCount(1);
  expect((await page.context().cookies()).some(c => c.name === 'WebBlog.Auth')).toBe(false);

  await page.goto(servers.web + '/admin/login');
  await page.getByLabel('Email', { exact: true }).fill(adminEmail);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(servers.web + '/admin');
  await page.goto(servers.web + '/account');
  await expect(page.getByRole('main')).toContainText('Quản trị viên');
});

// 8 & 9. Xem/sửa profile và stale_version.
test('R1-08/09 Xem, sửa profile và phát hiện stale_version', async ({ page }) => {
  const email = 'r1-08@example.test';
  await register(page, email);
  await verifyAndLogin(page, email);
  await page.getByRole('button', { name: 'Xem / chỉnh sửa hồ sơ' }).click();
  await page.getByLabel('Tên hiển thị', { exact: true }).fill('Tên Mới');
  await page.getByRole('button', { name: 'Lưu hồ sơ' }).click();
  await expect(page.getByRole('definition').filter({ hasText: 'Tên Mới' })).toBeVisible();
  // CODE-02: sau khi lưu, form giữ nguyên với Version mới (không unmount/remount).
  await expect(page.getByRole('status')).toContainText('Đã cập nhật hồ sơ.');
  await expect(page.getByLabel('Tên hiển thị', { exact: true })).toHaveValue('Tên Mới');

  // Phiên khác cập nhật trước → version trong form đã cũ.
  seedSql(servers.database, [`UPDATE Users SET Version = Version + 1 WHERE NormalizedEmail = '${email.toUpperCase()}';`]);
  await page.getByLabel('Tên hiển thị', { exact: true }).fill('Tên Cũ');
  await page.getByRole('button', { name: 'Lưu hồ sơ' }).click();
  await expect(page.getByRole('alert')).toContainText('Hồ sơ đã thay đổi');
});

// 10. Đổi mật khẩu và mất phiên trên tab khác.
test('R1-10 Đổi mật khẩu thu hồi phiên trên tab khác', async ({ page, context }) => {
  const email = 'r1-10@example.test';
  await register(page, email);
  await verifyAndLogin(page, email);
  const second = await context.newPage();
  await second.goto(servers.web + '/account');
  await expect(second.getByRole('heading', { name: 'Tài khoản của bạn' })).toBeVisible();

  await page.getByLabel('Mật khẩu hiện tại').fill(password);
  await page.getByLabel('Mật khẩu mới', { exact: true }).fill(newPassword);
  await page.getByLabel('Nhập lại mật khẩu mới').fill(newPassword);
  await page.getByRole('button', { name: 'Đổi mật khẩu' }).click();
  await page.waitForURL(servers.web + '/login');
  await second.waitForURL(servers.web + '/login');
  await login(page, email, password);
  await expect(page.getByRole('alert')).toContainText('không đúng');
  await login(page, email, newPassword);
  await page.waitForURL(servers.web + '/account');
});

// 11. Refresh không làm mất trạng thái hợp lệ.
test('R1-11 Refresh giữ phiên hợp lệ', async ({ page }) => {
  const email = 'r1-11@example.test';
  await register(page, email);
  await verifyAndLogin(page, email);
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Tài khoản của bạn' })).toBeVisible();
  await expect(page.getByRole('main').getByText(email)).toBeVisible();
});

// 12. Fragment token được xóa khỏi URL.
test('R1-12 Fragment token bị xóa khỏi URL sau xác minh', async ({ page }) => {
  const email = 'r1-12@example.test';
  await register(page, email);
  const token = await servers.verificationTokenFor(email);
  await page.goto(servers.web + `/verify-email#token=${token}`);
  await page.getByRole('button', { name: 'Xác nhận email' }).click();
  await expect(page.getByText('Email đã được xác minh.')).toBeVisible();
  expect(page.url()).toBe(servers.web + '/verify-email');
  expect(page.url()).not.toContain(token);
});

// 13. Verify page không tiêu thụ token lặp do StrictMode (GET chỉ hiển thị form, POST chỉ khi bấm).
test('R1-13 StrictMode không gửi request tiêu thụ token lặp', async ({ page }) => {
  const email = 'r1-13@example.test';
  await register(page, email);
  const token = await servers.verificationTokenFor(email);
  const posts = [];
  page.on('request', req => {
    if (req.url().includes('/api/auth/verify-email') && req.method() === 'POST') posts.push(req.url());
  });
  await page.goto(servers.web + `/verify-email#token=${token}`);
  await expect(page.getByRole('button', { name: 'Xác nhận email' })).toBeVisible();
  expect(posts.length).toBe(0);
  await page.getByRole('button', { name: 'Xác nhận email' }).click();
  await expect(page.getByText('Email đã được xác minh.')).toBeVisible();
  expect(posts.length).toBe(1);
});

// 14. Responsive 375px và 1440px.
test('R1-14 Responsive 375px và 1440px không tràn ngang', async ({ page }) => {
  for (const width of [375, 1440]) {
    await page.setViewportSize({ width, height: 844 });
    for (const route of ['/register', '/login', '/verify-email', '/account']) {
      await page.goto(servers.web + route);
      await expect(page.getByRole('main')).toBeVisible();
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), `${route} @${width}px`).toBe(true);
    }
  }
});
