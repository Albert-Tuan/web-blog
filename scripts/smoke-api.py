#!/usr/bin/env python3
"""Integration tests against real HTTP and disposable SQLite. No third-party Python packages."""
import copy
from contextlib import closing
from concurrent.futures import ThreadPoolExecutor
from http.cookiejar import CookieJar
import json
import os
from pathlib import Path
import shutil
import socket
import sqlite3
import subprocess
import tempfile
import time
import urllib.error
import urllib.request

from integration.legacy import legacy_flow, legacy_hash
from integration.migration import audit
from integration.workflows import workflows

ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / 'backend/WebBlog.Api'
DOTNET = shutil.which('dotnet')
if not DOTNET:
    raise SystemExit('Install .NET SDK 10 and add dotnet to PATH first.')


def run(*args, env=None):
    subprocess.run([DOTNET, *args], cwd=ROOT, env=env, check=True, timeout=120)


run('tool', 'restore')
run('build', str(PROJECT))
with tempfile.TemporaryDirectory(prefix='web-blog-auth-test-') as temporary:
    database = f'{temporary}/test.db'
    outbox = f'{temporary}/mail'
    env = dict(os.environ, ConnectionStrings__BlogDatabase=f'Data Source={database};Pooling=False',
               TestingMail__OutboxDir=outbox, DOTNET_ENVIRONMENT='Testing',
               ASPNETCORE_ENVIRONMENT='Testing', Logging__LogLevel__Default='Warning')
    run('ef', 'migrations', 'has-pending-model-changes', '--project', str(PROJECT), '--no-build', env=env)
    run('ef', 'database', 'update', '20261103063046_AddUsersSessionsAndPostOwnership', '--project', str(PROJECT), '--no-build', env=env)
    password = 'My long test passphrase 2026!'
    fixture_hash = legacy_hash(DOTNET, temporary, password)
    violations = audit(PROJECT, database, env, run, fixture_hash)
    admin_email = 'audit-admin@example.test'
    run(str(PROJECT / 'bin/Debug/net10.0/WebBlog.Api.dll'), '--task', 'bootstrap-admin',
        env=dict(env, BootstrapAdmin__Email=admin_email, BootstrapAdmin__Password=password))
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        port = sock.getsockname()[1]
    base = f'http://127.0.0.1:{port}'
    process = None
    checks = 0

    class Client:
        def __init__(self, jar=None):
            self.jar = jar if jar is not None else CookieJar()
            self.http = urllib.request.build_opener(urllib.request.ProxyHandler({}), urllib.request.HTTPCookieProcessor(self.jar))

        def request(self, method, path, payload=None, headers=None, expected=200, csrf=True):
            global checks
            headers = {'Content-Type': 'application/json', **(headers or {})}
            if csrf and method in ('POST', 'PUT', 'DELETE'):
                token, _ = self.request('GET', '/api/auth/csrf')
                headers['X-CSRF-TOKEN'] = token['token']
            data = json.dumps(payload).encode() if payload is not None else (b'' if method == 'POST' else None)
            req = urllib.request.Request(base + path, data=data, headers=headers, method=method)
            try:
                response = self.http.open(req, timeout=15)
            except urllib.error.HTTPError as error:
                response = error
            raw = response.read()
            expected = (expected,) if isinstance(expected, int) else expected
            assert response.status in expected, (method, path, response.status, expected)
            self.last_status = response.status
            checks += 1
            result = json.loads(raw) if raw else None
            return result, response.headers

    def verification_token(email):
        for _ in range(100):
            try:
                for name in os.listdir(outbox):
                    if not name.startswith('verification-'):
                        continue
                    entry = json.loads(Path(outbox, name).read_text())
                    if entry.get('email') == email and '/verify-email#token=' in entry.get('url', ''):
                        return entry['url'].split('#token=')[1]
            except (FileNotFoundError, json.JSONDecodeError):
                pass
            time.sleep(.1)
        raise AssertionError(f'No verification mail for {email}')

    def stop():
        if process and process.poll() is None:
            process.terminate()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()

    def start(limit=100, path=database):
        global process
        process = subprocess.Popen(
            [DOTNET, str(PROJECT / 'bin/Debug/net10.0/WebBlog.Api.dll')], cwd=PROJECT,
            env=dict(env, ConnectionStrings__BlogDatabase=f'Data Source={path};Pooling=False',
                     ASPNETCORE_ENVIRONMENT='Testing', ASPNETCORE_URLS=base, Auth__RequestsPerMinute=str(limit)),
            stdout=log, stderr=subprocess.STDOUT,
        )
        deadline = time.monotonic() + 30
        while time.monotonic() < deadline:
            if process.poll() is not None:
                raise AssertionError('API exited early.')
            try:
                with Client().http.open(base + '/api/posts', timeout=1) as response:
                    if response.status == 200:
                        return
            except (OSError, urllib.error.URLError):
                time.sleep(.1)
        raise AssertionError('API startup timed out.')

    with open(Path(temporary) / 'api.log', 'w+') as log:
        try:
            start()
            guest = Client()
            for status in ('live', 'ready'):
                assert guest.request('GET', '/api/health/' + status)[0]['status'] == status
            print('MIG-07 health PASS')
            listing, _ = guest.request('GET', '/api/posts')
            posts = listing['items']
            assert listing['totalItems'] == len(posts) == 9 and posts[0]['title'] == 'Legacy article'
            assert posts[0]['authorId'] == 17 and posts[0]['publishedAt'].endswith('Z')
            guest.request('GET', '/api/auth/me', expected=401)
            payload = dict(title='HTTP test', excerpt='Summary', content='<p>Content</p>', tags=[' Test ', 'SQLite'],
                           categoryId=1, status='Published')
            legacy_flow(Client, verification_token, database, start, stop, password, payload, posts[0], violations)
            guest.request('POST', '/api/posts', payload, expected=401)
            guest.request('POST', '/api/auth/register', {'email':'a@example.com','displayName':'A','password':password}, expected=400, csrf=False)
            guest.request('POST', '/api/auth/login', {'email':'a@example.com','password':password}, expected=400, csrf=False)
            for bad in ({}, {'email':'bad','displayName':'Bad User','password':password},
                        {'email':'a@example.com','displayName':'A','password':'short'},
                        {'email':'a@example.com','displayName':'A','password':'x'*129},
                        {'email':'a@example.com','displayName':'A','password':None}):
                guest.request('POST', '/api/auth/register', bad, expected=400)
            alice = Client()
            register_body, _ = alice.request('POST', '/api/auth/register',
                {'email':' Alice@example.com ', 'displayName':'Alice Đẹp', 'password':password}, expected=202)
            assert register_body['verificationRequired'] is True and register_body['resendAfterSeconds'] == 60
            assert not any(c.name == 'WebBlog.Auth' for c in alice.jar)  # P2: 202 không cấp phiên
            alice.request('GET', '/api/auth/me', expected=401)
            pending, _ = alice.request("POST", "/api/auth/login", dict(email="alice@example.com", password=password), expected=403)
            assert pending["code"] == "email_unconfirmed"
            proof = {'token': verification_token('Alice@example.com')}
            alice.request('POST', '/api/auth/verify-email', proof, expected=204)
            assert alice.request('POST', '/api/auth/verify-email', proof, expected=400)[0]['code'] == 'verification_invalid'
            user, headers = alice.request('POST', '/api/auth/login',
                {'email':'alice@example.com','password':password}, expected=200)
            assert set(user) == {'id','email','displayName','role','createdAt','emailConfirmed','hasPassword'}
            assert user['email'] == 'Alice@example.com' and user['displayName'] == 'Alice Đẹp'
            assert user['role'] == 'User' and user['emailConfirmed'] is True and user['hasPassword'] is True
            assert user['createdAt'].endswith('Z')
            assert 'no-store' in headers['Cache-Control']
            cookie = next(cookie for cookie in alice.jar if cookie.name == 'WebBlog.Auth')
            attributes = {key.lower(): value for key, value in cookie._rest.items()}
            assert 'httponly' in attributes and attributes['samesite'].lower() == 'strict'
            current, _ = alice.request('GET', '/api/auth/me')
            assert current == user
            # Duplicate registration theo contract: 409 dù email đã xác minh hay chưa.
            guest.request('POST', '/api/auth/register',
                {'email':'ALICE@EXAMPLE.COM','displayName':'Khác','password':password}, expected=409)
            wrong, _ = guest.request('POST', '/api/auth/login', {'email':'alice@example.com','password':'wrong password'}, expected=401)
            missing, _ = guest.request('POST', '/api/auth/login', {'email':'missing@example.com','password':'wrong password'}, expected=401)
            assert wrong["code"] == missing["code"] == "invalid_credentials"
            assert wrong['title'] == missing['title'] == 'Email hoặc mật khẩu không đúng.'
            with closing(sqlite3.connect(database)) as db:
                hashed, = db.execute('SELECT PasswordHash FROM Users WHERE Id=?', (user['id'],)).fetchone()
                assert hashed != password and len(hashed) > 60
                assert db.execute("SELECT count(*) FROM AuthSessions WHERE Id LIKE 'legacy-%'").fetchone()[0] == 0  # legacy session thu hồi một lần
            # Registration race: DB unique index is the final arbiter.
            def race(_):
                client = Client()
                result, _ = client.request('POST', '/api/auth/register',
                    {'email':'race@example.com','displayName':'Racer','password':password}, expected=(202,409,500))
                return 202 if result and result.get('verificationRequired') else 409
            with ThreadPoolExecutor(max_workers=2) as pool:
                assert sorted(pool.map(race, [0,1])) == [202,409]
            bob = Client()
            bob.request('POST', '/api/auth/register',
                {'email':'bob@example.com','displayName':'Bob Tốt','password':password}, expected=202)
            bob.request('POST', '/api/auth/verify-email', {'token': verification_token('bob@example.com')}, expected=204)
            other, _ = bob.request('POST', '/api/auth/login',
                {'email':'bob@example.com','password':password}, expected=200)
            created, headers = alice.request('POST', '/api/posts', {**payload,'author':'forged','authorId':other['id']}, expected=201)
            post_id = created['id']
            assert created['authorId'] == user['id'] and created['author'] == user['displayName']
            assert created['tags'] == ['Test', 'SQLite'] and headers['Location'].endswith(f'/api/posts/{post_id}')
            loaded, _ = guest.request('GET', f'/api/posts/{post_id}')
            # Khách thấy đúng bài vừa tạo nhưng không có quyền sửa, xóa.
            assert loaded == dict(created, canEdit=False, canDelete=False)
            listed = next(p for p in guest.request('GET', '/api/posts')[0]['items'] if p['id'] == post_id)
            assert listed.items() <= loaded.items() and 'content' not in listed
            versioned = {**payload, 'version': created['version']}
            bob.request('PUT', f'/api/posts/{post_id}', versioned, expected=403)
            bob.request('DELETE', f'/api/posts/{post_id}?version=1', expected=403)
            seed_id = next(p['id'] for p in posts if p['authorId'] is None)
            alice.request('PUT', f'/api/posts/{seed_id}', {**payload, 'version': 1}, expected=403)
            alice.request('POST', '/api/posts', payload, expected=400, csrf=False)
            alice.request('PUT', f'/api/posts/{post_id}', versioned, expected=400, csrf=False)
            alice.request('DELETE', f'/api/posts/{post_id}?version=1', expected=400, csrf=False)
            for bad in ({'title':' '}, {'title':'x'*201}, {'tags':None}, {'tags':[None]}, {'tags':['']}, {'tags':['x'*41]}, {'tags':[f'x{i}' for i in range(11)]}, {'tags':['Test',' test ']}):
                alice.request('POST', '/api/posts', {**payload, **bad}, expected=400)
            updated, _ = alice.request('PUT', f'/api/posts/{post_id}', {**versioned, 'title':'Updated', 'tags':['Changed']})
            alice.request('PUT', f'/api/posts/{post_id}', versioned, expected=409)  # Version cũ.
            alice.request('POST', '/api/posts', {**payload, 'title':'Draft only', 'status':'Draft'}, expected=201)
            assert all(p['title'] != 'Draft only' for p in guest.request('GET', '/api/posts')[0]['items'])
            assert updated['publishedAt'] == created['publishedAt']
            tags, _ = guest.request('GET', '/api/tags')
            assert {'name':'Changed','count':1} in tags['items']
            alice.request('PUT', '/api/posts/999999', versioned, expected=404)
            _, headers = guest.request('OPTIONS', '/api/auth/login', headers={
                'Origin':'http://localhost:5173','Access-Control-Request-Method':'POST','Access-Control-Request-Headers':'content-type,x-csrf-token'}, expected=204)
            assert headers['Access-Control-Allow-Origin'] == 'http://localhost:5173'
            assert headers['Access-Control-Allow-Credentials'] == 'true'
            _, headers = guest.request('OPTIONS', '/api/auth/login', headers={
                'Origin':'https://untrusted.example','Access-Control-Request-Method':'POST'}, expected=204)
            assert headers.get('Access-Control-Allow-Origin') is None
            # Old anonymous CSRF tokens must not authenticate writes under a new identity.
            old = Client()
            old_token, _ = old.request('GET', '/api/auth/csrf')
            old.request('POST', '/api/auth/login', {'email':'alice@example.com','password':password})
            old.request('POST', '/api/posts', payload, headers={'X-CSRF-TOKEN':old_token['token']}, csrf=False, expected=400)
            replay = Client()
            for saved_cookie in old.jar:
                replay.jar.set_cookie(copy.copy(saved_cookie))
            old.request('POST', '/api/auth/logout', expected=204)
            old.request('GET', '/api/auth/me', expected=401)
            replay.request('GET', '/api/auth/me', expected=401)  # Cookie replay after logout is revoked in DB.
            old.request('POST', '/api/auth/logout', expected=204)
            # Other devices keep their independent session; reload/restart preserve valid cookies.
            alice.request('GET', '/api/auth/me')
            stop()
            start()
            alice.request('GET', '/api/auth/me')
            loaded, _ = guest.request('GET', f'/api/posts/{post_id}')
            assert loaded['title'] == 'Updated'
            assert loaded['authorId'] == user['id']
            with closing(sqlite3.connect(database)) as db, db:
                db.execute("UPDATE AuthSessions SET ExpiresAt='2000-01-01 00:00:00' WHERE UserId=?", (other['id'],))
            bob.request('GET', '/api/auth/me', expected=401)
            bob.request("POST", "/api/auth/login", dict(email=other["email"], password=password))
            workflows(Client, verification_token, admin_email, password, alice, bob, other, post_id, payload, base, database, Path(outbox))
            changed_emails = [p.read_text() for p in Path(outbox).glob('password-changed-*.txt')]
            assert changed_emails.count(other['email']) == 1, 'Expected one Testing reset notification for Bob'
            alice.request('DELETE', f"/api/posts/{post_id}?version={updated['version']}", expected=204)
            guest.request('GET', f'/api/posts/{post_id}', expected=404)
            alice.request('DELETE', f'/api/posts/{post_id}?version=3', expected=404)
            tags, _ = guest.request('GET', '/api/tags')
            assert not any(tag['name']=='Changed' for tag in tags['items'])
            # A fresh limiter instance with a small configured budget exercises 429 deterministically.
            stop()
            start(limit=3)
            for _ in range(3):
                guest.request('POST', '/api/auth/login', {'email':'missing@example.com','password':password}, expected=401)
            guest.request('POST', '/api/auth/login', {'email':'missing@example.com','password':password}, expected=429)
        finally:
            stop()
    # Kiểm chứng idempotent và bảo toàn dữ liệu legacy sau một lần chạy lại migration.
    run('ef', 'database', 'update', '--project', str(PROJECT), '--no-build', env=env)
    with closing(sqlite3.connect(database)) as db:
        preserved = db.execute('SELECT Id, PasswordHash FROM Users WHERE Email=?',
                               ('Legacy@example.com',)).fetchone()
        assert preserved == (17, fixture_hash), 'Legacy ID or password hash changed'
        assert db.execute('SELECT DisplayName FROM Users WHERE Id=17').fetchone()[0] == 'Thành viên 17'
        assert db.execute('SELECT AuthorId FROM Posts WHERE Title=?', ('Legacy article',)).fetchone()[0] == 17
        assert db.execute('SELECT count(*) FROM AuthSessions WHERE Id=?', ('legacy-17',)).fetchone()[0] == 0
    print(f"Completed {checks} HTTP checks")
    if violations:
        raise AssertionError("; ".join(violations))
    print(f'PASS: {checks} HTTP requests checked; auth, hashing, duplicate/race, sessions, ownership, CSRF, CORS, rate limit, migration upgrade/idempotency and old data preservation.')
