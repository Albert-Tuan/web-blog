// Final polish regression: UI-R1 mobile card, UI-R2 action consolidation,
// UI-R3 Google sign-in, UI-R4 compact mobile header, CODE-01 single debounce,
// CODE-02 profile save lifecycle, CODE-03 profile fetch recovery.
import { test, expect } from '@playwright/test';
import { startServers } from './host.js';
import { seedUser } from './helper.js';

let servers;
const password = 'Browser test passphrase 2026!';
const adminEmail = 'polish-admin@example.test';
const memberEmail = 'polish-member@example.test';
const longName = 'Nguyễn Văn Đăng Ký Tên Dài Hợp Lệ Cho Kiểm Thử Giao Diện Quản Trị 2026';

test.beforeAll(async () => {
  servers = await startServers();
  seedUser(servers.database, { email: adminEmail, displayName: 'Quản Trị Polish', roleId: 2, password });
  seedUser(servers.database, { email: memberEmail, displayName: 'Thành Viên Polish', roleId: 1, password });
  seedUser(servers.database, { email: 'polish-long@example.test', displayName: longName, roleId: 1, password });
});
test.afterAll(async () => { await servers?.stop(); });

async function login(page, email, admin = false) {
  await page.goto(servers.web + (admin ? '/admin/login' : '/login'));
  await page.getByLabel('Email', { exact: true }).fill(email);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(servers.web + (admin ? '/admin' : '/account'));
}

test('UI-R1/R2 mobile card: thông tin đầy đủ, tối đa 3 thao tác trực tiếp, mỗi chức năng một vị trí', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 812 });
  await login(page, adminEmail, true);
  await page.goto(servers.web + '/admin/users?search=polish-long@example.test');
  const card = page.locator('tbody tr', { hasText: 'polish-long@example.test' });
  await expect(card).toBeVisible();
  await expect(card).toContainText(longName);
  await expect(card.getByText('polish-long@example.test')).toBeVisible();
  await expect(card).toContainText('User');
  await expect(card).toContainText('Hoạt động');
  await expect(card).toContainText('Đã xác nhận');
  const direct = card.locator('.dd-row-actions > button, .dd-row-actions > .dd-action-menu > button');
  expect(await direct.count()).toBeLessThanOrEqual(3);
  await expect(card.getByRole('button', { name: 'Chi tiết' })).toBeVisible();
  await expect(card.getByRole('button', { name: 'Thao tác' })).toBeVisible();
  // Secondary actions only inside the menu (closed menu => not visible).
  await expect(page.getByRole('menuitem', { name: 'Chỉnh sửa' })).toHaveCount(0);
  await card.getByRole('button', { name: 'Thao tác' }).click();
  await expect(page.getByRole('menuitem', { name: 'Chỉnh sửa' })).toBeVisible();
  await expect(page.getByRole('menuitem', { name: 'Đổi vai trò' })).toBeVisible();
  await expect(page.getByRole('menuitem', { name: 'Xóa mềm' })).toBeVisible();
  // Name wrapping: the card is not squeezed into one word per line.
  const nameHeight = await card.locator('.dd-cell-name').evaluate(el => el.getBoundingClientRect().height);
  expect(nameHeight).toBeLessThan(120);
  await page.keyboard.press('Escape');
  await expect(page.getByRole('menuitem', { name: 'Chỉnh sửa' })).toHaveCount(0);
});

test('UI-R2 menu dòng cuối mở lên trên và không bị cắt; chỉ một menu mở', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 812 });
  await login(page, adminEmail, true);
  await page.goto(servers.web + '/admin/users?pageSize=2');
  const rows = page.locator('tbody tr');
  await expect(rows.first()).toBeVisible();
  const last = rows.last();
  await last.getByRole('button', { name: 'Thao tác' }).click();
  const menu = page.locator('[role="menu"]');
  await expect(menu.getByRole('menuitem', { name: 'Xóa mềm' })).toBeVisible();
  const menuBox = await menu.boundingBox();
  expect(menuBox.y).toBeGreaterThanOrEqual(0);
  expect(menuBox.y + menuBox.height).toBeLessThanOrEqual(812);
  await page.keyboard.press('Escape');
  // Open first row menu; second row menu stays closed.
  await rows.first().getByRole('button', { name: 'Thao tác' }).click();
  await expect(page.locator('[role="menuitem"]:visible').first()).toBeVisible();
  expect(await page.locator('.dd-action-menu-list').count()).toBe(1);
});

