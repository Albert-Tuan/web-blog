// BUG-14: reset mật khẩu đã commit nhưng mail thông báo lỗi phải được UI xử lý
// như một thao tác thành công kèm cảnh báo, không retry PUT và không mất thông báo.
import { test, expect } from '@playwright/test';
import { existsSync, mkdirSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { startServers } from './host.js';
import { seedUser } from './helper.js';

let servers;
const password = 'Browser test passphrase 2026!';
const replacement = 'New admin passphrase 2026!';
const adminEmail = 'admin-warn@example.test';
const targetEmail = 'admin-target@example.test';
const warningText = 'Đã đổi mật khẩu và thu hồi phiên, nhưng không gửi được email thông báo. Vui lòng báo cho người dùng qua kênh khác.';

test.beforeAll(async () => { servers = await startServers(); });
test.afterAll(async () => { await servers?.stop(); });

async function loginAsAdmin(page) {
  await page.goto(servers.web + '/admin/login');
  await page.getByLabel('Email', { exact: true }).fill(adminEmail);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(servers.web + '/account');
}

test('HTTP 200 warning: đổi mật khẩu thành công, không retry, giữ thông báo sau refresh', async ({ page }) => {
  seedUser(servers.database, { email: adminEmail, displayName: 'Quản Trị Cảnh Báo', roleId: 2, password });
  seedUser(servers.database, { email: targetEmail, displayName: 'Quản Trị Đích', roleId: 2, password });
  // Biến thư mục outbox thành file để mail thất bại sau khi transaction đã commit.
  const savedOutbox = servers.mailDir + '-saved';
  rmSync(savedOutbox, { recursive: true, force: true });
  if (existsSync(servers.mailDir)) renameSync(servers.mailDir, savedOutbox);
  else mkdirSync(savedOutbox, { recursive: true });
  writeFileSync(servers.mailDir, 'blocked');

  try {
    await loginAsAdmin(page);
    await page.goto(servers.web + '/admin/admins?search=' + encodeURIComponent(targetEmail));
    const row = page.locator('tbody tr', { hasText: targetEmail });
    await expect(row).toHaveCount(1);
    await row.getByRole('button', { name: 'Thao tác' }).click();
    await page.getByRole('menuitem', { name: 'Đặt lại mật khẩu' }).click();
    await page.getByLabel('Mật khẩu mới').fill(replacement);

    const resetRequests = [];
    page.on('request', req => {
      if (req.url().includes('/api/admin/admins/') && req.url().includes('/password')) resetRequests.push(req.method());
    });
    const resetResponse = page.waitForResponse(res => res.url().includes('/api/admin/admins/') && res.url().includes('/password'));
    await page.getByRole('button', { name: 'Lưu thay đổi' }).click();
    const response = await resetResponse;
    expect(response.status()).toBe(200);
    expect(await response.json()).toEqual({
      passwordChanged: true, notificationSent: false, warning: 'password_changed_mail_unavailable',
    });

    await expect(page.getByRole('dialog')).toHaveCount(0);
    await expect(page.getByText(warningText, { exact: true })).toBeVisible();
    await expect(page.getByRole('alert')).toHaveCount(0);
    await expect(row).toHaveCount(1);
    expect(resetRequests).toEqual(['PUT']);
  } finally {
    rmSync(servers.mailDir, { force: true });
    renameSync(savedOutbox, servers.mailDir);
  }
});
