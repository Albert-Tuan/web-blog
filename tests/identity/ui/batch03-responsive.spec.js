// FE-04, FE-07, FE-09, UI-01..08: regression responsive + mock lỗi.
// Phần mock dùng page.route('**/api/**') và được ghi rõ là route.mock, KHÔNG phải backend thật.
// Mọi luồng backend thật nằm trong batch03-functional.spec.js và các spec gốc.
import { test, expect } from '@playwright/test';
import { mkdir } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { startServers } from './host.js';
import { seedUser } from './helper.js';

const SHOT_DIR = path.join(tmpdir(), 'tv1-repair', 'screenshots');
const VIEWPORTS = [
  { width: 375, height: 812 },
  { width: 390, height: 844 },
  { width: 768, height: 1024 },
  { width: 812, height: 375 },
  { width: 1024, height: 768 },
  { width: 1440, height: 900 },
];
const ROUTES = ['/login', '/register', '/account', '/admin/users', '/admin/admins', '/admin/roles'];
const password = 'Browser test passphrase 2026!';
const adminEmail = 'resp-admin@example.test';

let servers;
test.beforeAll(async () => {
  servers = await startServers();
  await mkdir(SHOT_DIR, { recursive: true });
  seedUser(servers.database, { email: adminEmail, displayName: 'Quản Trị Resp', roleId: 2, password });
  seedUser(servers.database, { email: 'resp-target@example.test', displayName: 'Người Dùng Resp', roleId: 1, password });
});
test.afterAll(async () => { await servers?.stop(); });

async function loginAsMember(page) {
  await page.goto(servers.web + '/login');
  await page.getByLabel('Email', { exact: true }).fill('resp-target@example.test');
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(servers.web + '/account');
}

async function loginAsAdmin(page) {
  await page.goto(servers.web + '/admin/login');
  await page.getByLabel('Email', { exact: true }).fill(adminEmail);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(servers.web + '/admin');
}

