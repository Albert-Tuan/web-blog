import { test, expect } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import path from 'node:path';
import { startServers, root } from './host.js';
import { seedSql, seedStandardUsers } from './helper.js';

let servers;
const PASSWORD = 'Blog browser test 2026!';
const SCREENSHOT_DIR = path.join(root, 'docs/blog/screenshots');

const MINIMAL_PNG = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==',
  'base64',
);

test.beforeAll(async () => {
  mkdirSync(SCREENSHOT_DIR, { recursive: true });
  servers = await startServers();
  seedStandardUsers(servers.database, PASSWORD, servers.useWsl);

  // Seed thêm danh mục #2 và 15 bài công khai (8 + 15 = 23 bài cho B01), gồm bài có từ "đệ quy".
  const stmts = [
    `INSERT INTO Categories (Id, Name, NormalizedName, Description, CreatedAt, Version)
     VALUES (2, 'Thuật toán', 'THUẬT TOÁN', 'Cấu trúc dữ liệu', '2026-12-21 00:00:00.0000000', 1);`,
    `INSERT INTO Tags (Id, Name, NormalizedName) VALUES (100, 'Giải thuật', 'GIẢI THUẬT');`,
  ];
  for (let i = 1; i <= 15; i++) {
    const id = 100 + i;
    const isRec = i === 7;
    const title = `Bài nhật ký ${String(i).padStart(2, '0')}`;
    const excerpt = `Tóm tắt bài ${i}`;
    const content = isRec ? '<p>Kỹ thuật đệ quy quay lui</p>' : `<p>Nội dung số ${i}</p>`;
    const pub = `2026-12-${String(10 + Math.floor(i / 2)).padStart(2, '0')} 12:00:00.0000000`;
    const sTitle = title.toUpperCase();
    const sExcerpt = excerpt.toUpperCase();
    const sContent = isRec ? 'KỸ THUẬT ĐỆ QUY QUAY LUI' : `NỘI DUNG SỐ ${i}`;
    const author = i === 15 ? 'an@example.test' : 'An';
    stmts.push(
      `INSERT INTO Posts (Id, AuthorId, Author, Title, Excerpt, Content, CategoryId, Status, IsPremium, PublishedAt, UpdatedAt, Version, SearchTitle, SearchExcerpt, SearchContent)
       VALUES (${id}, 101, '${author}', '${title}', '${excerpt}', '${content}', ${isRec ? 2 : 1}, 'Published', 0, '${pub}', '${pub}', 1, '${sTitle}', '${sExcerpt}', '${sContent}');`,
    );
    if (isRec) {
      stmts.push(`INSERT INTO PostTags (PostId, TagId, Position) VALUES (${id}, 100, 1);`);
    }
  }
  seedSql(servers.database, stmts, servers.useWsl);
});

test.afterAll(async () => {
  await servers?.stop();
});

async function login(page, email, isAdmin = false) {
  await page.goto(servers.web + (isAdmin ? '/admin/login' : '/login'));
  await page.getByLabel('Email', { exact: true }).fill(email);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(PASSWORD);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(servers.web + (isAdmin ? '/admin' : '/account'));
}

