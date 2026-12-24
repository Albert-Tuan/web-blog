import { spawn, spawnSync } from 'node:child_process';
import { mkdtemp, rm, readdir } from 'node:fs/promises';
import { createServer } from 'node:net';
import { tmpdir } from 'node:os';
import path from 'node:path';

export const root = path.resolve(import.meta.dirname, '../../..');
const project = path.join(root, 'backend/WebBlog.Api');
const dll = path.join(project, 'bin/Debug/net10.0/WebBlog.Api.dll');
const STOP_TIMEOUT_MS = 10_000;

async function freePort() {
  const server = createServer();
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const port = server.address().port;
  await new Promise(resolve => server.close(resolve));
  return port;
}

async function ready(url) {
  for (let i = 0; i < 150; i++) {
    try { if ((await fetch(url)).ok) return; } catch { /* Đang khởi động. */ }
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  throw new Error(`Server không sẵn sàng: ${url}`);
}

function start(command, args, options) {
  const child = spawn(command, args, options);
  const state = { child, spawnError: null };
  state.exited = new Promise(resolve => {
    child.once('close', resolve);
    child.once('error', error => { state.spawnError = error; resolve(); });
  });
  return state;
}

async function stopChild({ child, exited }) {
  if (child.pid === undefined || child.exitCode !== null || child.signalCode !== null) return exited;
  const timer = setTimeout(() => child.kill('SIGKILL'), STOP_TIMEOUT_MS);
  child.kill();
  try { await exited; } finally { clearTimeout(timer); }
}

/// <summary>
/// Host UI test P2: API thật + Vite thật + FakeMailSender chạy trong API process test
/// (chỉ đọc token từ mail fake qua endpoint /test/... KHÔNG có trong production).
/// Thay vào đó test gọi verify qua helper đọc token từ file mail tạm do API ghi ở Testing.
/// </summary>
export async function startServers() {
  const temporary = await mkdtemp(path.join(tmpdir(), 'identity-ui-'));
  const processes = [];
  const stop = async () => {
    await Promise.allSettled(processes.map(stopChild));
    processes.length = 0;
    await rm(temporary, { recursive: true, force: true });
  };
  const mailDir = path.join(temporary, 'mail');
  const environment = {
    ...process.env,
    ConnectionStrings__BlogDatabase: `Data Source=${path.join(temporary, 'test.db')};Pooling=False`,
    IdentityMail__PublicOrigin: 'http://localhost:5173',
    // Chỉ trong UI test: lưu link xác minh vào thư mục tạm để lấy token (không log ra stdout).
    TestingMail__OutboxDir: mailDir,
  };

  try {
    // UI test dùng SQLite tạm với EnsureCreated (đồng bộ EF model hiện tại, gồm 21 CHECK).
    // Official migration của P1.6 vẫn do TV3 sinh, nên không dùng --task migrate ở đây.
    const schema = spawnSync('dotnet', [dll, '--task', 'ensure-created'],
      { cwd: root, env: { ...environment, ASPNETCORE_ENVIRONMENT: 'Development' }, encoding: 'utf8' });
    if (schema.error) throw schema.error;
    if (schema.status !== 0) throw new Error(schema.stdout + schema.stderr);

    const webPort = await freePort(), apiPort = await freePort();
    const web = `http://127.0.0.1:${webPort}`, api = `http://127.0.0.1:${apiPort}`;
    processes.push(start('dotnet', [dll], {
      cwd: project, stdio: 'ignore',
      env: { ...environment, ASPNETCORE_ENVIRONMENT: 'Development', ASPNETCORE_URLS: api, Cors__AllowedOrigins__0: web, Auth__RequestsPerMinute: '500', Logging__LogLevel__Default: 'Warning' },
    }));
    processes.push(start(process.execPath, [path.join(root, 'node_modules/vite/bin/vite.js'), '--host', '127.0.0.1', '--port', `${webPort}`, '--strictPort'], {
      cwd: root, stdio: 'ignore', env: { ...process.env, VITE_API_BASE_URL: `${api}/api` },
    }));

    const spawnError = processes.map(process => process.spawnError).find(Boolean);
    if (spawnError) throw spawnError;
    await ready(api + '/api/posts');
    await ready(web);
    const died = processes.find(process => process.spawnError || process.child.exitCode !== null);
    if (died) throw died.spawnError ?? new Error(`Server thoát sớm (mã ${died.child.exitCode}).`);
    return { web, api, mailDir, stop, async verificationTokenFor(email) {
      for (let i = 0; i < 60; i++) {
        try {
          const files = await readdir(mailDir);
          for (const file of files) {
            if (!file.startsWith('verify-')) continue;
            const content = await (await import('node:fs/promises')).readFile(path.join(mailDir, file), 'utf8');
            const entry = JSON.parse(content);
            if (entry.email === email) return entry.url.split('#token=')[1];
          }
        } catch { /* Thư chưa ghi xong. */ }
        await new Promise(resolve => setTimeout(resolve, 100));
      }
      throw new Error(`Không tìm thấy thư xác minh cho ${email}`);
    } };
  } catch (error) {
    await stop();
    throw error;
  }
}
