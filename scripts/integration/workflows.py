"""Business checks against the same upgraded Kestrel instance."""
from contextlib import closing
from pathlib import Path
import sqlite3
import os
import subprocess


def workflows(client, token, admin_email, password, alice, bob, other, post_id, payload, base, database, outbox):
    profile = '/api/me/profile'
    before, _ = alice.request('GET', profile)
    assert all(before[k] is None for k in ('birthYear', 'address', 'phoneNumber'))
    fields = dict(displayName='Alice Mới', address='Hà Nội', birthYear=2001, phoneNumber='+84901234567')
    after, _ = alice.request('PUT', profile, dict(fields, version=before['version']))
    assert after['version'] == before['version'] + 1
    assert all(after[key].endswith("Z") for key in ("createdAt", "updatedAt"))
    assert fields.items() <= after.items()
    new, _ = alice.request('POST', '/api/posts', payload, expected=201)
    assert new['author'] == fields['displayName'] and new['authorId'] == before['id']
    posts = alice.request('GET', '/api/posts')[0]['items']
    assert before['displayName'] != fields['displayName']
    for pid, name in [(post_id, before['displayName']), (new['id'], fields['displayName'])]:
        detail, _ = alice.request('GET', f'/api/posts/{pid}')
        listed = next(post for post in posts if post['id'] == pid)
        assert listed.items() <= detail.items() and detail['canReadFull'] is True
        assert detail['authorId'] == before['id'] and detail['author'] == name != before['email']
        bob.request('PUT', f'/api/posts/{pid}', dict(payload, version=detail['version']), expected=403)
    print('REL-04 snapshot and ownership PASS')
    alice.request('DELETE', f"/api/posts/{new['id']}?version={new['version']}", expected=204)
    alice.request('POST', '/api/auth/logout', expected=204)
    alice.request('GET', '/api/auth/me', expected=401)
    login = dict(email=before['email'], password=password)
    alice.request('POST', '/api/auth/login', login)
    assert alice.request('GET', profile)[0] == after
    login['password'] += ' changed'
    alice.request('PUT', '/api/me/password', dict(currentPassword=password, newPassword=login['password']), expected=204)
    assert alice.request('GET', '/api/auth/me', expected=401)[0]['code'] == 'session_invalid'
    assert alice.request('POST', '/api/auth/login', login)[0]['displayName'] == fields['displayName']

    admin = client()
    admin.request('POST', '/api/auth/verify-email', dict(token=token(admin_email)), expected=204)
    root, _ = admin.request('POST', '/api/auth/admin-login', dict(email=admin_email, password=password))
    assert root['role'] == 'Admin'
    users = '/api/admin/users'
    path = f"{users}/{other['id']}"
    detail, _ = admin.request('GET', path)
    assert detail['email'] == other['email']
    updated, _ = admin.request('PUT', path, dict(fields, displayName='Bob Audit', version=detail['version']))
    assert updated['version'] == detail['version'] + 1
    assert admin.request('GET', path)[0]['displayName'] == 'Bob Audit'

    defaults, _ = admin.request('GET', '/api/admin/roles')
    assert [row['code'] for row in defaults['items']] == ['Admin', 'User']

    def counts(user_count, admin_count):
        roles, _ = admin.request('GET', '/api/admin/roles?sortBy=memberCount&sortOrder=desc')
        assert [(r['code'], r['memberCount']) for r in roles['items']] == [
            ('User', user_count), ('Admin', admin_count)]
        page, _ = admin.request('GET', users + '?sortBy=email&sortOrder=asc')
        assert page['totalItems'] == len(page['items']) == user_count + admin_count
        emails = [r['email'] for r in page['items']]
        assert emails == sorted(emails)
        assert admin.request('GET', users + '?page=2&pageSize=1&sortBy=email&sortOrder=asc')[0]['items'] == page['items'][1:2]
        assert admin.request('GET', '/api/admin/admins')[0]['totalItems'] == admin_count

    credentials = dict(email=other['email'], password=password)
    locked, _ = admin.request('PUT', path + '/active', dict(isActive=False, version=updated['version']))
    assert not locked['isActive']
    assert set(locked) == {"id", "displayName", "email", "role", "isActive", "emailConfirmed", "version", "updatedAt"}
    assert locked["updatedAt"].endswith("Z")
    assert bob.request('GET', '/api/auth/me', expected=401)[0]['code'] == 'session_invalid'
    assert bob.request('POST', '/api/auth/login', credentials, expected=401)[0]['code'] == 'invalid_credentials'
    filtered, _ = admin.request('GET', users + '?search=Audit&isActive=false&role=User')
    assert [u['id'] for u in filtered['items']] == [other['id']]
    counts(5, 1)  # Two legacy users, Alice, Bob and one pending registration.
    active, _ = admin.request('PUT', path + '/active', dict(isActive=True, version=locked['version']))
    assert active['isActive']
    assert bob.request('POST', '/api/auth/login', credentials)[0]['role'] == 'User'
    promoted, _ = admin.request('PUT', path + '/role', dict(role='Admin', version=active['version']))
    assert promoted['role'] == 'Admin'
    bob.request('GET', '/api/auth/me', expected=401)
    assert bob.request('POST', '/api/auth/admin-login', credentials)[0]['role'] == 'Admin'
    assert bob.request('GET', '/api/auth/me')[0]['role'] == 'Admin'
    counts(4, 2)
    if os.getenv('AUDIT_UI') == '1':
        subprocess.run(['node', str(Path(__file__).with_name('role.mjs')), base],
                       input=password, text=True, timeout=60, check=True)
    # Reset an admin with a live session, then verify the resulting account state.
    bob.request('GET', '/api/auth/me')
    credentials['password'] += ' reset'
    admin.request('PUT', f"/api/admin/admins/{other['id']}/password",
                  dict(newPassword=credentials['password'], version=promoted['version']), expected=204)
    bob.request('GET', '/api/auth/me', expected=401)
    assert bob.request('POST', '/api/auth/admin-login', credentials)[0]['id'] == other['id']
    changed, _ = admin.request('GET', path)
    assert changed['version'] == promoted['version'] + 1
    admin.request('DELETE', f"{path}?version={changed['version']}", expected=204)
    admin.request('GET', path, expected=404)
    bob.request('GET', '/api/auth/me', expected=401)
    counts(4, 1)

    services(client, admin, alice)
    admin_delivery(client, admin, token, password, database, outbox)


