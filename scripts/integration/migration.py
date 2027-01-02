"""Exercise the official SQLite migration chain on disposable files."""
from contextlib import closing
from .constraints import check_writes
import json
import re
import sqlite3


def snapshot(db):
    tables = ('Users', 'Posts', 'AuthSessions', 'Roles', 'ExternalLogins',
              'EmailVerifications', 'Categories', 'Tags', 'PostTags', 'Comments', 'Contacts',
              'PremiumPlans', 'Payments', 'Subscriptions', '__EFMigrationsHistory')
    return {name: db.execute(f'SELECT * FROM "{name}" ORDER BY 1').fetchall()
            for name in tables}


def schema(db, project):
    assert not db.execute('PRAGMA foreign_key_check').fetchall()
    assert db.execute('PRAGMA integrity_check').fetchall() == [('ok',)]
    assert db.execute('SELECT Id,Code,IsSystem FROM Roles ORDER BY Id').fetchall() == [
        (1, 'User', 1), (2, 'Admin', 1)]
    assert db.execute('SELECT count(*) FROM Posts WHERE AuthorId IS NULL').fetchone() == (8,)
    migrations = project / 'Migrations'
    expected = sorted(p.stem for p in migrations.glob('[0-9]*.cs') if not p.name.endswith('.Designer.cs'))
    assert [r[0] for r in db.execute('SELECT MigrationId FROM __EFMigrationsHistory ORDER BY 1')] == expected
    ddl = '\n'.join(row[0] for row in db.execute("SELECT sql FROM sqlite_master WHERE type='table'"))
    model = (migrations / 'BlogDbContextModelSnapshot.cs').read_text(encoding='utf-8')
    checks = re.findall(r'HasCheckConstraint\("([^"]+)", "(.*)"\);', model)
    assert len(checks) == 57
    for name, expression in checks:
        sql = expression.replace('\\"', '"')
        assert f'CONSTRAINT "{name}" CHECK ({sql})' in ddl, name
    for table, columns in {
        'Users': ['!NormalizedEmail', 'RoleId'], 'Roles': ['!Code'],
        'Posts': ['Status,PublishedAt,Id', 'AuthorId,UpdatedAt', 'CategoryId'],
        'AuthSessions': ['UserId', 'ExpiresAt'],
        'ExternalLogins': ['!Provider,Subject', '!UserId,Provider'],
        'EmailVerifications': ['!TokenHash', 'UserId', 'ExpiresAt'],
        'Categories': ['!NormalizedName'], 'Tags': ['!NormalizedName'],
        'PostTags': ['!PostId,Position', 'TagId,PostId'],
        'Comments': ['PostId,CreatedAt,Id', 'UserId'], 'PremiumPlans': ['!Code'],
        'Payments': ['!OrderRef', '!UserId,ClientRequestId', 'UserId,CreatedAt', 'PlanId', '!Provider,ProviderTxnId'],
        'Subscriptions': ['!PaymentId']
    }.items():
        indexes = {tuple(c[2] for c in db.execute(f'PRAGMA index_info("{row[1]}")')): bool(row[2])
                   for row in db.execute(f'PRAGMA index_list("{table}")')}
        for spec in columns:
            assert indexes.get(tuple(spec.lstrip('!').split(','))) == spec.startswith('!'), (table, spec)
    for table, targets in {
        'Users': ['Roles.RoleId RESTRICT'], 'AuthSessions': ['Users.UserId CASCADE'],
        'ExternalLogins': ['Users.UserId CASCADE'], 'EmailVerifications': ['Users.UserId CASCADE'],
        'Posts': ['Categories.CategoryId RESTRICT', 'Users.AuthorId SET NULL'],
        'PostTags': ['Posts.PostId CASCADE', 'Tags.TagId RESTRICT'],
        'Comments': ['Posts.PostId RESTRICT', 'Users.UserId RESTRICT'],
        'Payments': ['PremiumPlans.PlanId RESTRICT', 'Users.UserId RESTRICT'],
        'Subscriptions': ['Payments.PaymentId RESTRICT'],
        'Roles': [], 'Categories': [], 'Tags': [], 'Contacts': [], 'PremiumPlans': [],
    }.items():
        rows = db.execute(f'PRAGMA foreign_key_list("{table}")').fetchall()
        assert sorted(f'{r[2]}.{r[3]} {r[6]}' for r in rows) == targets, (table, rows)
    assert db.execute('SELECT Id,Name FROM Categories').fetchall() == [(1, 'Chưa phân loại')]
    assert db.execute('SELECT Code,PriceVnd,DurationDays FROM PremiumPlans').fetchall() == [('DD30', 29000, 30)]
    assert next(row[3] for row in db.execute('PRAGMA table_info(Users)') if row[1] == 'PasswordHash') == 0