test('UI-R3 Google sign-in polish: một nút, không lặp tiêu đề/kỹ thuật thừa', async ({ page }) => {
  await page.goto(servers.web + '/login');
  const google = page.getByRole('button', { name: 'Tiếp tục với Google' });
  await expect(google).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Tiếp tục với Google' })).toHaveCount(0);
  await expect(page.getByText('Không lưu access token')).toHaveCount(0);
  const box = await google.boundingBox();
  expect(box.height).toBeGreaterThanOrEqual(40);
  await page.goto(servers.web + '/admin/login');
  await expect(page.getByRole('button', { name: 'Tiếp tục với Google' })).toBeVisible();
});

test('UI-R4 header mobile gọn: Guest/User/Admin trên 375x812 và 812x375', async ({ page }) => {
  for (const viewport of [{ width: 375, height: 812 }, { width: 812, height: 375 }]) {
    await page.setViewportSize(viewport);

    // Guest: header đóng gọn, menu mở được bằng aria-expanded/controls, Escape đóng.
    await page.goto(servers.web + '/login');
    await page.waitForLoadState('networkidle');
    const guestHeaderH = await page.locator('.header').evaluate(el => el.getBoundingClientRect().height);
    expect(guestHeaderH, 'Guest header compact').toBeLessThan(viewport.height * 0.45);
    const toggle = page.getByRole('button', { name: 'Mở menu điều hướng' });
    await expect(toggle).toHaveAttribute('aria-expanded', 'false');
    const navId = await toggle.getAttribute('aria-controls');
    await toggle.click();
    await expect(page.getByRole('button', { name: 'Đóng menu điều hướng' })).toHaveAttribute('aria-expanded', 'true');
    await expect(page.locator(`#${navId}`)).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(toggle).toHaveAttribute('aria-expanded', 'false');

    // Member: thao tác phụ nằm trong drawer, đăng xuất thật.
    await login(page, memberEmail);
    const userHeaderH = await page.locator('.header').evaluate(el => el.getBoundingClientRect().height);
    expect(userHeaderH, 'User header compact').toBeLessThan(viewport.height * 0.45);
    await page.evaluate(() => window.dispatchEvent(new Event('focus')));
    await page.waitForLoadState('networkidle');
    await toggle.click();
    await expect(page.locator('.mobile-account-actions').getByRole('link', { name: /Viết bài/i })).toBeVisible();
    await expect(page.locator('.mobile-account-actions').getByRole('button', { name: 'Đăng xuất' })).toBeVisible();
    await page.locator('.mobile-account-actions').getByRole('button', { name: 'Đăng xuất' }).click();
    await page.waitForURL(/\/login$/);

    // Admin: menu chứa điều hướng quản trị từ manifest.
    await login(page, adminEmail, true);
    const adminHeaderH = await page.locator('.header').evaluate(el => el.getBoundingClientRect().height);
    expect(adminHeaderH, 'Admin header compact').toBeLessThan(viewport.height * 0.45);
    await toggle.click();
    await expect(page.locator('.navbar .nav-admin-item').first()).toBeVisible();
    await page.keyboard.press('Escape');
    // Đăng xuất để vòng lặp viewport sau bắt đầu ở trạng thái Guest.
    await toggle.click();
    await page.locator('.mobile-account-actions').getByRole('button', { name: 'Đăng xuất' }).click();
    await page.waitForURL(/\/login$/);
  }
});

test('CODE-01 search chỉ gửi một request sau debounce duy nhất', async ({ page }) => {
  await login(page, adminEmail, true);
  await page.goto(servers.web + '/admin/users');
  const searches = [];
  page.on('request', req => {
    const url = new URL(req.url());
    if (url.pathname.includes('/api/admin/users') && url.searchParams.has('search')) searches.push(url.searchParams.get('search'));
  });
  await page.locator('.dd-field-search input').fill('polish');
  await page.locator('.dd-field-search input').fill('polish-long');
  await expect.poll(() => searches.filter(s => s === 'polish-long').length).toBe(1);
  await page.waitForTimeout(500);
  expect(searches.filter(s => s === 'polish-long').length).toBe(1);
  expect(searches).not.toContain('polish');
});