test('Responsive 6 viewport x 6 route: nav mobile, toolbar, bảng, overflow, màu nút', async ({ browser }) => {
  for (const viewport of VIEWPORTS) {
    const context = await browser.newContext({ viewport });
    const page = await context.newPage();
    const guestContext = await browser.newContext({ viewport });
    const guestPage = await guestContext.newPage();
    // Đăng nhập Admin một lần cho mỗi viewport để kiểm tra cả route member/admin.
    await loginAsAdmin(page);
    for (const route of ROUTES) {
      const shotPage = (route === '/login' || route === '/register') ? guestPage : page;
      await shotPage.goto(servers.web + route);
      await shotPage.waitForLoadState('networkidle');
      const name = `${viewport.width}x${viewport.height}-${route.replaceAll('/', '_') || 'root'}`;
      await shotPage.screenshot({ path: `${SHOT_DIR}/${name}.png`, fullPage: false });
      const overflow = await shotPage.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
      expect(overflow, `${name} horizontal overflow`).toBeLessThanOrEqual(1);
    }
    // UI-01: nav desktop 1440px chỉ một hàng.
    if (viewport.width === 1024 || viewport.width === 768 || viewport.width === 375) {
      // Guest: /login và /register không bị redirect và không có link admin.
      for (const route of ['/login', '/register']) {
        await guestPage.goto(servers.web + route);
        await guestPage.waitForURL(new RegExp(route + '$'));
        await expect(guestPage.locator('a[href="/admin/users"]')).toHaveCount(0);
      }
      // Member: /account không có link admin.
      const memberContext = await browser.newContext({ viewport });
      const member = await memberContext.newPage();
      await loginAsMember(member);
      await member.goto(servers.web + '/account');
      await expect(member.locator('a[href="/admin/users"]')).toHaveCount(0);
      await memberContext.close();
    }
    await guestContext.close();
    // UI-01: menu chung nằm gọn trong một hàng (mục cá nhân và quản trị đã có menu riêng).
    if (viewport.width === 1440) {
      const adminUrl = page.url();
      await page.goto(servers.web + '/');
      await expect(page.locator('.navbar .nav-list')).toBeVisible();
      const rows = await page.evaluate(() => {
        const links = [...document.querySelectorAll('.navbar .nav-list > li > a')].filter(a => a.getBoundingClientRect().height > 0);
        return new Set(links.map(a => Math.round(a.getBoundingClientRect().top))).size;
      });
      expect(rows, 'UI-01 desktop nav một hàng').toBe(1);
      await page.goto(adminUrl);
    }
    // FE-04 + UI-02/03: trên <=768px menu mở được, search cao hợp lý, filter thu gọn.
    if (viewport.width <= 768) {
      await page.goto(servers.web + '/admin/users');
      const toggle = page.getByRole('button', { name: 'Mở menu điều hướng' });
      await expect(toggle).toBeVisible();
      await expect(toggle).toHaveAttribute('aria-expanded', 'false');
      const navId = await toggle.getAttribute('aria-controls');
      await toggle.click();
      const closeToggle = page.getByRole('button', { name: 'Đóng menu điều hướng' });
      await expect(closeToggle).toHaveAttribute('aria-expanded', 'true');
      await expect(page.locator(`#${navId}`)).toBeVisible();
      await page.screenshot({ path: `${SHOT_DIR}/${viewport.width}x${viewport.height}-mobile-menu.png` });
      await page.keyboard.press('Escape');
      await expect(toggle).toHaveAttribute('aria-expanded', 'false');

      const searchHeight = await page.locator('.dd-field-search input').evaluate(el => el.getBoundingClientRect().height);
      expect(searchHeight, 'UI-02 chiều cao search mobile').toBeLessThan(70);
      await expect(page.locator('#dd-toolbar-filters')).toBeHidden();
      await page.getByRole('button', { name: 'Bộ lọc' }).click();
      await expect(page.locator('#dd-toolbar-filters')).toBeVisible();
      await expect(page.getByRole('button', { name: 'Ẩn bộ lọc' })).toBeVisible();
      await page.screenshot({ path: `${SHOT_DIR}/${viewport.width}x${viewport.height}-admin-filters.png` });
      // Chọn route tự đóng mobile menu (dùng route từ manifest hiện tại).
      await toggle.click();
      await page.locator(`#${navId}`).getByRole('link', { name: 'Người dùng' }).click();
      await page.waitForURL(/\/admin\/users$/);
      await expect(page.getByRole('button', { name: 'Mở menu điều hướng' })).toHaveAttribute('aria-expanded', 'false');
    }
    // UI-R2/UI-04: nút nguy hiểm chỉ ở trong menu; đo màu sau khi mở menu.
    // Đồng thời khẳng định tối đa 3 thao tác trực tiếp mỗi hàng (trên /admin/users);
    // /admin/roles chỉ có một liên kết "Xem thành viên".
    const firstRow = page.locator('tbody tr').first();
    const directCount = await firstRow.locator('.dd-row-actions > button, .dd-row-actions > .dd-action-menu > button').count();
    if (directCount > 0) {
      expect(directCount, 'UI-R2 tối đa 3 thao tác trực tiếp').toBeLessThanOrEqual(3);
      const safeColor = await firstRow.locator('.dd-row-actions > button').first().evaluate(el => getComputedStyle(el).backgroundColor);
      const mt = firstRow.getByRole('button', { name: 'Thao tác' });
      await mt.click();
      const menu = page.locator('[role="menu"]');
      await menu.waitFor({ state: 'visible' });
      const dangerColor = await menu.locator('[role="menuitem"].dd-btn-danger').evaluate(el => getComputedStyle(el).backgroundColor);
      expect(dangerColor, 'UI-04 màu destructive khác secondary').not.toBe(safeColor);
      const menuItems = await menu.locator('[role="menuitem"]').count();
      expect(menuItems, 'UI-R2 menu chứa thao tác phụ').toBeGreaterThanOrEqual(3);
      await page.keyboard.press('Escape');
    }
    await context.close();
  }
});

// FE-07 (route.mock): 503 lần đầu → lỗi + Thử lại → 200 hiển thị dữ liệu, không loading vô hạn.
test('FE-07 (route.mock) 503 lần đầu hiện lỗi, Thử lại thành công', async ({ page }) => {
  let calls = 0;
  await page.route('**/api/admin/users?**', async route => {
    calls += 1;
    if (calls === 1) await route.fulfill({ status: 503, contentType: 'application/json', body: JSON.stringify({ message: 'Tạm thời không thể tải danh sách.' }) });
    else await route.continue();
  });
  await loginAsAdmin(page);
  await page.goto(servers.web + '/admin/users');
  const alert = page.getByRole('alert');
  await expect(alert).toBeVisible();
  await expect(alert).toContainText('Thử lại');
  await expect(page.getByText('Đang tải dữ liệu…')).toHaveCount(0);
  await alert.getByRole('button', { name: 'Thử lại' }).click();
  await expect(page.locator('tbody tr').first()).toBeVisible();
  expect(calls).toBeGreaterThanOrEqual(2);
});

