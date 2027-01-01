import { test, expect } from '@playwright/test';
import { startServers } from './host';

// BUG-18/19: Callback UX với error code công khai, không lộ dữ liệu provider, không redirect loop.
let servers;
test.beforeAll(async () => { servers = await startServers(); });
test.afterAll(async () => { await servers?.stop(); });


test.beforeEach(async () => {
  await servers.setGoogleCancel(false);
  await servers.setGoogleFailToken(false);
});

test('Google hủy đăng nhập → /login thông báo an toàn, không redirect loop', async ({ page }) => {
  await servers.setGoogleCancel(true);
  await page.goto(servers.web + '/login');
  await page.getByRole('button', { name: 'Tiếp tục với Google' }).click();
  await page.waitForURL(servers.web + '/login');
  await expect(page.getByRole('alert')).toContainText('Đã hủy đăng nhập Google.');
});

test('Provider lỗi → /login thông báo an toàn, không lộ lỗi thô', async ({ page }) => {
  await servers.setGoogleFailToken(true);
  await page.goto(servers.web + '/login');
  await page.getByRole('button', { name: 'Tiếp tục với Google' }).click();
  await page.waitForURL(servers.web + '/login');
  await expect(page.getByRole('alert')).toContainText('Google chưa hoàn tất xác thực');
  await expect(page.getByRole('alert')).not.toContainText('invalid_grant');
});

for (const [error, message, target] of [
  ['invalid_state', 'Phiên xác thực Google không hợp lệ', '/login'],
  ['proof_expired', 'Phiên xác minh Google đã hết hạn', '/login'],
  ['subject_mismatch', 'Tài khoản Google không khớp', '/login'],
  ['email_unverified', 'Email Google chưa được xác minh', '/login'],
  ['email_conflict', 'đã được đăng ký bằng mật khẩu', '/login'],
  ['account_unavailable', 'Tài khoản hiện không thể đăng nhập', '/login'],
  ['admin_required', 'không có quyền quản trị', '/admin/login'],
]) {
  test(`Callback error ${error} hiển thị đúng thông báo tiếng Việt`, async ({ page }) => {
    await page.goto(servers.web + `/auth/complete?error=${error}&expected=SECRET_SUB&actual=OTHER_SECRET`);
    await page.waitForURL(servers.web + target);
    await expect(page.getByRole('alert')).toContainText(message);
    await expect(page.locator("body")).not.toHaveText(/SECRET_SUB|OTHER_SECRET/);
    await expect(page).not.toHaveURL(/expected=|actual=/);
  });
}

test('Refresh sau callback error vẫn giữ thông báo và không redirect loop', async ({ page }) => {
  await page.goto(servers.web + '/auth/complete?error=cancelled');
  await page.waitForURL(servers.web + '/login');
  await expect(page.getByRole('alert')).toContainText('Đã hủy đăng nhập Google.');
  await page.reload();
  await expect(page.getByRole('alert')).toContainText('Đã hủy đăng nhập Google.');
});

test('Google callback thành công giữ returnUrl nội bộ hợp lệ, chặn returnUrl ngoài', async ({ page }) => {
  await page.goto(servers.web + '/auth/complete?returnUrl=%2Fblog%3Ffrom%3Dtest');
  await page.waitForURL(servers.web + '/blog?from=test');
  // Chưa đăng nhập: returnUrl ngoài bị rơi về /account rồi guard đưa về /login,
  // không bao giờ điều hướng tới origin ngoài evil.example.
  await page.goto(servers.web + '/auth/complete?returnUrl=https%3A%2F%2Fevil.example');
  await page.waitForURL(servers.web + '/login');
  expect(page.url()).not.toContain('evil.example');
});
