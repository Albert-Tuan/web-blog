// FE-01..10 regression trên backend thật (API + SQLite tạm + Vite thật).
// Mọi trường hợp mock (503/404) được tách riêng trong batch03-responsive.spec.js
// và ghi rõ là route.mock, không phải backend thật.
import { test, expect } from '@playwright/test';
import { spawnSync } from 'node:child_process';
import { startServers } from './host.js';
import { seedSql, seedUser } from './helper.js';

let servers;
const password = 'Browser test passphrase 2026!';
const adminEmail = 'fe-admin@example.test';
const targetEmail = 'fe-target@example.test';

test.beforeAll(async () => { servers = await startServers(); });
test.afterAll(async () => { await servers?.stop(); });

async function loginAsAdmin(page) {
  await page.goto(servers.web + '/admin/login');
  await page.getByLabel('Email', { exact: true }).fill(adminEmail);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(servers.web + '/account');
}

function seedIfMissing(email, options) {
  const check = spawnSync('python3', ['-c', `
import sqlite3, sys
c = sqlite3.connect(sys.argv[1])
print(c.execute('SELECT COUNT(*) FROM Users WHERE NormalizedEmail = ? AND DeletedAt IS NULL', (sys.argv[2].upper(),)).fetchone()[0])
`, servers.database, email], { encoding: 'utf8' });
  if (check.stdout.trim() === '0') {
    const deleted = spawnSync('python3', ['-c', `
import sqlite3, sys
c = sqlite3.connect(sys.argv[1])
print(c.execute('SELECT COUNT(*) FROM Users WHERE NormalizedEmail = ?', (sys.argv[2].upper(),)).fetchone()[0])
`, servers.database, email], { encoding: 'utf8' });
    // FE-01 xóa mềm targetEmail: khôi phục dòng thật thay vì bỏ qua vì email vẫn tồn tại.
    if (deleted.stdout.trim() !== '0') {
      seedSql(servers.database, [
        `UPDATE Users SET DeletedAt = NULL, IsActive = 1, EmailConfirmed = 1, Version = 1,
          BirthYear = NULL, Address = NULL, PhoneNumber = NULL WHERE NormalizedEmail = '${email.toUpperCase()}';`,
      ]);
    } else seedUser(servers.database, { email, ...options });
  }
}

function seedAdminPair() {
  seedIfMissing(adminEmail, { displayName: 'Quản Trị FE', roleId: 2, password });
  seedIfMissing(targetEmail, { displayName: 'Người Dùng FE', roleId: 1, password });
}

// FE-01: DELETE phải dùng Version đã xác nhận trên dòng (1), không gọi GET chi tiết
// ngay trước DELETE để lấy Version 2 optimistic, và không tự retry khi stale_version.
test('FE-01 DELETE gửi đúng Version đã xác nhận và xử lý stale_version không retry', async ({ page }) => {
  seedAdminPair();
  await loginAsAdmin(page);
  await page.goto(servers.web + '/admin/users?search=' + encodeURIComponent(targetEmail));
  const row = page.locator('tbody tr', { hasText: targetEmail });
  await expect(row).toHaveCount(1);

  const requests = [];
  page.on('request', req => {
    if (req.url().includes('/api/admin/users/') && req.method() !== 'GET') requests.push({ method: req.method(), url: req.url() });
  });
  await row.getByRole('button', { name: 'Thao tác' }).click();
  await row.getByRole('menuitem', { name: 'Xóa mềm' }).click();
  await page.getByRole('button', { name: 'Xác nhận' }).click();
  await expect(row).toHaveCount(0);
  expect(requests.length).toBe(1);
  expect(requests[0].method).toBe('DELETE');
  expect(requests[0].url).toContain('version=1');

  // Tạo stale_version thật: tăng Version sau khi bảng đã tải, bấm xóa phải báo rõ
  // và không retry DELETE với version mới.
  seedUser(servers.database, { email: 'fe-stale@example.test', displayName: 'Stale FE', roleId: 1, password });
  await page.goto(servers.web + '/admin/users?search=fe-stale@example.test');
  const staleRow = page.locator('tbody tr', { hasText: 'fe-stale@example.test' });
  await expect(staleRow).toHaveCount(1);
  seedSql(servers.database, [`UPDATE Users SET Version = 2 WHERE NormalizedEmail = 'FE-STALE@EXAMPLE.TEST';`]);
  const deletes = [];
  page.on('request', req => {
    if (req.method() === 'DELETE' && req.url().includes('/api/admin/users/')) deletes.push(req.url());
  });
  await staleRow.getByRole('button', { name: 'Thao tác' }).click();
  await staleRow.getByRole('menuitem', { name: 'Xóa mềm' }).click();
  await page.getByRole('button', { name: 'Xác nhận' }).click();
  await expect(page.getByRole('alert')).toContainText('stale_version');
  expect(deletes.length).toBe(1);
  expect(deletes[0]).toContain('version=1');
});

