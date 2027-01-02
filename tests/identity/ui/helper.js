import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';

// Windows chỉ có lệnh python và mặc định không đọc UTF-8.
export const PYTHON = process.platform === 'win32' ? 'python' : 'python3';
process.env.PYTHONUTF8 = '1';

/// <summary>
/// Seed trực tiếp vào DB SQLite tạm của UI host bằng EF model (independent test schema),
/// để kiểm thử các trạng thái biên mà UI không tạo được (admin, khóa, xóa mềm, stale_version).
/// </summary>
export function seedSql(database, statements) {
  const result = spawnSync(PYTHON, ['-c', `
import sqlite3, sys
c = sqlite3.connect(sys.argv[1])
c.executescript(sys.stdin.read())
c.commit()
c.close()
`, database], { input: statements.join('\n'), encoding: 'utf8' });
  if (result.status !== 0) throw new Error(result.stderr || result.stdout);
}

/// <summary>PBKDF2-SHA256 tương thích ASP.NET Core Identity v3 (100000 vòng, 16 byte salt, 32 byte subkey).</summary>
export function passwordHash(password) {
  const iterations = 10000;
  const salt = crypto.randomBytes(16);
  const subkey = crypto.pbkdf2Sync(password, salt, iterations, 32, 'sha256');
  const header = Buffer.from([1, 0, 0, 0, 1, 0, 0, 39, 16, 0, 0, 0, 16]);
  return Buffer.concat([header, salt, subkey]).toString('base64');
}

/// <summary>Tạo Admin/User với mật khẩu băm thật, trạng thái tùy chọn.</summary>
export function seedUser(database, { email, displayName, roleId = 1, isActive = 1,
  emailConfirmed = 1, deletedAt = null, version = 1, password }) {
  const normalized = email.trim().toUpperCase();
  const now = new Date().toISOString().replace('T', ' ').split('.')[0];
  const deleted = deletedAt === null ? 'NULL' : `'${deletedAt}'`;
  const hash = passwordHash(password);
  seedSql(database, [
    `INSERT INTO Users (NormalizedEmail, Email, DisplayName, SearchText, PasswordHash, RoleId,
      Version, CreatedAt, UpdatedAt, IsActive, EmailConfirmed, DeletedAt, BirthYear, Address, PhoneNumber)
     VALUES ('${normalized}', '${email}', '${displayName}', '${normalized}', '${hash}', ${roleId},
      ${version}, '${now}', '${now}', ${isActive}, ${emailConfirmed}, ${deleted}, NULL, NULL, NULL);`,
  ]);
}
