// Dựng API thật (Kestrel + SQLite tạm đã migrate) và Vite dev server thật cho UI test TV1.
// Chỉ dùng cho test; không đụng database thật.
import { spawn, spawnSync } from 'node:child_process';
import { mkdtemp } from 'node:fs/promises';
import { createServer } from 'node:net';
import { tmpdir } from 'node:os';
import path from 'node:path';

export const root = path.resolve(import.meta.dirname, '../../..');
const project = path.join(root, 'backend/WebBlog.Api');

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

// Trả { web, api, stop } cho một lượt chạy test.
export async function startServers() {
  const temporary = await mkdtemp(path.join(tmpdir(), 'identity-ui-'));
  const environment = { ...process.env, ConnectionStrings__BlogDatabase: `Data Source=${path.join(temporary, 'test.db')}` };
  // Tạo schema bằng chính CLI F0 của API (--task migrate) trên DB tạm, không cần `dotnet ef`.
  const dll = path.join(project, 'bin/Debug/net10.0/WebBlog.Api.dll');
  const migrate = spawnSync('dotnet', [dll, '--task', 'migrate'],
    { cwd: root, env: environment, encoding: 'utf8' });
  if (migrate.status !== 0) throw new Error(migrate.stdout + migrate.stderr);

  const webPort = await freePort(), apiPort = await freePort();
  const web = `http://127.0.0.1:${webPort}`, api = `http://127.0.0.1:${apiPort}`;
  const processes = [
    spawn('dotnet', [path.join(project, 'bin/Debug/net10.0/WebBlog.Api.dll')], {
      cwd: project, stdio: 'ignore',
      env: { ...environment, ASPNETCORE_ENVIRONMENT: 'Development', ASPNETCORE_URLS: api, Cors__AllowedOrigins__0: web, Auth__RequestsPerMinute: '500', Logging__LogLevel__Default: 'Warning' },
    }),
    spawn(process.execPath, [path.join(root, 'node_modules/vite/bin/vite.js'), '--host', '127.0.0.1', '--port', `${webPort}`, '--strictPort'], {
      cwd: root, stdio: 'ignore', env: { ...process.env, VITE_API_BASE_URL: `${api}/api` },
    }),
  ];
  await ready(api + '/api/posts');
  await ready(web);
  const stop = () => processes.forEach(process => process.kill());
  return { web, api, stop };
}
