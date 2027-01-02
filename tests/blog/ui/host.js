import { spawn, spawnSync } from 'node:child_process';
import { mkdtemp, rm } from 'node:fs/promises';
import { createServer } from 'node:net';
import { tmpdir } from 'node:os';
import path from 'node:path';

export const root = path.resolve(import.meta.dirname, '../../..');
const project = path.join(root, 'backend/WebBlog.Api');
const dll = path.join(project, 'bin/Debug/net10.0/WebBlog.Api.dll');
const STOP_TIMEOUT_MS = 10_000;
const useWsl = process.env.BLOG_HOST_WSL === '1';

async function freePort() {
  const server = createServer();
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const port = server.address().port;
  await new Promise(resolve => server.close(resolve));
  return port;
}

async function ready(url) {
  for (let i = 0; i < 300; i++) {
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

/**
 * Host kiểm thử UI độc lập cho TV2: API thật + SQLite tạm (EnsureCreated qua Testing) + MediaRoot tạm + Vite thật.
 * Khi BLOG_HOST_WSL=1 (trên máy Windows bật Smart App Control), khởi chạy backend .NET trong WSL2 Ubuntu.
 */
export async function startServers() {
  const temporary = await mkdtemp(path.join(tmpdir(), 'blog-ui-'));
  const wslTemp = `/tmp/blog-ui-${Date.now()}-${Math.random().toString(16).slice(2, 8)}`;
  const processes = [];

  const stop = async () => {
    await Promise.allSettled(processes.map(stopChild));
    processes.length = 0;
    if (useWsl) {
      spawnSync('wsl', ['-d', 'Ubuntu', '--', 'bash', '-lc', `rm -rf ${wslTemp}`], { encoding: 'utf8' });
    }
    await rm(temporary, { recursive: true, force: true });
  };

  const dbPath = useWsl ? `${wslTemp}/test.db` : path.join(temporary, 'test.db');
  const mediaDir = useWsl ? `${wslTemp}/media` : path.join(temporary, 'media');
  const webPort = await freePort();
  const apiPort = await freePort();
  const web = `http://127.0.0.1:${webPort}`;
  const api = `http://127.0.0.1:${apiPort}`;

  const envVars = {
    ConnectionStrings__BlogDatabase: `Data Source=${dbPath};Pooling=False`,
    Storage__MediaRoot: mediaDir,
    ASPNETCORE_ENVIRONMENT: 'Testing',
    ASPNETCORE_URLS: api,
    Cors__AllowedOrigins__0: web,
    Auth__RequestsPerMinute: '500',
    Logging__LogLevel__Default: 'Warning',
  };

  try {
    if (useWsl) {
      const wslProject = '~/web-blog-run/backend/WebBlog.Api';
      const wslDll = `${wslProject}/bin/Debug/net10.0/WebBlog.Api.dll`;
      const envPrefix = Object.entries(envVars).map(([k, v]) => `${k}='${v}'`).join(' ');
      const prep = spawnSync('wsl', [
        '-d', 'Ubuntu', '--', 'bash', '-lc',
        `mkdir -p ${mediaDir} && ${envPrefix} ~/.dotnet/dotnet ${wslDll} --task ensure-created`,
      ], { encoding: 'utf8' });
      if (prep.error) throw prep.error;
      if (prep.status !== 0) throw new Error(prep.stdout + prep.stderr);

      processes.push(start('wsl', [
        '-d', 'Ubuntu', '--', 'bash', '-lc',
        `cd ${wslProject} && ${envPrefix} exec ~/.dotnet/dotnet ${wslDll}`,
      ], { stdio: 'ignore' }));
    } else {
      const environment = { ...process.env, ...envVars };
      const schema = spawnSync('dotnet', [dll, '--task', 'ensure-created'],
        { cwd: root, env: environment, encoding: 'utf8' });
      if (schema.error) throw schema.error;
      if (schema.status !== 0) throw new Error(schema.stdout + schema.stderr);

      processes.push(start('dotnet', [dll], {
        cwd: project, stdio: 'ignore', env: environment,
      }));
    }

    processes.push(start(process.execPath, [
      path.join(root, 'node_modules/vite/bin/vite.js'),
      '--host', '127.0.0.1', '--port', `${webPort}`, '--strictPort',
    ], {
      cwd: root,
      stdio: 'ignore',
      env: { ...process.env, VITE_API_BASE_URL: `${api}/api` },
    }));

    const spawnError = processes.map(p => p.spawnError).find(Boolean);
    if (spawnError) throw spawnError;

    await ready(`${api}/api/posts`);
    await ready(web);

    return { web, api, database: dbPath, mediaDir, useWsl, stop };
  } catch (error) {
    await stop();
    throw error;
  }
}