// FE-09 (route.mock): openFor gọi chi tiết 404/503 → báo lỗi tại trang + Thử lại.
test('FE-09 (route.mock) lỗi 404/503 khi mở chi tiết báo tại trang và thử lại được', async ({ page }) => {
  let detailCalls = 0;
  await page.route('**/api/admin/users/*', async route => {
    if (route.request().method() !== 'GET') return route.continue();
    detailCalls += 1;
    if (detailCalls === 1) await route.fulfill({ status: 404, contentType: 'application/json', body: JSON.stringify({ message: 'Không tìm thấy người dùng.' }) });
    else if (detailCalls === 2) await route.fulfill({ status: 503, contentType: 'application/json', body: JSON.stringify({ message: 'Dịch vụ tạm thời không khả dụng.' }) });
    else await route.continue();
  });
  await loginAsAdmin(page);
  await page.goto(servers.web + '/admin/users');
  await page.locator('tbody tr').first().getByRole('button', { name: 'Chi tiết' }).click();
  await expect(page.getByRole('alert')).toContainText('Không tìm thấy');
  await expect(page.getByRole('dialog')).toHaveCount(0);
  await page.getByRole('alert').getByRole('button', { name: 'Thử lại' }).click();
  await expect(page.getByRole('alert')).toContainText('Dịch vụ tạm thời');
  await page.getByRole('alert').getByRole('button', { name: 'Thử lại' }).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await expect(page.getByRole('dialog').getByRole('button', { name: 'Đóng' })).toBeVisible();
});

// UI-05 + UI-06: dialog 812x375 cuộn được, tiếp cận nút, focus/Escape/focus trap/restore.
test('UI-05/06 dialog trên 812x375 cuộn được, tiếp cận nút và đúng accessibility', async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 812, height: 375 } });
  const page = await context.newPage();
  await loginAsAdmin(page);
  await page.goto(servers.web + '/admin/admins');
  const opener = page.locator('tbody tr').first().getByRole('button', { name: 'Chi tiết' });
  await opener.click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toBeVisible();
  await expect(dialog).toHaveAttribute('aria-modal', 'true');
  await expect(dialog).toHaveAttribute('aria-labelledby');
  await expect(dialog.getByRole('heading')).toBeVisible();
  const save = dialog.getByRole('button', { name: 'Đóng' });
  const box = await save.boundingBox();
  expect(box.y + box.height, 'UI-05 nút Đóng nằm trong viewport 375').toBeLessThanOrEqual(375);
  const body = dialog.locator('.dd-dialog-body');
  const scrollable = await body.evaluate(el => el.scrollHeight > el.clientHeight);
  if (scrollable) {
    await body.evaluate(el => { el.scrollTop = el.scrollHeight; });
    expect(await save.isVisible()).toBe(true);
  }
  // UI-06: focus ban đầu nằm trong dialog, Tab giữ trong dialog, Escape đóng và trả focus.
  await expect(dialog).toContainText('Chi tiết');
  const focusInside = await page.evaluate(() => document.querySelector('[role="dialog"]').contains(document.activeElement));
  expect(focusInside, 'initial focus nằm trong dialog').toBe(true);
  await page.keyboard.press('Tab');
  expect(await page.evaluate(() => document.querySelector('[role="dialog"]').contains(document.activeElement))).toBe(true);
  await page.screenshot({ path: `${SHOT_DIR}/812x375-dialog.png` });
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
  await expect(opener).toBeFocused();
  await context.close();
});

// UI-08 + debounce 300ms: khoảng cách label-input và request thực tế khi gõ tìm kiếm.
test('UI-08 khoảng cách form và debounce search 300ms bằng request thực tế', async ({ page }) => {
  await loginAsAdmin(page);
  await page.goto(servers.web + '/admin/users');
  const gap = await page.locator('.dd-field-search').evaluate(el => {
    const label = el.querySelector('span').getBoundingClientRect();
    const input = el.querySelector('input').getBoundingClientRect();
    return input.top - label.bottom;
  });
  expect(gap).toBeGreaterThanOrEqual(4);
  expect(gap).toBeLessThanOrEqual(16);

  const searchRequests = [];
  page.on('request', req => {
    if (req.url().includes('/api/admin/users') && new URL(req.url()).searchParams.has('search'))
      searchRequests.push({ at: Date.now(), url: req.url() });
  });
  const input = page.locator('.dd-field-search input');
  await input.fill('resp');
  await input.fill('resp-admin');
  await expect.poll(() => searchRequests.length).toBe(1);
  expect(searchRequests[0].url).toContain('search=resp-admin');
});
