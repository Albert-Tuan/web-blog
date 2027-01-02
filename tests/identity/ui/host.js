import { spawn, spawnSync } from 'node:child_process';
import { readFile } from 'node:fs/promises';
import { mkdtemp, mkdir, rm, readdir, writeFile } from 'node:fs/promises';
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

/// <summary>
/// Independent test-only host: API thật + Vite thật + SQLite tạm (EnsureCreated qua fixture Testing)
/// + OutboxMailSender chỉ bật ở Testing. Không dùng official migration; không đụng production.
/// </summary>
export async function startServers() {
  const temporary = await mkdtemp(path.join(tmpdir(), 'identity-ui-'));
  const { openSync, mkdirSync } = await import('node:fs');
  const logDir = path.join(tmpdir(), 'tv1-repair');
  mkdirSync(logDir, { recursive: true });
  const logFd = openSync(path.join(logDir, 'api-e2e.log'), 'a');
  const providerFd = openSync(path.join(logDir, 'provider-e2e.log'), 'w');
  const processes = [];
  const stop = async () => {
    await Promise.allSettled(processes.map(stopChild));
    processes.length = 0;
    await rm(temporary, { recursive: true, force: true });
    await rm(path.join(root, 'vite.e2e.config.mjs'), { force: true });
  };
  const mailDir = path.join(temporary, 'mail');

  // Google OAuth provider giả lập CHỈ trong Testing (không có trong production).
  // Provider đại diện một tài khoản Google duy nhất với subject ổn định nên mọi challenge
  // (sign-in / link / set-password) cùng danh tính, khớp ExternalLogins.
  const providerCode = String.raw`
using System;
using System.Net;
using System.Threading.Tasks;
using System.Text.Json;
var listener = new HttpListener();
listener.Prefixes.Add("http://127.0.0.1:PORT_PLACEHOLDER/");
listener.Start();
const string DefaultSubject = "google-e2e-sub";
const string DefaultEmail = "google.e2e@example.test";
string testSubject = DefaultSubject;
string testEmail = DefaultEmail;
bool failToken = false;
bool cancelAuth = false;
while (true) {
  HttpListenerContext ctx;
  try { ctx = await listener.GetContextAsync(); } catch { break; }
  _ = Task.Run(() => {
    try {
      var q = System.Web.HttpUtility.ParseQueryString(ctx.Request.Url!.Query);
      if (ctx.Request.Url.AbsolutePath == "/set-subject") {
        lock (DefaultSubject) { testSubject = q["value"] ?? DefaultSubject; }
        ctx.Response.StatusCode = 200;
        ctx.Response.Close();
        return;
      }
      if (ctx.Request.Url.AbsolutePath == "/set-fail-token") {
        lock (DefaultSubject) { failToken = q["value"] == "1"; }
        ctx.Response.StatusCode = 200;
        ctx.Response.Close();
        return;
      }
      if (ctx.Request.Url.AbsolutePath == "/set-cancel") {
        lock (DefaultSubject) { cancelAuth = q["value"] == "1"; }
        ctx.Response.StatusCode = 200;
        ctx.Response.Close();
        return;
      }
      if (ctx.Request.Url.AbsolutePath == "/set-email") {
        lock (DefaultSubject) { testEmail = q["value"] ?? "google.e2e@example.test"; }
        ctx.Response.StatusCode = 200;
        ctx.Response.Close();
        return;
      }
      if (ctx.Request.Url.AbsolutePath == "/authorize") {
        bool cancel;
        lock (DefaultSubject) { cancel = cancelAuth; }
        if (cancel) {
          ctx.Response.Redirect(q["redirect_uri"] + "?error=access_denied&state=" + Uri.EscapeDataString(q["state"] ?? ""));
          return;
        }
        string subject;
        lock (DefaultSubject) { subject = testSubject; }
        Console.Error.WriteLine("AUTHORIZE_SUB " + subject);
        ctx.Response.Headers["X-Test-Google-Sub"] = subject;
        ctx.Response.Redirect(q["redirect_uri"] + "?code=" + Uri.EscapeDataString(subject) + "&state=" + Uri.EscapeDataString(q["state"] ?? ""));
      } else if (ctx.Request.Url.AbsolutePath == "/token") {
        bool shouldFail;
        lock (DefaultSubject) { shouldFail = failToken; }
        if (shouldFail) {
          ctx.Response.StatusCode = 400;
          ctx.Response.ContentType = "application/json";
          var err = System.Text.Encoding.UTF8.GetBytes("{\"error\":\"invalid_grant\"}");
          ctx.Response.ContentLength64 = err.Length;
          ctx.Response.OutputStream.Write(err);
          return;
        }
        ctx.Response.ContentType = "application/json";
        var body = new System.IO.StreamReader(ctx.Request.InputStream).ReadToEnd();
        string fallback;
        lock (DefaultSubject) { fallback = testSubject; }
        var token = System.Web.HttpUtility.ParseQueryString(body)["code"] ?? fallback;
        Console.Error.WriteLine("TOKEN_CODE " + token);
        var bytes = System.Text.Encoding.UTF8.GetBytes("{\"access_token\":" + System.Text.Json.JsonSerializer.Serialize(token) + ",\"token_type\":\"Bearer\",\"expires_in\":3600}");
        ctx.Response.ContentLength64 = bytes.Length;
        ctx.Response.OutputStream.Write(bytes);
      } else if (ctx.Request.Url.AbsolutePath == "/userinfo") {
        ctx.Response.ContentType = "application/json";
        var authorization = ctx.Request.Headers["Authorization"] ?? "";
        string fallback;
        lock (DefaultSubject) { fallback = testSubject; }
        var subject = authorization.StartsWith("Bearer ") && authorization.Length > 7 ? authorization.Substring(7) : fallback;
        string email;
        lock (DefaultSubject) { email = testEmail; }
        Console.Error.WriteLine("USERINFO_SUB " + subject);
        var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { sub = subject, email = email, email_verified = true, name = "Google E2E", iss = "https://accounts.google.com" }));
        ctx.Response.ContentLength64 = bytes.Length;
        ctx.Response.OutputStream.Write(bytes);
      } else if (ctx.Request.Url.AbsolutePath == "/health") {
        ctx.Response.StatusCode = 200;
        ctx.Response.Close();
        return;
      } else { ctx.Response.StatusCode = 404; }
    } catch (Exception e) { Console.Error.WriteLine("PROVIDER_ERR " + e); } finally { try { ctx.Response.Close(); } catch { } }
  });
}
`;
  const providerPort = await freePort();
  const providerDir = path.join(temporary, 'oauth-provider');
  const providerProject = path.join(providerDir, 'Provider.csproj');
  await mkdir(providerDir, { recursive: true });
  await writeFile(providerProject, `<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup></Project>`);
  await writeFile(path.join(providerDir, 'Program.cs'), providerCode.replace('PORT_PLACEHOLDER', String(providerPort)));
  const buildProvider = spawnSync('dotnet', ['build', providerProject, '-v', 'q'], { encoding: 'utf8' });
  if (buildProvider.status !== 0) throw new Error(buildProvider.stdout + buildProvider.stderr);
  processes.push(start('dotnet', [path.join(providerDir, 'bin/Debug/net10.0/Provider.dll')], { cwd: providerDir, stdio: ['ignore', providerFd, providerFd] }));

  const webPort = await freePort(), apiPort = await freePort();
  const web = `http://127.0.0.1:${webPort}`, api = `http://127.0.0.1:${apiPort}`;
  process.env.VITE_PROXY_TARGET = api;
  const environment = {
    ...process.env,
    ConnectionStrings__BlogDatabase: `Data Source=${path.join(temporary, 'test.db')};Pooling=False`,
    // Chỉ trong Testing: lưu link xác minh vào thư mục tạm để lấy token (không log ra stdout).
    TestingMail__OutboxDir: mailDir,
    // Chỉ trong Testing: trỏ handler Google ASP.NET Core tới provider giả lập cục bộ.
    GoogleAuth__TestAuthority: `http://127.0.0.1:${providerPort}`,
    Authentication__Google__ClientId: 'test-google-client-id',
    Authentication__Google__ClientSecret: 'test-google-client-secret',
    Authentication__Google__CallbackPath: '/api/auth/google/complete',
    GoogleAuth__SiteOrigin: web,
    IdentityMail__PublicOrigin: web,
  };
  await ready(`http://127.0.0.1:${providerPort}/health`);

  try {
    // Test-only host: schema SQLite tạm bằng EnsureCreated (21 CHECK) qua fixture Testing.
    // Đây là independent test schema, KHÔNG phải official migration của TV3.
    const schema = spawnSync('dotnet', [dll, '--task', 'ensure-created'],
      { cwd: root, env: { ...environment, ASPNETCORE_ENVIRONMENT: 'Testing' }, encoding: 'utf8' });
    if (schema.error) throw schema.error;
    if (schema.status !== 0) throw new Error(schema.stdout + schema.stderr);

    processes.push(start('dotnet', [dll], {
      cwd: project, stdio: ['ignore', logFd, logFd],
      env: { ...environment, ASPNETCORE_ENVIRONMENT: 'Testing', ASPNETCORE_URLS: api, Cors__AllowedOrigins__0: web, Auth__RequestsPerMinute: '500', Logging__LogLevel__Default: 'Information', Logging__LogLevel__Microsoft__AspNetCore__Authentication: 'Information' },
    }));
    // Chỉ trong UI test: handler Google ASP.NET Core dùng CallbackPath mặc định /signin-google;
    // Vite phục vụ index.html cho path này nên thêm middleware nhỏ chuyển /signin-google → API callback.
    const viteConfig = path.join(root, 'vite.e2e.config.mjs');
    await writeFile(viteConfig, `
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
export default defineConfig({
  plugins: [react(), {
    name: 'react-dedupe-for-e2e',
    config() { return { resolve: { alias: { react: '${root.replaceAll('\\', '/')}/node_modules/react' } } }; },
  }, {
    name: 'google-callback-bridge',
    configureServer(server) {
      server.middlewares.use((req, res, next) => {
        if (req.url && req.url.startsWith('/signin-google?')) {
          res.statusCode = 302;
          res.setHeader('Location', '${api}/signin-google' + req.url.slice('/signin-google'.length));
          res.end();
          return;
        }
        next();
      });
    }
  }],
  server: { port: ${webPort}, strictPort: true, watch: { ignored: ['**/vite.e2e.config.mjs'] }, proxy: { '/api': { target: '${api}', changeOrigin: false } } },
});
`);
    const viteLogFd = openSync(path.join(logDir, 'vite-e2e.log'), 'a');
    processes.push(start(process.execPath, [path.join(root, 'node_modules/vite/bin/vite.js'), '--config', viteConfig, '--bypass-lock', '--host', '127.0.0.1', '--port', `${webPort}`, '--strictPort'], {
      cwd: root, stdio: ['ignore', viteLogFd, viteLogFd], env: { ...process.env, VITE_API_BASE_URL: `${api}/api` },
    }));

    const spawnError = processes.map(process => process.spawnError).find(Boolean);
    if (spawnError) throw spawnError;
    await ready(api + '/api/posts');
    await ready(web);
    const died = processes.find(process => process.spawnError || process.child.exitCode !== null);
    if (died) throw died.spawnError ?? new Error(`Server thoát sớm (mã ${died.child.exitCode}).`);
    return { web, api, mailDir, database: path.join(temporary, 'test.db'), stop,
      async setGoogleFailToken(enabled) {
        const res = await fetch(`http://127.0.0.1:${providerPort}/set-fail-token?value=${enabled ? '1' : '0'}`);
        if (!res.ok) throw new Error('Không đặt được trạng thái lỗi provider giả lập');
      },
      async setGoogleCancel(enabled) {
        const res = await fetch(`http://127.0.0.1:${providerPort}/set-cancel?value=${enabled ? '1' : '0'}`);
        if (!res.ok) throw new Error('Không đặt được trạng thái hủy provider giả lập');
      },
      async setGoogleSubject(subject) {
        const res = await fetch(`http://127.0.0.1:${providerPort}/set-subject?value=${encodeURIComponent(subject)}`);
        if (!res.ok) throw new Error('Không đặt được subject provider giả lập');
      },
      async setGoogleEmail(email) {
        const res = await fetch(`http://127.0.0.1:${providerPort}/set-email?value=${encodeURIComponent(email)}`);
        if (!res.ok) throw new Error('Không đặt được email provider giả lập');
      },
      async verificationTokenFor(email) {
      for (let i = 0; i < 60; i++) {
        try {
          const files = await readdir(mailDir);
          for (const file of files) {
            if (!file.startsWith('verification-')) continue;
            const content = await readFile(path.join(mailDir, file), 'utf8');
            const entry = JSON.parse(content);
            if (entry.email === email && typeof entry.url === 'string' && entry.url.includes('/verify-email#token='))
              return entry.url.split('#token=')[1];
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