def services(client, admin, member):
    """Các bảng của Services hoạt động trên database đã nâng cấp."""
    guest = client()
    form = dict(name='Khách', email='khach@example.test', subject='Góp ý', message='Nội dung góp ý đủ dài.')
    sent, _ = guest.request('POST', '/api/contacts', form, expected=201)
    contacts, _ = admin.request('GET', '/api/admin/contacts')
    assert [c['id'] for c in contacts['items']] == [sent['id']]
    plan, _ = guest.request('GET', '/api/premium/plan')
    assert (plan['code'], plan['priceVnd'], plan['durationDays']) == ('DD30', 29000, 30)
    member.request('GET', '/api/me/premium')
    assert member.request('GET', '/api/me/payments')[0]['totalItems'] == 0
    admin.request('GET', '/api/admin/dashboard')
    member.request('GET', '/api/admin/dashboard', expected=403)
    print('Services PASS')


def admin_delivery(client, admin, token, password, database, outbox):
    """Exercise both delivery outcomes using only the disposable Testing sender."""
    email = 'created-admin@example.test'
    admins = '/api/admin/admins'
    create = dict(email=email, displayName='Created Admin', password=password)
    created, headers = admin.request('POST', admins, create, expected=201)
    assert created['role'] == 'Admin' and created['emailConfirmed'] is False
    assert headers.get('X-Notification-Warning') is None
    uid = created['id']

    def pending(user_id):
        with closing(sqlite3.connect(database)) as db:
            return db.execute("""SELECT count(*) FROM EmailVerifications
                                 WHERE UserId=? AND UsedAt IS NULL AND RevokedAt IS NULL""",
                              (user_id,)).fetchone()[0]

    assert pending(uid) == 1
    target = client()
    target.request('POST', '/api/auth/verify-email', dict(token=token(email)), expected=204)
    assert pending(uid) == 0
    login = '/api/auth/admin-login'
    assert target.request('POST', login, dict(email=email, password=password))[0]['id'] == uid
    path = f'/api/admin/users/{uid}'
    before = admin.request('GET', path)[0]
    replacement = password + ' notification'
    # A file in place of the temporary directory makes Directory.CreateDirectory fail.
    saved = outbox.with_name('saved-outbox')
    outbox.rename(saved)
    try:
        outbox.touch(exist_ok=False)
        result, _ = admin.request('PUT', f'{admins}/{uid}/password',
                                  dict(newPassword=replacement, version=before['version']), expected=200)
        assert result == dict(passwordChanged=True, notificationSent=False,
                              warning='password_changed_mail_unavailable')
        waiting, warning = admin.request('POST', admins, dict(create, email='pending-admin@example.test'),
                                         expected=201)
        assert warning.get('X-Notification-Warning') == 'verification_mail_unavailable'
        assert waiting['emailConfirmed'] is False and pending(waiting['id']) == 1
    finally:
        outbox.unlink(missing_ok=True)
        saved.rename(outbox)
    # Password already committed. Re-read state and sign in, without repeating the PUT.
    target.request('GET', '/api/auth/me', expected=401)
    assert admin.request('GET', path)[0]['version'] == before['version'] + 1
    assert target.request('POST', login, dict(email=email, password=replacement))[0]['id'] == uid
    print('Admin verification and committed reset with notification failure PASS')
