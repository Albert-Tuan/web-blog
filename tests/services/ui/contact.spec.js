import { test, expect } from '@playwright/test';
import { DatabaseSync } from 'node:sqlite';
import { startServers } from '../../identity/ui/host.js';
import { passwordHash } from '../../identity/ui/helper.js';

// API thật + Vite thật + SQLite tạm, dùng chung host kiểm thử của TV1.
const PASSWORD = 'Mat-khau-test-123';
let servers;

test.beforeAll(async () => {
  process.env.Contacts__RequestsPerMinute = '100';
  servers = await startServers();
  const db = new DatabaseSync(servers.database);
  const now = '2026-12-21 00:00:00';
  db.prepare(`INSERT INTO Users (Email, NormalizedEmail, DisplayName, SearchText, PasswordHash, RoleId, IsActive, EmailConfirmed, Version, CreatedAt, UpdatedAt)
    VALUES ('chi@example.test', 'CHI@EXAMPLE.TEST', 'Chi', 'CHI', ?, (SELECT Id FROM Roles WHERE Code = 'Admin'), 1, 1, 1, ?, ?)`)
    .run(passwordHash(PASSWORD), now, now);
  const add = db.prepare(`INSERT INTO Contacts (Name, Email, Subject, Message, SearchText, Status, Version, CreatedAt, UpdatedAt)
    VALUES (?, 'khach@example.test', 'Dữ liệu mẫu', 'Nội dung mẫu để thử', ?, 'New', 1, ?, ?)`);
  for (let i = 1; i <= 11; i++) add.run(`Khách ${i}`, `KHÁCH ${i}`, now, now);
  db.close();
});
test.afterAll(async () => { await servers?.stop(); });

async function fillForm(page) {
  await page.goto(`${servers.web}/contact`);
  await page.getByLabel('Tên của bạn').fill('Nguyễn Bình');
  await page.getByLabel('Email').fill('binh@example.test');
  await page.getByLabel('Chủ đề').fill('Hỏi về Premium');
  await page.getByLabel('Nội dung').fill('Dòng một\n<b>không phải HTML</b>');
}

async function loginAdmin(page) {
  await page.goto(`${servers.web}/admin/login`);
  await page.getByLabel(/email/i).fill('chi@example.test');
  await page.locator('input[type="password"]').first().fill(PASSWORD);
  await page.locator('form button[type="submit"]').click();
  await expect(page).not.toHaveURL(/admin\/login/);
}

const noHorizontalScroll = page =>
  page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);

test('S01: mất mạng thì báo lỗi, giữ dữ liệu; gửi lại thì có mã liên hệ', async ({ page }) => {
  await fillForm(page);
  await page.route('**/api/contacts', route => route.abort());
  await page.getByRole('button', { name: /Gửi tin nhắn/ }).click();
  await expect(page.getByRole('alert')).toContainText('Không kết nối được API');
  await expect(page.getByText('Đã gửi liên hệ thành công')).toHaveCount(0);
  await expect(page.getByLabel('Tên của bạn')).toHaveValue('Nguyễn Bình');

  await page.unroute('**/api/contacts');
  await page.getByRole('button', { name: /Gửi tin nhắn/ }).click();
  await expect(page.getByRole('status')).toContainText(/Mã liên hệ của bạn là #\d+/);
  await expect(page.getByLabel('Tên của bạn')).toHaveValue('');
});

test('lỗi từ API hiện dưới đúng ô', async ({ page }) => {
  await fillForm(page);
  await page.getByLabel('Chủ đề').fill('     '); // Qua được kiểm tra HTML, API từ chối.
  await page.getByRole('button', { name: /Gửi tin nhắn/ }).click();
  await expect(page.locator('#subject-error')).toContainText('Chủ đề phải từ 3');
  await expect(page.getByLabel('Nội dung')).toHaveValue(/Dòng một/);
});

test('S01/S06: Admin tìm, lọc, sắp xếp, qua trang và đổi trạng thái', async ({ page }) => {
  await loginAdmin(page);
  await page.goto(`${servers.web}/admin/contacts`);
  const rows = page.locator('tbody tr');
  await expect(rows).toHaveCount(10);
  await page.getByRole('button', { name: 'Sau →' }).click();
  await expect(page).toHaveURL(/page=2/);
  await expect(rows).toHaveCount(2);

  // Sắp xếp quay về trang 1 và thật sự đổi thứ tự.
  await page.getByLabel('Sắp xếp').selectOption('name|desc');
  await expect(page).not.toHaveURL(/page=/);
  await expect(rows.first()).toContainText('Nguyễn Bình');

  await page.getByLabel('Tìm kiếm').fill('nguyễn bình');
  await expect(rows).toHaveCount(1);
  await page.reload();
  await expect(rows).toHaveCount(1);

  await page.getByRole('button', { name: 'Xem' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toContainText('<b>không phải HTML</b>');
  await dialog.getByRole('button', { name: 'Đánh dấu đã đọc' }).click();
  await expect(dialog.locator('.dd-badge')).toHaveText('Đã đọc');
  await expect(rows.first()).toContainText('Đã đọc');

  // Người khác sửa trước: báo lỗi rồi tải lại trạng thái mới nhất.
  const db = new DatabaseSync(servers.database);
  db.exec(`UPDATE Contacts SET Status = 'Resolved', Version = Version + 1 WHERE Name = 'Nguyễn Bình'`);
  db.close();
  await dialog.getByRole('button', { name: 'Đánh dấu đã xử lý' }).click();
  await expect(dialog.getByRole('alert')).toContainText('người khác cập nhật');
  await expect(dialog.locator('.dd-badge')).toHaveText('Đã xử lý');
  await expect(dialog.getByRole('button')).toHaveCount(1);
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);

  await page.getByRole('button', { name: 'Đặt lại' }).click();
  await page.locator('select[name="status"]').selectOption('Resolved');
  await expect(rows).toHaveCount(1);
  await page.getByLabel('Đến ngày (UTC)').fill('2026-12-20');
  await expect(page.getByText('Chưa có dữ liệu.')).toBeVisible();
});

test('không tràn ngang ở 375px và 1440px', async ({ page }) => {
  await loginAdmin(page);
  for (const width of [375, 1440]) {
    await page.setViewportSize({ width, height: 900 });
    for (const path of ['contact', 'admin/contacts']) {
      await page.goto(`${servers.web}/${path}`);
      await expect(path === 'contact' ? page.getByLabel('Nội dung') : page.locator('tbody tr').first()).toBeVisible();
      if (process.env.SHOTS) await page.screenshot({ path: `${process.env.SHOTS}/${path.replace('/', '-')}-${width}.png`, fullPage: true });
      expect(await noHorizontalScroll(page)).toBeLessThanOrEqual(2);
    }
  }
});
