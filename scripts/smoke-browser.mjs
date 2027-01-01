// Real-browser auth/CRUD integration test with disposable DB and two browser users.
import { chromium, expect } from '@playwright/test';
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { mkdtemp, rm, writeFile, readdir, readFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { createServer } from 'node:net';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const project = path.join(root, 'backend/WebBlog.Api');
const temporary = await mkdtemp(path.join(tmpdir(), 'web-blog-browser-'));
const outbox = path.join(temporary, 'mail');
const environment = { ...process.env, ConnectionStrings__BlogDatabase: `Data Source=${path.join(temporary, 'test.db')};Pooling=False`, IdentityMail__PublicOrigin: 'http://localhost:5173', TestingMail__OutboxDir: outbox };
let servers = [], browser, logs = '';

async function freePort() {
  const server = createServer();
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const port = server.address().port;
  await new Promise(resolve => server.close(resolve));
  return port;
}
function dotnet(...args) {
  const result = spawnSync('dotnet', args, { cwd: root, env: environment, encoding: 'utf8' });
  if (result.status !== 0) throw new Error(result.error?.message || result.stdout + result.stderr);
}
function serve(command, args, cwd, env) {
  const process = spawn(command, args, { cwd, env, stdio: ['ignore', 'pipe', 'pipe'] });
  process.stdout.on('data', text => { logs += text; });
  process.stderr.on('data', text => { logs += text; });
  servers.push(process);
}
async function ready(url) {
  for (let i = 0; i < 100; i++) {
    try { if ((await fetch(url)).ok) return; } catch { /* Starting up. */ }
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  throw new Error(`Server not ready: ${url}\n${logs}`);
}
async function stop(process) {
  if (process.exitCode !== null) return;
  await new Promise(resolve => {
    const timer = setTimeout(() => { process.kill('SIGKILL'); }, 5000);
    process.once('exit', () => { clearTimeout(timer); resolve(); });
    process.kill('SIGTERM');
  });
}

try {
  dotnet('tool', 'restore');
  dotnet('build', project);
  // Independent test schema (EnsureCreated trong Testing-only host fixture), KHÔNG phải official migration.
  dotnet(path.join(project, 'bin/Debug/net10.0/WebBlog.Api.dll'), '--task', 'ensure-created', '--environment', 'Testing');
  async function tokenFor(email) {
    for (let i = 0; i < 60; i++) {
      try {
        const files = await readdir(outbox);
        for (const file of files) {
          if (!file.startsWith('verification-')) continue;
          const entry = JSON.parse(await readFile(path.join(outbox, file), 'utf8'));
          if (entry.email?.toLowerCase() === email.toLowerCase() && typeof entry.url === 'string' && entry.url.includes('/verify-email#token='))
            return entry.url.split('#token=')[1];
        }
      } catch { /* Thư chưa ghi xong. */ }
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    throw new Error(`Không tìm thấy thư xác minh cho ${email}`);
  }
  async function verifyEmail(page, email) {
    const token = await tokenFor(email);
    await page.goto(web + `/verify-email#token=${token}`);
    await page.getByRole('button', { name: 'Xác nhận email' }).click();
    await page.getByText('Email đã được xác minh.').waitFor();
  }
  const apiPort = await freePort(), webPort = await freePort();
  const web = `http://127.0.0.1:${webPort}`, api = `http://127.0.0.1:${apiPort}`;
  serve('dotnet', [path.join(project, 'bin/Debug/net10.0/WebBlog.Api.dll')], project, {
    ...environment, ASPNETCORE_ENVIRONMENT: 'Testing', ASPNETCORE_URLS: api,
    Cors__AllowedOrigins__0: web, Auth__RequestsPerMinute: '200', Logging__LogLevel__Default: 'Warning',
  });
  serve(process.execPath, [path.join(root, 'node_modules/vite/bin/vite.js'), '--host', '127.0.0.1', '--port', `${webPort}`, '--strictPort'], root, {
    ...process.env, VITE_API_BASE_URL: `${api}/api`,
  });
  await ready(api + '/api/posts');
  await ready(web);
  browser = await chromium.launch({ headless: true, ...(process.env.BROWSER_EXECUTABLE ? { executablePath: process.env.BROWSER_EXECUTABLE } : {}) });
  const alice = await browser.newContext({ viewport: { width: 1280, height: 900 } });
  const page = await alice.newPage();
  const exceptions = [], methods = new Set();
  page.on('pageerror', error => exceptions.push(error.message));
  page.on('request', request => { if (request.url().startsWith(api + '/api/posts')) methods.add(request.method()); });
  const password = 'Browser test passphrase 2026!';

  await page.goto(web + '/blog/new');
  await page.waitForURL(web + '/login');
  await page.locator('.auth-card').getByRole('link', { name: 'Đăng ký', exact: true }).click();
  // Chờ form đăng ký thật sự sẵn sàng (URL, heading, ô xác nhận, email editable) trước khi nhập.
  // Trước đây điền ngay sau click nên đôi khi rơi vào form đăng nhập đang chuyển.
  await page.waitForURL(web + '/register');
  await page.getByRole('heading', { name: 'Tạo tài khoản' }).waitFor();
  await page.getByLabel('Nhập lại mật khẩu').waitFor();
  const email = page.getByLabel('Email', { exact: true });
  await email.waitFor();
  await expect.poll(() => email.isEditable()).toBe(true);
  await email.fill('alice@example.com');
  await page.getByLabel('Tên hiển thị').fill('Alice');
  await page.getByLabel('Mật khẩu', { exact: true }).fill('short');
  assert.equal(await page.getByLabel('Mật khẩu', { exact: true }).evaluate(input => input.checkValidity()), false);
  // Email vẫn còn nguyên sau khi form đổi trạng thái.
  assert.equal(await email.inputValue(), 'alice@example.com');
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByLabel('Nhập lại mật khẩu').fill('does not match');
  await page.getByRole('button', { name: 'Đăng ký', exact: true }).click();
  await page.getByText('Mật khẩu nhập lại không khớp.', { exact: true }).waitFor();
  await page.getByLabel('Nhập lại mật khẩu').fill(password);
  await page.getByRole('button', { name: 'Đăng ký', exact: true }).click();
  await page.getByText('Kiểm tra hộp thư', { exact: false }).waitFor();
  await verifyEmail(page, 'alice@example.com');
  await page.goto(web + '/login');
  await page.getByLabel('Email', { exact: true }).fill('alice@example.com');
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(web + '/account');
  await page.goto(web + '/blog/new');
  // Hợp đồng B1–B4 (TV2): editor có sẵn Danh mục/Thẻ/HTML thuần, lưu bản nháp rồi đổi sang Published.
  await page.getByLabel(/Tiêu đề/i).fill('Bài viết của Alice');
  await page.getByLabel(/Tóm tắt/i).fill('Context + Axios + cookie');
  await page.getByLabel(/Thẻ/i).fill('BrowserTest, React');
  await page.locator('textarea#content').fill('<h2>Nội dung an toàn</h2><img src="x" onerror="window.xssExecuted=true"><script>window.xssExecuted=true</script>');
  await page.getByRole('button', { name: /Lưu bản nháp/i }).click();
  await page.waitForURL(/\/account\/posts/);
  await page.getByRole('row', { name: /Bài viết của Alice/i }).getByRole('link', { name: 'Sửa' }).click();
  await page.waitForURL(/\/blog\/\d+\/edit/);
  await page.getByLabel('Trạng thái bài viết').selectOption('Published');
  await page.getByRole('button', { name: 'Lưu thay đổi' }).click();
  await page.waitForURL(/\/blog\/\d+$/);
  const article = page.url();
  await page.getByRole('heading', { name: 'Nội dung an toàn' }).waitFor();
  assert.equal(await page.evaluate(() => window.xssExecuted), undefined);
  assert.equal(await page.locator('.post-content script, .post-content [onerror]').count(), 0);
  const cached = await page.evaluate(() => JSON.parse(localStorage.getItem('webblog.user')));
  assert.ok(['createdAt', 'displayName', 'email', 'emailConfirmed', 'hasPassword', 'id', 'role'].every(k => k in cached));
  assert.equal(cached.email, 'alice@example.com');
  assert.ok((await alice.cookies()).find(cookie => cookie.name === 'WebBlog.Auth')?.httpOnly);
  assert.ok(!(await page.evaluate(() => document.cookie)).includes('WebBlog.Auth'));
  await page.reload();
  await page.getByRole('link', { name: 'Sửa bài viết', exact: true }).waitFor();
  await page.getByRole('link', { name: 'Sửa bài viết', exact: true }).click();
  await page.getByLabel('Tiêu đề').fill('Alice đã sửa');
  await page.getByRole('button', { name: 'Lưu thay đổi' }).click();
  await page.waitForURL(article);
  await page.getByRole('heading', { name: 'Alice đã sửa' }).waitFor();
  await page.goto(web + '/tags');
  await page.getByRole('link', { name: 'BrowserTest (1)', exact: true }).click();
  await page.locator('.post-card').first().waitFor();
  assert.equal(await page.locator('.post-card').count(), 1);

  const bob = await browser.newContext();
  const other = await bob.newPage();
  await other.goto(web + '/register');
  await other.getByLabel('Email', { exact: true }).fill('ALICE@EXAMPLE.COM');
  await other.getByLabel('Tên hiển thị').fill('Bob');
  await other.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await other.getByLabel('Nhập lại mật khẩu').fill(password);
  await other.getByRole('button', { name: 'Đăng ký', exact: true }).click();
  await other.getByText('Email đã được đăng ký.', { exact: true }).waitFor();
  await other.getByLabel('Email', { exact: true }).fill('bob@example.com');
  await other.getByRole('button', { name: 'Đăng ký', exact: true }).click();
  await other.getByText('Kiểm tra hộp thư', { exact: false }).waitFor();
  await verifyEmail(other, 'bob@example.com');
  await other.goto(web + '/login');
  await other.getByLabel('Email', { exact: true }).fill('bob@example.com');
  await other.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await other.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await other.waitForURL(web + '/account');
  await other.goto(article);
  await other.getByRole('heading', { name: 'Alice đã sửa' }).waitFor();
  assert.equal(await other.getByRole('link', { name: 'Sửa bài viết', exact: true }).count(), 0);
  await other.goto(article + '/edit');
  await other.getByRole('alert').waitFor();
  // Hợp đồng B3 (TV2): bài Published của người khác trả 404/403 ngắn gọn, không mở form sửa.
  assert.match(await other.getByRole('alert').innerText(), /chỉ được sửa bài viết do mình tạo|Không tìm thấy|Not Found|Forbidden|không có quyền/i);
  assert.equal(await other.locator('form').count(), 0);

  // Cross-tab logout invalidates Context in another tab, not just the visible account page.
  const secondTab = await alice.newPage();
  await secondTab.goto(web + '/account');
  await secondTab.getByRole('heading', { name: 'Tài khoản của bạn' }).waitFor();
  await page.goto(web + '/account');
  // Header cũng có nút Đăng xuất; chỉ chọn nút trong nội dung trang tài khoản.
  await page.getByRole('main').getByRole('button', { name: 'Đăng xuất', exact: true }).click();
  await page.waitForURL(web + '/login');
  await secondTab.waitForURL(web + '/login');
  assert.equal(await page.evaluate(() => localStorage.getItem('webblog.user')), null);
  await page.getByLabel('Email', { exact: true }).fill('ALICE@example.com');
  await page.getByLabel('Mật khẩu', { exact: true }).fill('wrong password');
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.getByText('Email hoặc mật khẩu không đúng.', { exact: true }).waitFor();
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click();
  await page.waitForURL(web + '/account');
  await page.getByRole('heading', { name: 'Tài khoản của bạn' }).waitFor();
  await page.evaluate(() => localStorage.setItem('webblog.user', '{broken-json'));
  await page.reload();
  await page.getByRole('heading', { name: 'Tài khoản của bạn' }).waitFor();
  assert.equal(await page.evaluate(() => JSON.parse(localStorage.getItem('webblog.user')).email), 'alice@example.com');
  await secondTab.close();

  // Failure to reach /me must not grant access from cached user data.
  await page.route('**/api/auth/me', route => route.abort());
  await page.reload();
  await page.getByRole('alert').waitFor();
  assert.match(await page.getByRole('alert').innerText(), /Không kết nối được API/);
  assert.equal(await page.getByRole('heading', { name: 'Tài khoản của bạn' }).count(), 0);
  await page.unroute('**/api/auth/me');
  await page.getByRole('button', { name: 'Thử lại' }).click();
  await page.getByRole('heading', { name: 'Tài khoản của bạn' }).waitFor();
  await page.goto(article);
  // Hợp đồng B3 (TV2): ConfirmDialog trong trang thay cho window.confirm.
  await page.getByRole('button', { name: 'Xóa bài viết', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await dialog.waitFor();
  await dialog.getByRole('button', { name: 'Hủy' }).click();
  assert.equal(page.url(), article);
  await page.getByRole('button', { name: 'Xóa bài viết', exact: true }).click();
  await dialog.getByRole('button', { name: 'Xác nhận' }).click();
  await page.waitForURL(web + '/blog');
  await page.goto(article);
  await page.getByRole('alert').waitFor();
  // apiError dùng chung đọc ProblemDetails: 404 có thể là title "Not Found" hoặc câu tiếng Việt.
  assert.match(await page.getByRole('alert').innerText(), /Không tìm thấy|Not Found/);
  assert.equal(await page.getByRole('heading', { name: 'Alice đã sửa' }).count(), 0);
  // A forged user cache after cookie removal cannot enter protected routes.
  await alice.clearCookies();
  await page.evaluate(() => localStorage.setItem('webblog.user', JSON.stringify({ id: 1, email: 'forged@example.com', createdAt: '2026-01-01' })));
  await page.goto(web + '/account');
  await page.waitForURL(web + '/login');
  assert.equal(await page.evaluate(() => localStorage.getItem('webblog.user')), null);
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(web + '/register');
  await page.getByRole('heading', { name: 'Tạo tài khoản' }).waitFor();
  assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
  if (process.env.BROWSER_SCREENSHOT) await page.screenshot({ path: process.env.BROWSER_SCREENSHOT, fullPage: true });
  assert.deepEqual(exceptions, []);
  for (const method of ['GET', 'POST', 'PUT', 'DELETE']) assert.ok(methods.has(method), method);
  console.log('PASS: browser register/login/logout, validation, localStorage/reload/corrupt/forged cache, cross-tab sync, outage/retry, ownership, Axios CRUD, HTML sanitization and mobile layout.');
} catch (error) {
  await writeFile(path.join(temporary, 'servers.log'), logs);
  console.error(error);
  console.error(`Server logs: ${path.join(temporary, 'servers.log')}`);
  process.exitCode = 1;
} finally {
  if (browser) await browser.close();
  await Promise.all(servers.map(stop));
  if (!process.exitCode) await rm(temporary, { recursive: true, force: true });
}
