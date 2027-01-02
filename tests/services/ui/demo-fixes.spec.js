import { test, expect } from '@playwright/test';
import { DatabaseSync } from 'node:sqlite';
import { startServers } from './host.js';
import { passwordHash } from '../../identity/ui/helper.js';

// Các lỗi thấy khi demo: quyền sau đăng xuất, vị trí cuộn, chỗ hiện thông báo, menu quản trị.
const PASSWORD = 'Mat-khau-test-123';
let servers;

test.beforeAll(async () => {
  servers = await startServers();
  const db = new DatabaseSync(servers.database);
  const now = '2026-12-21 00:00:00';
  const addUser = db.prepare(`INSERT INTO Users (Email, NormalizedEmail, DisplayName, SearchText, PasswordHash, RoleId, IsActive, EmailConfirmed, Version, CreatedAt, UpdatedAt)
    VALUES (?, ?, ?, ?, ?, (SELECT Id FROM Roles WHERE Code = ?), 1, 1, 1, ?, ?)`);
  for (const [name, role] of [['chi', 'Admin'], ['binh', 'User']])
    addUser.run(`${name}@example.test`, `${name.toUpperCase()}@EXAMPLE.TEST`, name, name.toUpperCase(), passwordHash(PASSWORD), role, now, now);
  db.prepare("UPDATE Posts SET AuthorId = (SELECT Id FROM Users WHERE Email = 'binh@example.test') WHERE Id = 1").run();
  db.close();
});
test.afterAll(async () => { await servers?.stop(); });

async function login(page, email, path = '/login') {
  await page.goto(servers.web + path);
  await page.locator('#email').fill(email);
  await page.locator('#password').fill(PASSWORD);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
}

test('đăng xuất khi đang mở bài thì mất ngay nút Sửa/Xóa', async ({ page }) => {
  await login(page, 'binh@example.test');
  await expect(page).toHaveURL(`${servers.web}/account`);
  await page.goto(`${servers.web}/blog/1`);
  await expect(page.getByRole('link', { name: 'Sửa bài viết' })).toBeVisible();
  await page.locator('.user-menu-button').click();
  await page.getByRole('button', { name: 'Đăng xuất' }).click();
  await expect(page.locator('.auth-nav').getByRole('link', { name: 'Đăng nhập', exact: true })).toBeVisible();
  await expect(page.locator('article h1')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Sửa bài viết' })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Xóa bài viết' })).toHaveCount(0);
});

test('sang trang khác thì về đầu trang, có trang Chính sách riêng tư', async ({ page }) => {
  await page.goto(`${servers.web}/blog`);
  await expect(page.locator('.post-card').first()).toBeVisible();
  await page.evaluate(() => window.scrollTo({ top: document.body.scrollHeight, behavior: 'instant' }));
  expect(await page.evaluate(() => window.scrollY)).toBeGreaterThan(200);
  await page.getByRole('link', { name: 'Chính sách riêng tư' }).click();
  await expect(page.getByRole('heading', { level: 1, name: /Chính sách riêng tư/ })).toBeVisible();
  expect(await page.evaluate(() => window.scrollY)).toBe(0);
});

test('thông báo gửi liên hệ và lưu hồ sơ nằm trong tầm nhìn', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 700 });
  await page.goto(`${servers.web}/contact`);
  await page.getByLabel('Tên của bạn').fill('Nguyễn Bình');
  await page.getByLabel('Email').fill('binh@example.test');
  await page.getByLabel('Chủ đề').fill('Hỏi về Premium');
  await page.getByLabel('Nội dung').fill('Nội dung đủ mười ký tự');
  await page.getByRole('button', { name: /Gửi tin nhắn/ }).click();
  await expect(page.getByRole('status')).toBeInViewport();

  await login(page, 'binh@example.test');
  await page.getByRole('button', { name: 'Xem / chỉnh sửa hồ sơ' }).click();
  await page.getByRole('button', { name: 'Lưu hồ sơ' }).click();
  await expect(page.getByText('Đã cập nhật hồ sơ.')).toBeInViewport();
});

test('Admin đăng nhập xong vào /admin, menu chỉ sáng một mục', async ({ page }) => {
  await login(page, 'chi@example.test', '/admin/login');
  await expect(page).toHaveURL(`${servers.web}/admin`);
  // Mỗi loại trang có một menu riêng; chỉ tính mục đang nhìn thấy.
  const active = page.locator('a[aria-current="page"]:visible');
  for (const [path, href] of [['/admin', '/admin'], ['/admin/posts', '/admin/posts'], ['/account/payments', '/account/payments'], ['/blog/new', '/blog/new'], ['/blog/1', '/blog']]) {
    await page.goto(servers.web + path);
    await expect(page.locator('.user-menu-button')).toBeVisible();
    if (path.startsWith('/account')) await page.locator('.user-menu-button').click();
    await expect(active).toHaveCount(1);
    await expect(active).toHaveAttribute('href', href);
  }
});

test('ba nhóm menu: chung, cá nhân, quản trị', async ({ page }) => {
  const mainLinks = page.getByRole('navigation', { name: 'Điều hướng chính' }).getByRole('link');
  const menuButton = page.locator('.user-menu-button');
  const adminLink = page.getByRole('link', { name: 'Trang quản trị' });

  await login(page, 'binh@example.test');
  await expect(mainLinks).toHaveCount(7);
  await menuButton.click();
  await expect(page.getByRole('link', { name: 'Bài viết của tôi' })).toBeVisible();
  await expect(adminLink).toHaveCount(0);
  await page.keyboard.press('Escape');
  await expect(menuButton).toHaveAttribute('aria-expanded', 'false');
  await expect(menuButton).toBeFocused();
  await menuButton.click();
  await page.locator('h1').first().click();
  await expect(menuButton).toHaveAttribute('aria-expanded', 'false');
  await page.goto(`${servers.web}/admin`);
  await expect(page.getByText('403 – Không có quyền')).toBeVisible();
  await expect(page.getByRole('navigation', { name: 'Menu quản trị' })).toHaveCount(0);

  await menuButton.click();
  await page.getByRole('button', { name: 'Đăng xuất' }).click();
  await expect(page.locator('.auth-nav').getByRole('link', { name: 'Đăng nhập', exact: true })).toBeVisible();
  await login(page, 'chi@example.test', '/admin/login');
  const sidebar = page.getByRole('navigation', { name: 'Menu quản trị' });
  await expect(sidebar.getByRole('link')).toHaveCount(9);
  await page.getByRole('link', { name: 'Xem trang web' }).click();
  await expect(mainLinks).toHaveCount(7);
  await menuButton.click();
  await adminLink.click();
  await expect(sidebar).toBeVisible();
});