test('CODE-02/03 profile: GET 503 có Thử lại; lưu giữ thông báo, cập nhật Header và không mất form', async ({ page }) => {
  await login(page, memberEmail);
  await page.goto(servers.web + '/account');
  let profileCalls = 0;
  await page.route('**/api/me/profile', async route => {
    if (route.request().method() !== 'GET') return route.continue();
    profileCalls += 1;
    if (profileCalls === 1) {
      await route.fulfill({ status: 503, contentType: 'application/json', body: '{"title":"Dịch vụ tạm thời không khả dụng."}' });
      return;
    }
    await route.continue();
  });
  await page.getByRole('button', { name: 'Xem / chỉnh sửa hồ sơ' }).click();
  await expect(page.getByRole('alert')).toContainText('Dịch vụ tạm thời');
  await page.getByRole('button', { name: 'Thử lại tải hồ sơ' }).click();
  await expect(page.getByLabel('Tên hiển thị', { exact: true })).toBeVisible();
  await page.unroute('**/api/me/profile');
  await page.getByLabel('Tên hiển thị', { exact: true }).fill('Tên Polish Mới');
  const puts = [];
  page.on('request', req => { if (req.method() === 'PUT' && req.url().includes('/api/me/profile')) puts.push(req.url()); });
  await page.getByRole('button', { name: 'Lưu hồ sơ' }).click();
  await expect(page.getByRole('status')).toContainText('Đã cập nhật hồ sơ.');
  await expect(page.getByLabel('Tên hiển thị', { exact: true })).toHaveValue('Tên Polish Mới');
  await expect(page.locator('header').getByRole('button', { name: 'Tên Polish Mới' })).toBeVisible();
  expect(puts.length).toBe(1);
  await page.reload();
  await page.getByRole('button', { name: 'Xem / chỉnh sửa hồ sơ' }).click();
  await expect(page.getByLabel('Tên hiển thị', { exact: true })).toHaveValue('Tên Polish Mới');
});

