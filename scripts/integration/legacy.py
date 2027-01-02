"""Legacy upgrade and a separately labelled control when migration blocks verification."""
from contextlib import closing
from pathlib import Path
import sqlite3
import subprocess


def legacy_hash(dotnet, temporary, password):
    target = Path(temporary, 'fixture.hash')
    subprocess.run([dotnet, 'run', '--file', str(Path(__file__).with_name('LegacyHash.cs')), '--', str(target)],
                   input=password, text=True, check=True, timeout=120)
    return target.read_text()


def legacy_flow(client, token, database, start, stop, password, payload, article, violations):
    email = 'Legacy@example.com'
    path = f"/api/posts/{article['id']}"
    detail = client().request('GET', path)[0]
    assert article.items() <= detail.items() and article['authorId'] == 17
    assert detail['author'] == 'Thành viên 17'  # QA-04: không lộ email tác giả cũ.
    login = dict(email=email, password=password)
    user = client()
    result, _ = user.request('POST', '/api/auth/login', login, expected=(200, 403))
    control = user.last_status == 200
    if not control:
        assert result['code'] == 'email_unconfirmed'
    if control:
        assert result.get('id') == 17 and result['emailConfirmed'] is True
        violations.append('REL-02 step 6: HTTP 200 instead of 403 email_unconfirmed')
        stop()
        clone = database + '.control'
        with closing(sqlite3.connect(database)) as source, closing(sqlite3.connect(clone)) as db:
            source.backup(db)
            with db:
                db.execute('UPDATE Users SET EmailConfirmed=0 WHERE Id=17')
                db.execute('DELETE FROM AuthSessions WHERE UserId=17')
        start(path=clone)
        user = client()
        denied, _ = user.request('POST', '/api/auth/login', login, expected=403)
        assert denied['code'] == 'email_unconfirmed'
    active_db = clone if control else database
    with closing(sqlite3.connect(active_db)) as db:
        assert db.execute('SELECT Id, EmailConfirmed FROM Users WHERE Email=?', (email,)).fetchone() == (17, 0)
    sent, _ = user.request('POST', '/api/auth/resend-verification', dict(email=email), expected=202)
    assert sent == dict(verificationRequired=True, resendAfterSeconds=60)
    user.request('POST', '/api/auth/verify-email', dict(token=token(email)), expected=204)
    with closing(sqlite3.connect(active_db)) as db:
        assert db.execute('SELECT Id, EmailConfirmed FROM Users WHERE Email=?', (email,)).fetchone() == (17, 1)
    current, _ = user.request('POST', '/api/auth/login', login)
    assert current['id'] == 17 and current['emailConfirmed'] is True
    profile, _ = user.request('GET', '/api/me/profile')
    assert profile['email'] == email and profile['displayName'] == 'Thành viên 17'
    # Chủ bài thấy thêm quyền sửa, xóa; phần còn lại giữ nguyên.
    assert user.request('GET', path)[0] == dict(detail, canEdit=True, canDelete=True)
    new, _ = user.request('POST', '/api/posts', payload, expected=201)
    assert new['authorId'] == 17 and new['author'] == profile['displayName']
    user.request('DELETE', f"/api/posts/{new['id']}?version={new['version']}", expected=204)
    user.request('POST', '/api/auth/logout', expected=204)
    print('REL-02 steps 6-12 PASS on', 'CONTROL COPY ONLY' if control else 'actual upgrade')
    if control:
        stop()
        start()
