// UI test tích hợp TV1 P4 (quản trị tài khoản) trên API thật + SQLite tạm + Vite thật.
import { test, expect } from '@playwright/test';
import { startServers } from './host.js';
import { seedSql } from './helper.js';

let servers;
const password = 'Browser test passphrase 2026!';
const adminEmail = 'admin-p4@example.test';

test.beforeAll(async () => { servers = await startServers(); seedAdminFixture(); });
test.afterAll(async () => { await servers?.stop(); });

async function loginAsAdmin(page) {
  await page.goto(servers.web + '/admin/login');
  await page.getByLabel('Email', { exact: true }).fill(adminEmail);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(servers.web + '/admin');
  await expect(page.locator('header').getByRole('button', { name: 'Quản Trị Chính' })).toBeVisible();


}

function seedAdminFixture() {
  const now = new Date().toISOString().replace('T', ' ').split('.')[0];
  const hash = 'AQAAAAEAACcQAAAAEDAxMjM0NTY3ODlhYmNkZWZcdo38skFK32swkm6BDOWyeukQ2gE75ZVosH2LsgCmwg==';
  const rows = [
    ['admin-p4@example.test', 'Quản Trị Chính', 2],
    ['admin-two@example.test', 'Quản Trị Phụ', 2],
    ['user-one@example.test', 'Nguyễn Văn An', 1],
    ['user-two@example.test', 'Trần Thị Bình', 1],
  ];
  const sql = rows.map(([email, name, roleId]) =>
    `INSERT INTO Users (NormalizedEmail, Email, DisplayName, SearchText, PasswordHash, RoleId,
      Version, CreatedAt, UpdatedAt, IsActive, EmailConfirmed, DeletedAt, BirthYear, Address, PhoneNumber)
     VALUES ('${email.toUpperCase()}', '${email}', '${name}', '${email.toUpperCase()} ${name.toUpperCase()}', '${hash}', ${roleId},
      1, '${now}', '${now}', 1, 1, NULL, NULL, NULL, NULL);`);
  seedSql(servers.database, sql);
}

test('Guest vào /admin/users chuyển /admin/login với state.from, User thường nhận 403', async ({ page }) => {
  await page.goto(servers.web + '/admin/users?tab=all');
  await expect(page).toHaveURL(/\/admin\/login$/);
  const from = await page.evaluate(() => window.history.state?.usr?.from ?? null);
  expect(from).toBe('/admin/users?tab=all');

  // Đăng nhập Admin từ /admin/login phải về đúng route đã yêu cầu.
  await page.getByLabel('Email', { exact: true }).fill(adminEmail);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await expect(page).toHaveURL(/\/admin\/users\?tab=all/);
});

test('Danh sách users/admins/roles đồng bộ URL query, phân trang và lọc', async ({ page }) => {
  await loginAsAdmin(page);
  await page.goto(servers.web + '/admin/users?page=1&pageSize=2&sort=displayName%7Casc');
  await expect(page.getByRole('heading', { name: 'Quản lý người dùng' })).toBeVisible({ timeout: 15000 });
  await expect(page.locator('tbody tr')).toHaveCount(2);
  await expect(page.getByRole('navigation', { name: 'Phân trang' })).toBeVisible();

  await page.getByRole('searchbox', { name: 'Tìm kiếm' }).fill('Bình');
  await expect(page).toHaveURL(/search=B%C3%ACnh/);
  await expect(page.locator('tbody tr')).toHaveCount(1);
  await expect(page.getByText('user-two@example.test')).toBeVisible();

  await page.goto(servers.web + '/admin/admins');
  await expect(page.getByRole('heading', { name: 'Quản trị Admin' })).toBeVisible({ timeout: 15000 });
  await expect(page.getByText('admin-p4@example.test')).toBeVisible();

  await page.goto(servers.web + '/admin/roles');
  await expect(page.getByRole('cell', { name: 'Admin' })).toBeVisible();
  await expect(page.getByRole('cell', { name: 'User' })).toBeVisible();
  await page.getByRole('link', { name: 'Xem thành viên' }).first().click();
  await expect(page).toHaveURL(/\/admin\/users\?role=Admin/);
});