test('B01 & B02: Phân trang 10/10/3, tìm kiếm ĐỆ QUY, lọc danh mục/tag và nút Back', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto(servers.web + '/');
  await expect(page.getByRole('heading', { level: 1, name: /Hành trình học code/ })).toBeVisible();

  await page.goto(servers.web + '/blog');
  await expect(page.getByText('23 bài viết phù hợp')).toBeVisible();
  await expect(page.locator('.post-card')).toHaveCount(10);
  await expect(page.locator('.post-card').first()).toContainText('An');
  await expect(page.locator('body')).not.toContainText('an@example.test');
  await page.screenshot({ path: path.join(SCREENSHOT_DIR, 'blog-1440.png'), animations: 'disabled' });

  await page.getByRole('button', { name: 'Sau →' }).click();
  await expect(page).toHaveURL(/page=2/);
  await expect(page.locator('.post-card')).toHaveCount(10);

  await page.getByRole('button', { name: 'Sau →' }).click();
  await expect(page).toHaveURL(/page=3/);
  await expect(page.locator('.post-card')).toHaveCount(3);

  await page.getByRole('button', { name: 'Đặt lại' }).click();
  await page.getByRole('searchbox', { name: 'Tìm kiếm' }).fill('ĐỆ QUY');
  await expect(page).toHaveURL(/search=/);
  await expect(page.locator('.post-card')).toHaveCount(1);
  await expect(page.getByText('Bài nhật ký 07')).toBeVisible();

  await page.getByLabel('Danh mục').selectOption('2');
  await expect(page).toHaveURL(/categoryId=2/);
  await page.goBack();
  await expect(page).not.toHaveURL(/categoryId=2/);

  await page.goto(servers.web + '/categories');
  await page.getByRole('link', { name: /Thuật toán/i }).click();
  await expect(page).toHaveURL(/\/blog\?categoryId=2/);

  await page.goto(servers.web + '/tags');
  await page.getByRole('link', { name: /Giải thuật/i }).click();
  await expect(page).toHaveURL(/\/blog\?tag=/);

  await page.goto(servers.web + '/blog/115');
  await expect(page.locator('.post-detail')).toContainText('An');
  await expect(page.locator('body')).not.toContainText('an@example.test');
});

test('B03, B05, B07, B09: Tạo nháp có ảnh/code/bảng, xuất bản, reload, bình luận và responsive 375/1440px', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await login(page, 'an@example.test');
  await page.goto(servers.web + '/blog/new');

  await page.getByLabel(/Tiêu đề/i).fill('Bài viết có code và ảnh');
  await page.getByLabel(/Tóm tắt/i).fill('Kiểm thử B07 trên trình duyệt');
  await page.getByLabel(/Thẻ/i).fill('React, C#');

  // Upload ảnh PNG thật qua nút tải ảnh trực tiếp (hoạt động cả khi TinyMCE Cloud offline).
  const uploadInput = page.getByLabel('Tải ảnh lên bài viết');
  await uploadInput.setInputFiles({ name: 'demo.png', mimeType: 'image/png', buffer: MINIMAL_PNG });

  const contentArea = page.locator('textarea#content');
  await expect(contentArea).toBeVisible({ timeout: 10_000 });
  await expect(contentArea).toHaveValue(/\/api\/media\/images\//, { timeout: 10_000 });
  const currentHtml = await contentArea.inputValue();
  await contentArea.fill(
    `${currentHtml}\n<pre class="language-csharp"><code class="language-csharp">if (a &lt; b) Console.WriteLine(a);</code></pre>\n<table><thead><tr><th>Cột</th></tr></thead><tbody><tr><td>OK</td></tr></tbody></table>`,
  );
  await page.screenshot({ path: path.join(SCREENSHOT_DIR, 'editor-1440.png') });

  // Lưu Draft trước rồi mở lại ở /account/posts.
  await page.getByRole('button', { name: /Lưu bản nháp/i }).click();
  await page.waitForURL(/\/account\/posts/);
  await expect(page.getByText('Bài viết có code và ảnh')).toBeVisible();

  await page.getByRole('row', { name: /Bài viết có code và ảnh/i }).getByRole('link', { name: 'Sửa' }).click();
  await page.waitForURL(/\/blog\/\d+\/edit/);
  await page.getByLabel('Trạng thái bài viết').selectOption('Published');
  await page.getByRole('button', { name: 'Lưu thay đổi' }).click();
  await page.waitForURL(/\/blog\/\d+$/);

  await page.reload();
  await expect(page.getByRole('heading', { name: 'Bài viết có code và ảnh' })).toBeVisible();
  await expect(page.locator('.post-content table')).toBeVisible();
  await expect(page.locator('.post-content img')).toBeVisible();

  // Bình luận dưới bài và xóa với ConfirmDialog.
  await page.getByLabel(/Viết bình luận/i).fill('Bình luận thử nghiệm từ Playwright');
  await page.getByRole('button', { name: 'Gửi bình luận' }).click();
  await expect(page.getByText('Bình luận thử nghiệm từ Playwright')).toBeVisible();

  await page.getByRole('button', { name: 'Xóa', exact: true }).first().click();
  await page.getByRole('dialog').getByRole('button', { name: 'Xác nhận' }).click();
  await expect(page.getByText('Bình luận thử nghiệm từ Playwright')).toHaveCount(0);

  // Kiểm tra responsive 375px và 1440px không tràn ngang sau khi dữ liệu đã tải xong.
  for (const width of [375, 1440]) {
    await page.setViewportSize({ width, height: 900 });
    for (const url of ['/', '/blog', '/categories', '/tags', '/account/posts']) {
      await page.goto(servers.web + url, { waitUntil: 'networkidle' });
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
      expect(overflow).toBeLessThanOrEqual(2);
    }
  }
  await page.setViewportSize({ width: 375, height: 900 });
  await page.goto(servers.web + '/blog', { waitUntil: 'networkidle' });
  await expect(page.locator('.post-card').first()).toBeVisible();
  await page.screenshot({ path: path.join(SCREENSHOT_DIR, 'blog-375.png'), animations: 'disabled' });
});