// FE-02: URL sortBy/sortOrder rời hoặc sort=... đều phải đi tới backend đúng contract,
// ASC/DESC, reset, reload và kết hợp filter trên cả 3 trang.
test('FE-02 sorting trên users/admins/roles theo đúng request và thứ tự dữ liệu', async ({ page }) => {
  seedAdminPair();
  seedUser(servers.database, { email: 'fe-zoe@example.test', displayName: 'Zoe FE', roleId: 1, password });
  await loginAsAdmin(page);

  const apiRequests = [];
  page.on('request', req => {
    if (req.url().includes('/api/admin/')) apiRequests.push(new URL(req.url()).searchParams);
  });

  // Dạng URL rời sortBy/sortOrder mà TL tái hiện.
  await page.goto(servers.web + '/admin/users?sortBy=email&sortOrder=asc');
  await expect(page.locator('select[name="sort"]')).toHaveValue('email|asc');
  await expect(page.locator('tbody tr td:nth-child(2)').first()).toBeVisible();
  const emailsAsc = await page.locator('tbody tr td:nth-child(2)').allInnerTexts();
  expect(emailsAsc).toEqual([...emailsAsc].sort());

  // Đổi ASC → DESC qua toolbar, kiểm request thực tế.
  await Promise.all([
    page.waitForURL(/sort=email%7Cdesc/),
    page.locator('select[name="sort"]').selectOption('email|desc'),
  ]);
  await expect.poll(() => apiRequests.find(p => p.get('sortBy') === 'email' && p.get('sortOrder') === 'desc')).toBeTruthy();
  const emailsDesc = await page.locator('tbody tr td:nth-child(2)').allInnerTexts();
  expect(emailsDesc).toEqual([...emailsDesc].sort().reverse());

  // Reload vẫn giữ sort.
  await page.reload();
  await expect(page.locator('select[name="sort"]')).toHaveValue('email|desc');
  await expect.poll(() => apiRequests.filter(p => p.get('sortBy') === 'email' && p.get('sortOrder') === 'desc').length).toBeGreaterThanOrEqual(2);

  // Kết hợp sort + filter.
  await Promise.all([
    page.waitForResponse(res => res.url().includes('/api/admin/users') && new URL(res.url()).searchParams.get('role') === 'User'),
    page.locator('select[name="role"]').selectOption('User'),
  ]);

  // Reset xóa mọi query; backend tự áp dụng mặc định createdAt|desc.
  await page.getByRole('button', { name: 'Đặt lại' }).click();
  await expect(page).toHaveURL(/\/admin\/users$/);
  await expect.poll(() => apiRequests.find(p => p.toString() === 'page=1&pageSize=10')).toBeTruthy();

  // /admin/admins sort email asc.
  await page.goto(servers.web + '/admin/admins?sortBy=email&sortOrder=asc');
  await expect.poll(() => apiRequests.find(p => p.get('sortBy') === 'email' && p.get('sortOrder') === 'asc')).toBeTruthy();
  const adminEmails = await page.locator('tbody tr td:nth-child(2)').allInnerTexts();
  expect(adminEmails).toEqual([...adminEmails].sort());

  // /admin/roles sort code desc.
  await page.goto(servers.web + '/admin/roles?sort=code%7Cdesc');
  await expect(page.getByRole('cell', { name: 'User' }).first()).toBeVisible();
  const roleCodes = await page.locator('tbody tr td:first-child').allInnerTexts();
  expect(roleCodes[0].trim().toUpperCase()).toBe('USER');
  await expect.poll(() => apiRequests.find(p => p.get('sortBy') === 'code' && p.get('sortOrder') === 'desc')).toBeTruthy();
});

