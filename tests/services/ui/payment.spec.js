import { test, expect } from '@playwright/test';
import { createHmac } from 'node:crypto';
import { DatabaseSync } from 'node:sqlite';
import { startServers } from '../../identity/ui/host.js';
import { passwordHash } from '../../identity/ui/helper.js';

// Trang VNPAY được giả bằng page.route; IPN ký bằng khóa test rồi gửi vào API thật.
const PASSWORD = 'Mat-khau-test-123';
const SECRET = 'khoa-chi-dung-trong-test';
let servers;

test.beforeAll(async () => {
  Object.assign(process.env, {
    Payment__Vnpay__TmnCode: 'TESTCODE', Payment__Vnpay__HashSecret: SECRET,
    Payment__Vnpay__BaseUrl: 'https://sandbox.example.test/pay',
    Payment__Vnpay__ReturnUrl: 'https://devdiary.example.test/api/payments/vnpay/return',
    Payment__RequestsPerMinute: '100',
  });
  servers = await startServers();
  const db = new DatabaseSync(servers.database);
  const now = '2026-12-21 00:00:00';
  const add = db.prepare(`INSERT INTO Users (Email, NormalizedEmail, DisplayName, SearchText, PasswordHash, RoleId, IsActive, EmailConfirmed, Version, CreatedAt, UpdatedAt)
    VALUES (?, ?, ?, ?, ?, (SELECT Id FROM Roles WHERE Code = ?), 1, 1, 1, ?, ?)`);
  add.run('an@example.test', 'AN@EXAMPLE.TEST', 'An', 'AN', passwordHash(PASSWORD), 'User', now, now);
  add.run('chi@example.test', 'CHI@EXAMPLE.TEST', 'Chi', 'CHI', passwordHash(PASSWORD), 'Admin', now, now);
  db.close();
});
test.afterAll(async () => { await servers?.stop(); });

async function fillLogin(page, email) {
  await page.getByLabel(/email/i).fill(email);
  await page.locator('input[type="password"]').first().fill(PASSWORD);
  await page.locator('form button[type="submit"]').click();
  await expect(page).not.toHaveURL(/login/);
}

function ipnUrl(orderRef, code = '00', status = '00') {
  const data = { vnp_Amount: '2900000', vnp_ResponseCode: code, vnp_TmnCode: 'TESTCODE',
    vnp_TransactionNo: String(Date.now()), vnp_TransactionStatus: status, vnp_TxnRef: orderRef };
  const query = new URLSearchParams(data).toString(); // Các khóa đã viết theo thứ tự A–Z.
  const hash = createHmac('sha512', SECRET).update(query).digest('hex');
  return `${servers.api}/api/payments/vnpay/ipn?${query}&vnp_SecureHash=${hash}`;
}

// Bấm mua và trả về mã đơn mà trang VNPAY nhận được.
async function buy(page) {
  await page.getByRole('button', { name: /qua VNPAY/ }).click();
  await page.waitForURL(/sandbox\.example\.test/);
  return new URL(page.url()).searchParams.get('vnp_TxnRef');
}

const shot = async (page, name) => {
  if (process.env.SHOTS) await page.screenshot({ path: `${process.env.SHOTS}/${name}.png`, fullPage: true, animations: 'disabled' });
};

test('S03: khách đăng nhập, mua, đợi IPN rồi mới mở Premium; Admin thấy doanh thu', async ({ page, context }) => {
  await context.route('https://sandbox.example.test/**', route => route.fulfill({ body: 'VNPAY giả' }));
  await page.goto(`${servers.web}/premium`);
  await expect(page.getByText('29.000đ')).toBeVisible();
  await page.getByRole('link', { name: 'Đăng nhập để mua' }).click();
  await fillLogin(page, 'an@example.test');
  await page.goto(`${servers.web}/premium`);
  await shot(page, 'premium');

  // Mất mạng lúc bấm mua: báo lỗi, bấm lại được.
  await page.route('**/api/payments', route => route.abort());
  await page.getByRole('button', { name: 'Mua qua VNPAY' }).click();
  await expect(page.getByRole('alert')).toContainText('Không kết nối được API');
  await page.unroute('**/api/payments');
  const orderRef = await buy(page);

  // Trình duyệt quay về trước IPN: chưa mở quyền.
  await page.goto(`${servers.web}/payment/result?orderRef=${orderRef}&vnp_ResponseCode=00`);
  await expect(page.getByRole('heading', { name: 'Đang chờ xác nhận' })).toBeVisible();
  expect((await (await page.request.get(ipnUrl(orderRef))).json()).RspCode).toBe('00');
  await expect(page.getByRole('heading', { name: 'Thanh toán thành công' })).toBeVisible({ timeout: 10_000 });

  await page.goto(`${servers.web}/account/payments`);
  await expect(page.getByText('Premium còn hạn đến')).toBeVisible();
  await page.getByRole('button', { name: 'Xem' }).click();
  await expect(page.getByRole('dialog')).toContainText('Đã thanh toán');
  await shot(page, 'account-payments');
  await page.keyboard.press('Escape');

  // Đơn thứ hai bị hủy: báo thất bại, không cộng ngày.
  await page.goto(`${servers.web}/premium`);
  const failed = await buy(page);
  await page.request.get(ipnUrl(failed, '24', '02'));
  await page.goto(`${servers.web}/payment/result?orderRef=${failed}`);
  await expect(page.getByRole('heading', { name: 'Thanh toán không thành công' })).toBeVisible();

  // Người khác mở link kết quả thì không thấy đơn; Admin xem số liệu và chi tiết.
  await context.clearCookies();
  await page.goto(`${servers.web}/payment/result?orderRef=${orderRef}`);
  await expect(page.getByRole('main').getByRole('link', { name: 'đăng nhập' })).toBeVisible();
  await page.goto(`${servers.web}/admin/login`);
  await fillLogin(page, 'chi@example.test');
  await page.goto(`${servers.web}/payment/result?orderRef=${orderRef}`);
  await expect(page.getByRole('alert')).toContainText('Không tìm thấy giao dịch');

  await page.goto(`${servers.web}/admin`);
  await expect(page.locator('.services-card', { hasText: 'Doanh thu' })).toContainText('29.000đ');
  await expect(page.locator('.services-card', { hasText: 'Đơn đã thanh toán' })).toContainText('1');
  await shot(page, 'dashboard');
  await page.locator('.services-card', { hasText: 'Doanh thu' }).getByRole('link').click();
  await expect(page.locator('tbody tr')).toHaveCount(1);
  await page.getByLabel('Tìm kiếm').fill(failed);
  await expect(page.getByText('Chưa có dữ liệu.')).toBeVisible();
  await page.getByRole('button', { name: 'Đặt lại' }).click();
  await expect(page.locator('tbody tr')).toHaveCount(2);
  await page.goto(`${servers.web}/premium`);
  await expect(page.getByText('Admin đã đọc được mọi bài')).toBeVisible();

  for (const width of [375, 1440]) {
    await page.setViewportSize({ width, height: 900 });
    for (const path of ['premium', 'admin', 'admin/payments', 'account/payments']) {
      await page.goto(`${servers.web}/${path}`);
      await expect(page.getByRole('main').getByRole('heading', { level: 1 })).toBeVisible();
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
      expect(overflow, `${path} ${width}`).toBeLessThanOrEqual(2);
    }
  }
});