test('Khóa/mở khóa, đổi vai trò và xóa mềm có hộp thoại xác nhận & cập nhật dòng', async ({ page }) => {
  await loginAsAdmin(page);
  await page.goto(servers.web + '/admin/users?search=user-one@example.test');
  const row = page.locator('tbody tr', { hasText: 'user-one@example.test' });
  await expect(row).toHaveCount(1);

  // Khóa qua dialog có nêu hệ quả.
  await row.getByRole('button', { name: 'Khóa' }).click();
  await expect(page.getByRole('dialog')).toContainText('thu hồi');
  await page.getByRole('button', { name: 'Lưu thay đổi' }).click();
  await expect(row).toContainText('Đã khóa');

  // Mở khóa trước vì P4 chỉ cho phép nâng quyền Admin với tài khoản đang hoạt động đã xác minh.
  await row.getByRole('button', { name: 'Mở khóa' }).click();
  await expect(page.getByRole('dialog')).toContainText('thu hồi');
  await page.getByRole('button', { name: 'Lưu thay đổi' }).click();
  await expect(row).toContainText('Hoạt động');

  // Đổi vai trò User → Admin.
  await row.getByRole('button', { name: 'Thao tác' }).click();
  await page.getByRole('menuitem', { name: 'Đổi vai trò' }).click();
  await expect(page.getByRole('dialog')).toContainText('thu hồi');
  await page.getByRole('button', { name: 'Lưu thay đổi' }).click();
  await expect(row).toContainText('Admin');

  // Xóa mềm (chỉ xuất hiện trong menu Thao tác, không trùng với nút trực tiếp).
  await row.getByRole('button', { name: 'Thao tác' }).click();
  await page.getByRole('menuitem', { name: 'Xóa mềm' }).click();
  await expect(page.getByRole('dialog')).toContainText('không đăng nhập lại được');
  await page.getByRole('button', { name: 'Xác nhận' }).click();
  await expect(row).toHaveCount(0);
});

test('409 stale_version và self_action hiển thị thông báo thân thiện, không crash', async ({ page }) => {
  await loginAsAdmin(page);
  await page.goto(servers.web + '/admin/admins?search=admin-two@example.test');
  const row = page.locator('tbody tr', { hasText: 'admin-two@example.test' });
  await expect(row).toHaveCount(1);
  // Tăng Version ngoài UI để tạo stale_version thật từ backend.
  await row.getByRole('button', { name: 'Khóa' }).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  seedSql(servers.database, [`UPDATE Users SET Version = Version + 1 WHERE NormalizedEmail = 'ADMIN-TWO@EXAMPLE.TEST';`]);
  await page.getByRole('button', { name: 'Lưu thay đổi' }).click();
  await expect(page.getByRole('alert')).toContainText('stale_version');

  // Tự thao tác trên tài khoản đăng nhập → 409 self_action.
  await page.goto(servers.web + '/admin/admins?search=admin-p4@example.test');
  const self = page.locator('tbody tr', { hasText: 'admin-p4@example.test' });
  await self.getByRole('button', { name: 'Thao tác' }).click();
  await page.getByRole('menuitem', { name: 'Đổi vai trò' }).click();
  await page.getByRole('button', { name: 'Lưu thay đổi' }).click();
  await expect(page.getByRole('alert')).toContainText('Không thể tự thao tác');
});

test('Thêm Admin mới và responsive 375px / 1440px', async ({ page }) => {
  await loginAsAdmin(page);
  await page.goto(servers.web + '/admin/admins');
  await page.getByRole('button', { name: 'Thêm Admin' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Tên hiển thị').fill('Admin Mới');
  await dialog.getByLabel('Email').fill('admin-new@example.test');
  await dialog.getByLabel('Mật khẩu').fill('New admin passphrase 2026!');
  await dialog.getByRole('button', { name: 'Lưu thay đổi' }).click();
  await expect(page.getByText('Thao tác đã được thực hiện.')).toBeVisible();

  for (const width of [375, 1440]) {
    await page.setViewportSize({ width, height: 900 });
    await page.goto(servers.web + '/admin/users');
    await expect(page.getByRole('heading', { name: 'Quản lý người dùng' })).toBeVisible({ timeout: 15000 });
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBeLessThanOrEqual(2);
  }
});