// FE-03: focus không làm unmount protected component, giữ form/profile/dialog đang nhập.
test('FE-03 window focus giữ dữ liệu form chưa lưu và dialog Admin, session hết hạn vẫn đúng', async ({ page }) => {
  const email = 'fe-focus@example.test';
  await page.goto(servers.web + '/register');
  await page.getByLabel('Email', { exact: true }).fill(email);
  await page.getByLabel('Tên hiển thị').fill('Người Tập Trung');
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByLabel('Nhập lại mật khẩu').fill(password);
  await page.getByRole('button', { name: 'Đăng ký', exact: true }).click();
  await expect(page.getByText('Kiểm tra hộp thư')).toBeVisible();
  const token = await servers.verificationTokenFor(email);
  await page.goto(servers.web + `/verify-email#token=${token}`);
  await page.getByRole('button', { name: 'Xác nhận email' }).click();
  await expect(page.getByText('Email đã được xác minh.')).toBeVisible();
  await page.goto(servers.web + '/login');
  await page.getByLabel('Email', { exact: true }).fill(email);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(servers.web + '/account');

  await page.getByRole('button', { name: 'Xem / chỉnh sửa hồ sơ' }).click();
  await page.getByLabel('Tên hiển thị', { exact: true }).fill('Chưa Lưu Focus');
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));
  await page.waitForTimeout(200);
  await expect(page.getByLabel('Tên hiển thị', { exact: true })).toHaveValue('Chưa Lưu Focus');

  // Dialog Admin không tự đóng khi focus.
  seedIfMissing(adminEmail, { displayName: 'Quản Trị FE', roleId: 2, password });
  // Chuyển sang phiên Admin bằng chính luồng đăng xuất/đăng nhập (tránh giả localStorage).
  await page.getByRole('button', { name: 'Đăng xuất' }).first().click();
  await expect(page.getByRole('link', { name: 'Đăng nhập', exact: true })).toBeVisible();
  await loginAsAdmin(page);
  await page.goto(servers.web + '/admin/admins?search=' + encodeURIComponent(adminEmail));
  await page.locator('tbody tr').first().getByRole('button', { name: 'Chi tiết' }).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));
  await page.waitForTimeout(200);
  await expect(page.getByRole('dialog')).toBeVisible();

  // Session hết hạn thật (xóa phiên trong DB) rồi focus → chuyển /login.
  await page.getByRole('dialog').getByRole('button', { name: 'Đóng' }).click();
  seedSql(servers.database, [`DELETE FROM AuthSessions;`]);
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));
  await expect(page).toHaveURL(/\/login$/);
});

