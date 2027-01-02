import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';

process.env.PYTHONUTF8 = '1'; // Python trên Windows mặc định không đọc UTF-8.

export function seedSql(database, statements, useWsl = false) {
  const script = `
import sqlite3, sys
c = sqlite3.connect(sys.argv[1])
c.execute('PRAGMA foreign_keys = ON;')
c.executescript(sys.stdin.read())
c.commit()
c.close()
`;
  const sql = statements.join('\n');
  const result = useWsl
    ? spawnSync('wsl', ['-d', 'Ubuntu', '--', 'python3', '-c', script, database], { input: sql, encoding: 'utf8' })
    : spawnSync('python', ['-c', script, database], { input: sql, encoding: 'utf8' });
  if (result.status !== 0) throw new Error(result.stderr || result.stdout || 'seedSql failed');
}

export function passwordHash(password) {
  const iterations = 10000;
  const salt = crypto.randomBytes(16);
  const subkey = crypto.pbkdf2Sync(password, salt, iterations, 32, 'sha256');
  const header = Buffer.from([1, 0, 0, 0, 1, 0, 0, 39, 16, 0, 0, 0, 16]);
  return Buffer.concat([header, salt, subkey]).toString('base64');
}

export function seedStandardUsers(database, password, useWsl = false) {
  const now = '2026-12-21 00:00:00.0000000';
  const hash = passwordHash(password);
  const rows = [
    [101, 'an@example.test', 'An', 1],
    [102, 'binh@example.test', 'Bình', 1],
    [201, 'chi@example.test', 'Chi', 2],
  ];
  const stmts = rows.map(([id, email, name, roleId]) =>
    `INSERT INTO Users (Id, NormalizedEmail, Email, DisplayName, SearchText, PasswordHash, RoleId,
      Version, CreatedAt, UpdatedAt, IsActive, EmailConfirmed, DeletedAt)
     VALUES (${id}, '${email.toUpperCase()}', '${email}', '${name}', '${name.toUpperCase()} ${email.toUpperCase()}', '${hash}', ${roleId},
      1, '${now}', '${now}', 1, 1, NULL);`);
  seedSql(database, stmts, useWsl);
}
