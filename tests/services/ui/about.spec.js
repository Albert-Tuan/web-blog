import { expect, test } from '@playwright/test';
import { startServers } from './host.js';

test('trang Giới thiệu có đủ ba thành viên và không tràn ngang', async ({ page }) => {
  const servers = await startServers();
  try {
    await page.setViewportSize({ width: 1200, height: 800 });
    await page.goto(`${servers.web}/about`);
    for (const [name, github] of [
      ['Đặng Tuấn Anh', 'Albert-Tuan'],
      ['Lê Quốc Nhi', 'lequocnhi1702-dev'],
      ['Phạm Tài Nguyên', 'nguyendpham101-coder'],
    ]) {
      const card = page.getByRole('article').filter({ has: page.getByRole('heading', { name }) });
      await expect(card.getByRole('link')).toHaveAttribute('href', `https://github.com/${github}`);
    }
    await page.setViewportSize({ width: 375, height: 800 });
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375);
  } finally {
    await servers.stop();
  }
});