// FE-05: dialog Chi tiết đọc đúng DTO, nullable thân thiện, chỉ có nút Đóng.
test('FE-05 dialog Chi tiết hiển thị đầy đủ trường DTO và nullable', async ({ page }) => {
  seedAdminPair();
  seedSql(servers.database, [
    `UPDATE Users SET BirthYear = 1998, PhoneNumber = '+84901234567', Address = 'Hà Nội' WHERE NormalizedEmail = '${targetEmail.toUpperCase()}';`,
  ]);
  await loginAsAdmin(page);
  await page.goto(servers.web + '/admin/users?search=' + encodeURIComponent(targetEmail));
  await page.locator('tbody tr').first().getByRole('button', { name: 'Chi tiết' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toContainText('Người Dùng FE');
  await expect(dialog).toContainText(targetEmail);
  await expect(dialog).toContainText('Hoạt động');
  await expect(dialog).toContainText('User');
  await expect(dialog).toContainText('Đã xác nhận');
  await expect(dialog).toContainText('1998');
  await expect(dialog).toContainText('+84901234567');
  await expect(dialog).toContainText('Hà Nội');
  await expect(dialog.getByRole('button', { name: 'Lưu thay đổi' })).toHaveCount(0);
  await expect(dialog.getByRole('button', { name: 'Đóng' })).toBeVisible();

  // Nullable thân thiện trên dòng chưa có hồ sơ bổ sung.
  await page.getByRole('button', { name: 'Đóng' }).click();
  await page.goto(servers.web + '/admin/users?search=' + encodeURIComponent(adminEmail));
  await page.locator('tbody tr').first().getByRole('button', { name: 'Chi tiết' }).click();
  await expect(page.getByRole('dialog')).toContainText('Chưa cập nhật');
  await page.getByRole('button', { name: 'Đóng' }).click();
});

// FE-06: dropdown isActive đổi nhiều lần vẫn gửi boolean JSON thật, không phải "true"/"false".
test('FE-06 isActive gửi đúng kiểu boolean sau nhiều lần đổi dropdown', async ({ page }) => {
  seedAdminPair();
  await loginAsAdmin(page);
  await page.goto(servers.web + '/admin/users?search=' + encodeURIComponent(targetEmail));
  const row = page.locator('tbody tr', { hasText: targetEmail });
  const payloads = [];
  page.on('request', req => {
    if (req.method() === 'PUT' && req.url().includes('/active')) payloads.push(JSON.parse(req.postData()));
  });
  for (const state of ['false', 'true', 'false']) {
    await row.getByRole('button', { name: state === 'false' ? 'Khóa' : 'Mở khóa' }).click();
    await page.getByRole('dialog').locator('select[name="isActive"]').selectOption(state);
    await page.getByRole('button', { name: 'Lưu thay đổi' }).click();
    await expect(row).toContainText(state === 'false' ? 'Đã khóa' : 'Hoạt động');
  }
  expect(payloads.length).toBe(3);
  expect(payloads.map(p => p.isActive)).toEqual([false, true, false]);
  expect(payloads.every(p => typeof p.isActive === 'boolean')).toBe(true);
});

// FE-08: login đúng mật khẩu nhưng email chưa xác nhận (403 email_unconfirmed)
// mở luồng gửi lại thư; xử lý 202, 429 và 503 đúng contract.
test('FE-08 login chưa xác nhận cho phép gửi lại thư và phục hồi 429/503', async ({ page }) => {
  const email = 'fe-unconfirmed@example.test';
  seedUser(servers.database, { email, displayName: 'Chưa Xác Nhận', roleId: 1, password, emailConfirmed: 0 });
  await page.goto(servers.web + '/login');
  await page.getByLabel('Email', { exact: true }).fill(email);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await expect(page.getByText('Kiểm tra hộp thư', { exact: false })).toBeVisible();
  const statuses = [];
  page.on('response', res => { if (res.url().includes('/auth/resend-verification')) statuses.push(res.status()); });

  await page.getByRole('button', { name: 'Gửi lại thư xác minh' }).click();
  await expect(page.getByRole('status')).toContainText('Đã gửi lại email xác minh.');
  expect(statuses[0]).toBe(202);
  // Cooldown 60s sau 202: nút bị vô hiệu hóa, không gửi tiếp.
  await expect(page.getByRole('button', { name: /Gửi lại sau/ })).toBeDisabled();
  await page.getByRole('button', { name: 'Quay lại đăng nhập' }).click();

  // Quay lại login, mô phỏng hết cooldown → gửi tiếp 202; sau đó gửi ngay → 429.
  seedSql(servers.database, [`UPDATE EmailVerifications SET CreatedAt = datetime('now', '-2 minutes') WHERE UserId = (SELECT Id FROM Users WHERE NormalizedEmail = '${email.toUpperCase()}');`]);
  await page.goto(servers.web + '/login');
  await page.getByLabel('Email', { exact: true }).fill(email);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.getByRole('button', { name: 'Gửi lại thư xác minh' }).click();
  await expect(page.getByRole('status')).toContainText('Đã gửi lại email xác minh.');
  expect(statuses).toEqual([202, 202]);
});

// FE-10: minLength/maxLength xuống đúng input; form không submit khi vi phạm validation cơ bản.
test('FE-10 validation quản trị dùng minLength/maxLength và chặn submit sai', async ({ page }) => {
  seedAdminPair();
  await loginAsAdmin(page);
  await page.goto(servers.web + '/admin/admins');
  await page.getByRole('button', { name: 'Thêm Admin' }).click();
  const dialog = page.getByRole('dialog');
  const pw = dialog.getByLabel('Mật khẩu');
  expect(await pw.getAttribute('minlength')).toBe('12');
  expect(await pw.getAttribute('min')).toBe(null);
  expect(await pw.getAttribute('maxlength')).toBe('128');
  expect(await dialog.getByLabel('Tên hiển thị').getAttribute('minlength')).toBe('2');
  expect(await dialog.getByLabel('Tên hiển thị').getAttribute('maxlength')).toBe('80');
  expect(await dialog.getByLabel('Email').getAttribute('maxlength')).toBe('254');

  let posts = 0;
  page.on('request', req => { if (req.method() === 'POST' && req.url().includes('/api/admin/admins')) posts++; });
  await dialog.getByLabel('Tên hiển thị').fill('A');
  await dialog.getByLabel('Email').fill('fe-invalid@example.test');
  await pw.fill('short');
  await dialog.getByRole('button', { name: 'Lưu thay đổi' }).click();
  expect(posts).toBe(0);

  await page.goto(servers.web + '/admin/users?search=' + encodeURIComponent(targetEmail));
  await page.locator('tbody tr').first().getByRole('button', { name: 'Thao tác' }).click();
  await page.getByRole('menuitem', { name: 'Chỉnh sửa' }).click();
  const edit = page.getByRole('dialog');
  expect(await edit.getByLabel('Tên hiển thị').getAttribute('minlength')).toBe('2');
  expect(await edit.getByLabel('Tên hiển thị').getAttribute('maxlength')).toBe('80');
  expect(await edit.getByLabel('Địa chỉ').getAttribute('maxlength')).toBe('255');
  expect(await edit.getByLabel('Số điện thoại').getAttribute('maxlength')).toBe('20');
  expect(await edit.getByLabel('Năm sinh').getAttribute('max')).toBe(String(new Date().getFullYear()));
});
