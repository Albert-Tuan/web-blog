#!/usr/bin/env python3
"""P0-R1 HTTP checks on a disposable SQLite DB and real Kestrel. Standard library only."""
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
from http.cookiejar import CookieJar

ROOT = Path(__file__).resolve().parents[2]
PROJECT = ROOT / 'backend/WebBlog.Api'
DOTNET = shutil.which('dotnet')
results = []

def report(code, expectation, actual, ok):
    results.append((code, expectation, actual, 'PASS' if ok else 'FAIL'))

with tempfile.TemporaryDirectory(prefix='p0r1-') as temporary:
    env = dict(os.environ, ConnectionStrings__BlogDatabase=f'Data Source={temporary}/test.db')
    subprocess.run([DOTNET, 'ef', 'database', 'update', '--project', str(PROJECT), '--no-build'],
                   cwd=ROOT, env=env, check=True, capture_output=True)
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        port = sock.getsockname()[1]
    base = f'http://127.0.0.1:{port}'
    process = subprocess.Popen([DOTNET, str(PROJECT / 'bin/Debug/net10.0/WebBlog.Api.dll')], cwd=PROJECT,
        env=dict(env, ASPNETCORE_ENVIRONMENT='Development', ASPNETCORE_URLS=base, Auth__RequestsPerMinute='200'),
        stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        for _ in range(300):
            try:
                urllib.request.build_opener(urllib.request.ProxyHandler({})).open(base + '/api/posts', timeout=1)
                break
            except (OSError, urllib.error.URLError):
                time.sleep(.1)

        class Client:
            def __init__(self):
                self.jar = CookieJar()
                self.http = urllib.request.build_opener(urllib.request.ProxyHandler({}), urllib.request.HTTPCookieProcessor(self.jar))
            def call(self, method, path, payload=None, csrf=True, headers=None):
                headers = {'Content-Type': 'application/json', **(headers or {})}
                if csrf and method in ('POST', 'PUT', 'DELETE'):
                    token = self.call('GET', '/api/auth/csrf')[0]['token']
                    headers['X-CSRF-TOKEN'] = token
                data = json.dumps(payload).encode() if payload is not None else (b'' if method == 'POST' else None)
                request = urllib.request.Request(base + path, data=data, headers=headers, method=method)
                try:
                    response = self.http.open(request, timeout=10)
                except urllib.error.HTTPError as error:
                    response = error
                raw = response.read()
                return (json.loads(raw) if raw else None), response.status

        password = 'P0R1 passphrase 2026!'
        guest = Client()
        _, status = guest.call('GET', '/api/auth/csrf')
        report('HTTP-1', 'GET /api/auth/csrf → 200', status, status == 200)
        _, status = guest.call('GET', '/api/auth/me')
        report('HTTP-2', 'GET /api/auth/me (Guest) → 401', status, status == 401)

        alice = Client()
        user, status = alice.call('POST', '/api/auth/register', {'email': 'alice@example.test', 'password': password})
        cookie = any(c.name == 'WebBlog.Auth' for c in alice.jar)
        report('HTTP-3', 'Register hợp lệ → 201 + session', f'{status}, cookie={cookie}', status == 201 and cookie)
        me, status = alice.call('GET', '/api/auth/me')
        report('HTTP-4', 'GET me sau register → 200', status, status == 200 and me['id'] == user['id'])
        _, status = alice.call('POST', '/api/auth/logout')
        report('HTTP-5', 'Logout → 204', status, status == 204)
        _, status = alice.call('GET', '/api/auth/me')
        report('HTTP-6', 'GET me sau logout → 401', status, status == 401)
        _, status = alice.call('POST', '/api/auth/login', {'email': 'alice@example.test', 'password': password})
        report('HTTP-7', 'Login hợp lệ → 200', status, status == 200)
        _, status = alice.call('POST', '/api/posts', {'title': 'x', 'excerpt': 'x', 'content': 'x', 'author': 'x', 'tags': []}, csrf=False)
        report('HTTP-8', 'POST thiếu CSRF → 400', status, status == 400)
        posts, status = guest.call('GET', '/api/posts')
        report('HTTP-9', 'Guest đọc danh sách bài → 200', status, status == 200 and len(posts) == 8)

        payload = {'title': 'Bài của Alice', 'excerpt': 'e', 'content': '<p>c</p>', 'author': 'Alice', 'tags': ['T']}
        post, status = alice.call('POST', '/api/posts', payload)
        report('HTTP-10', 'Thành viên tạo bài → 201', status, status == 201)
        _, status = alice.call('PUT', f"/api/posts/{post['id']}", payload)
        report('HTTP-10b', 'Thành viên sửa bài của mình → 200', status, status == 200)
        bob = Client()
        bob.call('POST', '/api/auth/register', {'email': 'bob@example.test', 'password': password})
        _, status = bob.call('PUT', f"/api/posts/{post['id']}", payload)
        report('HTTP-11', 'Thành viên khác sửa bài → 403', status, status == 403)
    finally:
        process.terminate()
        process.wait(timeout=10)

for code, expectation, actual, verdict in results:
    print(f'{code}: {verdict} | {expectation} | actual={actual}')
print('ALL PASS' if all(r[3] == 'PASS' for r in results) else 'HAS FAILURES')