// POLISH-01: Portal dropdown không bị ancestor cắt; hit-testing + click thật từng mục.
test('POLISH-01 menu Portal hiển thị đầy đủ, hit-test và click thật từng mục trên 6 viewport', async ({ browser }) => {
  const viewports = [
    { width: 375, height: 812 }, { width: 390, height: 844 }, { width: 768, height: 1024 },
    { width: 812, height: 375 }, { width: 1024, height: 768 }, { width: 1440, height: 900 },
  ];
  for (const viewport of viewports) {
    const context = await browser.newContext({ viewport });
    const page = await context.newPage();
    await page.setViewportSize(viewport);
    await login(page, adminEmail, true);
    // Fixture có 3 tài khoản polish-* → kiểm tra hàng đầu, giữa, cuối; sau đó 1 và 2 bản ghi.
    for (const search of ['', 'polish-long', 'polish-admin', 'polish-member']) {
      const url = servers.web + '/admin/users' + (search ? '?search=' + encodeURIComponent(search) : '');
      await page.goto(url, { waitUntil: 'networkidle' });
      const rows = page.locator('tbody tr');
      const count = await rows.count();
      if (!count) continue;
      const targets = [...new Set([0, Math.floor(count / 2), count - 1])];
      for (const index of targets) {
        const row = rows.nth(index);
        const trigger = row.getByRole('button', { name: 'Thao tác' });
        await trigger.click();
        const menu = page.locator('[role="menu"]');
        await expect(menu).toHaveCount(1);
        await expect(menu).toHaveAttribute('style', /position: fixed/);
        await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
        const items = menu.getByRole('menuitem');
        const itemCount = await items.count();
        expect(itemCount, `${viewport.width}x${viewport.height} menu items`).toBeGreaterThanOrEqual(3);
        const menuBox = await menu.boundingBox();
        expect(menuBox.y, 'menu không vượt trên viewport').toBeGreaterThanOrEqual(0);
        expect(menuBox.x, 'menu không vượt trái viewport').toBeGreaterThanOrEqual(0);
        expect(menuBox.x + menuBox.width, 'menu không vượt phải viewport').toBeLessThanOrEqual(viewport.width + 1);
        expect(menuBox.y + menuBox.height, 'menu không vượt dưới viewport').toBeLessThanOrEqual(viewport.height + 1);
        for (let i = 0; i < itemCount; i++) {
          const item = items.nth(i);
          const label = (await item.innerText()).trim();
          await expect(item).toBeVisible();
          const b = await item.boundingBox();
          expect(b, `${viewport.width}x${viewport.height} boundingBox ${label}`).toBeTruthy();
          expect(b, `${label} boundingBox hữu hạn`).toBeTruthy();
          // Hit testing tại 3 điểm bên trong phần tử phải trả đúng menuitem.
          const hit = await page.evaluate(({ index, label }) => {
            const item = document.querySelectorAll('[role="menu"] [role="menuitem"]')[index];
            const r = item.getBoundingClientRect();
            const pts = [[r.left + 4, r.top + r.height / 2], [r.left + r.width / 2, r.top + r.height / 2], [r.right - 4, r.top + r.height / 2]];
            return pts.map(([px, py]) => {
              if (!Number.isFinite(px) || !Number.isFinite(py)) return 'bad-point';
              const el = document.elementFromPoint(px, py);
              return el ? (el.closest('[role="menuitem"]')?.textContent?.trim() === label ? 'ok' : el.tagName + '.' + el.className) : 'null';
            });
          }, { index: i, label });
          expect(hit, `${viewport.width}x${viewport.height} hit-test ${label}`).toEqual(['ok', 'ok', 'ok']);
          // Click thật (không force) → mở dialog tương ứng rồi Hủy; không xóa dữ liệu.
          await item.click();
          if (label === 'Xóa mềm') {
            await expect(page.getByRole('dialog')).toContainText('không đăng nhập lại được');
          } else {
            await expect(page.getByRole('dialog')).toBeVisible();
          }
          await page.getByRole('button', { name: 'Hủy' }).click();
          await expect(page.getByRole('dialog')).toHaveCount(0);
          // Mở lại menu cho item kế tiếp (đợi menu đóng hoàn toàn trước khi click).
          await expect(page.locator('[role="menu"]')).toHaveCount(0);
          await trigger.click();
          await expect(page.locator('[role="menu"]')).toHaveCount(1);
          await expect(items.nth(0)).toBeVisible();
        }
        await page.keyboard.press('Escape');
        await expect(menu).toHaveCount(0);
        await expect(trigger).toBeFocused();
      }
    }
    await context.close();
  }
});

// POLISH-02: badge USER/ADMIN và ngày tạo không bị tách ký tự.
test('POLISH-02 badge và ngày tạo nguyên dòng trên 768/812/900/1024/1440px', async ({ browser }) => {
  for (const width of [768, 812, 900, 1024, 1440]) {
    const context = await browser.newContext({ viewport: { width, height: 900 } });
    const page = await context.newPage();
    await login(page, adminEmail, true);
    await page.goto(servers.web + '/admin/users', { waitUntil: 'networkidle' });
    const metrics = await page.evaluate(() => {
      const cells = [...document.querySelectorAll('.dd-users-table tbody tr .dd-badge, .dd-users-table tbody tr .dd-cell-created')];
      return cells.map(el => {
        const range = document.createRange();
        range.selectNodeContents(el);
        return {
          text: el.textContent.trim(),
          clientH: el.getBoundingClientRect().height,
          lineH: parseFloat(getComputedStyle(el).lineHeight) || parseFloat(getComputedStyle(el).fontSize) * 1.2,
          rects: range.getClientRects().length,
          cellH: el.parentElement.getBoundingClientRect().height,
        };
      });
    });
    expect(metrics.length, `width ${width} có badge/ngày`).toBeGreaterThan(0);
    for (const m of metrics) {
      expect(m.rects, `${width}px "${m.text}" một dòng`).toBe(1);
      expect(m.clientH, `${width}px "${m.text}" chiều cao một dòng`).toBeLessThan(Math.max(m.lineH * 1.6, m.cellH + 1));
    }
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow, `${width}px không tràn ngang`).toBeLessThanOrEqual(1);
    const directCount = await page.locator('tbody tr').first().locator('.dd-row-actions > button, .dd-row-actions > .dd-action-menu > button').count();
    expect(directCount, `${width}px tối đa 3 nút`).toBeLessThanOrEqual(3);
    await context.close();
  }
});