def audit(project, database, env, run, fixture_hash):
    def task(name, path):
        run(str(project / 'bin/Debug/net10.0/WebBlog.Api.dll'), '--task', name,
            env=dict(env, ConnectionStrings__BlogDatabase=f'Data Source={path};Pooling=False'))

    fresh = database + '.fresh'
    task('migrate', fresh)
    with closing(sqlite3.connect(fresh)) as db:
        schema(db, project)
        check_writes(db, 'fresh')
        assert not snapshot(db)['Users']
    print('MIG-01 PASS')
    with closing(sqlite3.connect(database)) as db, db:
        for uid, email in [(17, 'Legacy@example.com'), (308, 'second@example.test')]:
            db.execute('INSERT INTO Users(Id,Email,NormalizedEmail,PasswordHash,CreatedAt) VALUES(?,?,?,?,?)',
                       (uid, email, email.upper(), fixture_hash, '2025-01-01 00:00:00'))
            db.execute("INSERT INTO AuthSessions(Id,UserId,ExpiresAt) VALUES(?,?,'2099-01-01 00:00:00')",
                       (f'legacy-{uid}', uid))
        db.execute("""INSERT INTO Posts(Title,Excerpt,Content,Author,PublishedAt,Tags,AuthorId)
                      VALUES('Legacy article','Keep me','<p>Old data</p>','Legacy@example.com','2025-01-01 00:00:00','["Legacy"]',17)""")
        users = 'SELECT Id,Email,NormalizedEmail,PasswordHash,CreatedAt FROM Users ORDER BY Id'
        original = db.execute(users).fetchall()
        assert len(original) == 2 and original[0][3] == fixture_hash
        core = 'SELECT Id,Title,Excerpt,Content,Author,AuthorId,PublishedAt FROM Posts ORDER BY Id'
        articles = db.execute(core).fetchall()
        tags = {pid: json.loads(names) for pid, names in db.execute('SELECT Id,Tags FROM Posts')}
    task('migrate', database)
    with closing(sqlite3.connect(database)) as db:
        schema(db, project)
        check_writes(db, 'upgrade')
        assert db.execute(users).fetchall() == original, 'Legacy user data changed'
        assert db.execute(core).fetchall() == articles
        assert db.execute('''SELECT count(*) FROM Posts WHERE Status='Published' AND CategoryId=1 AND IsPremium=0
                             AND Version=1 AND UpdatedAt=PublishedAt AND DeletedAt IS NULL''').fetchone() == (9,)
        assert {p: json.loads(t) for p, t in db.execute('SELECT PostId,TagsJson FROM __LegacyPostTags')} == tags
        assert not snapshot(db)['AuthSessions']
        violations = []
        for uid, confirmed, search in db.execute("SELECT Id, EmailConfirmed, SearchText FROM Users"):
            if confirmed != 0:
                violations.append(f"MIG-03 user {uid}: EmailConfirmed={confirmed}, expected 0")
            if search != "":
                violations.append(f"MIG-03 user {uid}: expected empty SearchText before backfill")
        for uid, email, _, _, created in original:
            assert db.execute("""SELECT DisplayName,UpdatedAt,Version,RoleId,IsActive,DeletedAt
                                 FROM Users WHERE Id=?""", (uid,)).fetchone() == (
                                     f'Thành viên {uid}', created, 1, 1, 1, None), uid
            db.execute('UPDATE Users SET SearchText=? WHERE Id=?', (f'Thành viên {uid} {email}'.upper(), uid))
        expected = snapshot(db)
        db.rollback()  # Build an independent oracle without persisting the expected search keys.
        task('backfill', database)
        after = snapshot(db)
        for name in set(expected) - {'Posts', 'Tags', 'PostTags'}:
            assert after[name] == expected[name], f'Unexpected {name} after backfill'
        # Bài cũ giữ nguyên, trừ khoảng trắng hai đầu nội dung và tác giả là email (QA-04).
        public = [(*a[:3], a[3].strip(), 'Thành viên 17' if '@' in a[4] else a[4], *a[5:]) for a in articles]
        assert db.execute(core).fetchall() == public
        assert db.execute("SELECT count(*) FROM Posts WHERE SearchTitle='' OR SearchContent=''").fetchone() == (0,)
        linked = {}
        for pid, name in db.execute('''SELECT p.PostId,t.Name FROM PostTags p JOIN Tags t ON t.Id=p.TagId
                                       ORDER BY p.PostId,p.Position'''):
            linked.setdefault(pid, []).append(name)
        assert linked == tags, 'Legacy tags changed'
        for name in ('migrate', 'backfill'):
            task(name, database)
            assert snapshot(db) == after, f'Unexpected data after repeated {name}'
            schema(db, project)
    print('MIG-02,04,05,06 PASS')
    return violations