test('B03, B04, B06, B09: Admin quản trị bài, danh mục, bình luận, refresh trực tiếp và 375px', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await login(page, 'chi@example.test', true);

  await page.goto(servers.web + '/admin/categories');
  await page.getByRole('button', { name: /Thêm danh mục/i }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel(/Tên danh mục/i).fill('Z-Danh mục tạm');
  await dialog.getByRole('button', { name: 'Lưu danh mục' }).click();
  await expect(page.getByRole('cell', { name: 'Z-Danh mục tạm' })).toBeVisible();

  // B06: Xóa danh mục đang có bài (Thuật toán) bị từ chối với 409 category_in_use.
  await page.getByRole('row', { name: /Thuật toán/i }).getByRole('button', { name: 'Xóa' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Xác nhận' }).click();
  await expect(page.getByRole('alert')).toContainText(/đang có bài viết/i);

  // B06: Xóa dòng cuối ở trang 2 (pageSize=2, Z-Danh mục tạm) tự quay về trang hợp lệ (trang 1).
  await page.goto(servers.web + '/admin/categories?page=2&pageSize=2&sortBy=name&sortOrder=asc');
  await expect(page.locator('tbody tr')).toHaveCount(1);
  await page.locator('tbody tr').first().getByRole('button', { name: 'Xóa' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Xác nhận' }).click();
  await expect(page.locator('tbody tr')).toHaveCount(2);

  await page.goto(servers.web + '/admin/posts');
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Quản lý bài viết' })).toBeVisible();

  // Đặt bài đầu tiên thành Premium → reload kiểm tra trạng thái.
  const firstRow = page.locator('tbody tr').first();
  await firstRow.getByRole('button', { name: 'Đặt Premium' }).click();
  await expect(page.getByText(/Đã cập nhật trạng thái Premium/)).toBeVisible();
  await expect(firstRow.getByRole('button', { name: 'Gỡ Premium' })).toBeVisible();

  await page.goto(servers.web + '/admin/comments');
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Quản lý bình luận' })).toBeVisible();

  // Responsive admin 375px + chụp ảnh minh chứng.
  await page.setViewportSize({ width: 375, height: 900 });
  await page.goto(servers.web + '/admin/posts', { waitUntil: 'networkidle' });
  await expect(page.getByRole('heading', { name: 'Quản lý bài viết' })).toBeVisible();
  await expect(page.locator('tbody tr').first()).toBeVisible();
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow).toBeLessThanOrEqual(2);
  await page.screenshot({ path: path.join(SCREENSHOT_DIR, 'admin-posts-375.png'), animations: 'disabled' });
});
