"""Exercise the official SQLite migration chain on disposable files."""
from contextlib import closing
from .constraints import check_writes
import re
import sqlite3


def snapshot(db):
    tables = ('Users', 'Posts', 'AuthSessions', 'Roles', 'ExternalLogins',
              'EmailVerifications', '__EFMigrationsHistory')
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
    model = (migrations / 'BlogDbContextModelSnapshot.cs').read_text()
    checks = re.findall(r'HasCheckConstraint\("([^"]+)", "(.*)"\);', model)
    assert len(checks) == 21
    for name, expression in checks:
        sql = expression.replace('\\"', '"')
        assert f'CONSTRAINT "{name}" CHECK ({sql})' in ddl, name
    for table, columns in {
        'Users': ['!NormalizedEmail', 'RoleId'], 'Roles': ['!Code'],
        'Posts': ['AuthorId', 'PublishedAt'], 'AuthSessions': ['UserId', 'ExpiresAt'],
        'ExternalLogins': ['!Provider,Subject', '!UserId,Provider'],
        'EmailVerifications': ['!TokenHash', 'UserId', 'ExpiresAt']
    }.items():
        indexes = {tuple(c[2] for c in db.execute(f'PRAGMA index_info("{row[1]}")')): bool(row[2])
                   for row in db.execute(f'PRAGMA index_list("{table}")')}
        for spec in columns:
            assert indexes.get(tuple(spec.lstrip('!').split(','))) == spec.startswith('!'), (table, spec)
        if table != 'Roles':
            target = ('Roles', 'RoleId') if table == 'Users' else ('Users', 'AuthorId' if table == 'Posts' else 'UserId')
            assert [row[2:5] for row in db.execute(f'PRAGMA foreign_key_list("{table}")')] == [(*target, 'Id')], table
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
        articles = db.execute('SELECT * FROM Posts ORDER BY Id').fetchall()
    task('migrate', database)
    with closing(sqlite3.connect(database)) as db:
        schema(db, project)
        check_writes(db, 'upgrade')
        assert db.execute(users).fetchall() == original, 'Legacy user data changed'
        assert db.execute('SELECT * FROM Posts ORDER BY Id').fetchall() == articles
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
        for name in ('backfill', 'migrate', 'backfill'):
            task(name, database)
            assert snapshot(db) == expected, f'Unexpected data after {name}'
            schema(db, project)
    print('MIG-02,04,05,06 PASS')
    return violations
