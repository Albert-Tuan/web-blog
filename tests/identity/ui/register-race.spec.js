// A = diagnostic ghi nhận trạng thái DOM, không yêu cầu race phải xuất hiện để PASS.
// B = regression test ổn định cho luồng đăng ký, chỉ chờ điều kiện thật (URL/heading/input).
// Không dùng sleep cố định, không ghi mật khẩu/token/cookie.
import { test, expect } from '@playwright/test';
import { startServers } from './host.js';

let servers;
test.beforeAll(async () => { servers = await startServers(); });
test.afterAll(async () => { await servers?.stop(); });

async function openRegisterViaLogin(page) {
  await page.goto(servers.web + '/blog/new');
  await page.waitForURL(servers.web + '/login');
  await page.locator('.auth-card').getByRole('link', { name: 'Đăng ký', exact: true }).click();
}

// Chỉ đọc thuộc tính DOM, không đọc giá trị mật khẩu.
function emailState() {
  const input = document.querySelector('input[name=email]');
  if (!input) return { exists: false };
  return {
    exists: true,
    isConnected: input.isConnected,
    willValidate: input.willValidate,
    valueMissing: input.validity.valueMissing,
    valueEmpty: input.value === '',
    matchesDisabled: input.matches(':disabled'),
    fieldsetDisabled: input.closest('fieldset')?.disabled ?? null,
    checkValidity: input.checkValidity(),
    heading: document.querySelector('.auth-card h1')?.textContent,
    hasConfirmation: Boolean(document.querySelector('input[name=confirmation]')),
    url: location.pathname,
  };
}

test('Diagnostic A: quan sát trạng thái DOM ngay sau click (không assert race)', async ({ page }) => {
  await openRegisterViaLogin(page);
  const observations = [];
  observations.push({ step: 'after click', ...(await page.evaluate(emailState)) });

  await page.getByLabel('Email', { exact: true }).fill('alice@example.com');
  observations.push({ step: 'after fill email', ...(await page.evaluate(emailState)) });

  await page.getByLabel('Mật khẩu', { exact: true }).fill('Browser test passphrase 2026!');
  await page.getByLabel('Nhập lại mật khẩu').fill('does not match');
  observations.push({ step: 'before submit', ...(await page.evaluate(emailState)) });

  await page.getByRole('button', { name: 'Đăng ký', exact: true }).click();
  // Chờ bằng trạng thái thật: hoặc thông báo mismatch, hoặc form đã submit xong.
  await page.waitForFunction(() => {
    const paragraphs = [...document.querySelectorAll('.auth-card p')];
    const mismatch = paragraphs.some(p => p.textContent.includes('không khớp'));
    const busy = document.querySelector('.auth-card button[type=submit]')?.textContent.includes('Đang xử lý');
    return mismatch || !busy;
  });
  observations.push({ step: 'after submit', ...(await page.evaluate(emailState)) });

  // Diagnostic: luôn PASS, chỉ in quan sát để TL đối chiếu.
  console.log('DIAGNOSTIC-A', JSON.stringify(observations));
  expect(observations[0].url).toBe('/register');
});

test('Regression B: đăng ký giữ dữ liệu nhập khi mật khẩu không khớp', async ({ page }) => {
  await openRegisterViaLogin(page);
  await page.waitForURL(servers.web + '/register');
  await expect(page.getByRole('heading', { name: 'Tạo tài khoản' })).toBeVisible();
  await expect(page.getByLabel('Nhập lại mật khẩu')).toBeVisible();
  await expect(page.locator('fieldset')).toBeEnabled();

  const email = page.getByLabel('Email', { exact: true });
  await expect(email).toBeEditable();
  const state = await page.evaluate(emailState);
  expect(state.isConnected).toBe(true);
  expect(state.matchesDisabled).toBe(false);

  await email.fill('alice@example.com');
  await page.getByLabel('Tên hiển thị').fill('Thành viên');
  await page.getByLabel('Mật khẩu', { exact: true }).fill('Browser test passphrase 2026!');
  await page.getByLabel('Nhập lại mật khẩu').fill('does not match');
  await page.getByRole('button', { name: 'Đăng ký', exact: true }).click();

  await expect(page.getByRole('alert')).toContainText('Mật khẩu nhập lại không khớp.');
  await expect(email).toHaveValue('alice@example.com'); // Không mất dữ liệu khi validation thất bại.
});

test('Truy cập trực tiếp /register', async ({ page }) => {
  await page.goto(servers.web + '/register');
  await expect(page.getByRole('heading', { name: 'Tạo tài khoản' })).toBeVisible();
  await expect(page.getByLabel('Nhập lại mật khẩu')).toBeVisible();
});
