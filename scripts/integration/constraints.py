"""Check SQLite enforcement, including the extended error and constraint name."""
import sqlite3

T = '2026-01-02 00:00:00'
EARLY = '2026-01-01 00:00:00'
LATE = '2026-01-03 00:00:00'


def cases():
    for table, col, size in [
        ('Roles', 'Code', 20), ('Roles', 'Description', 200),
        ('Users', 'Email', 254), ('Users', 'NormalizedEmail', 254),
        ('Users', 'DisplayName', 80), ('Users', 'Address', 255),
        ('Users', 'PhoneNumber', 20), ('AuthSessions', 'Id', 32),
        ('ExternalLogins', 'Provider', 50), ('ExternalLogins', 'Subject', 255),
        ('EmailVerifications', 'TokenHash', 64)
    ]:
        bad = ['x' * (size + 1)]
        if col not in ('Description', 'Address', 'PhoneNumber'):
            bad.append('x' if col == 'DisplayName' else '')
        yield table, col, 'Length', 'x' * size, bad
    for table, col in [('Users', 'EmailConfirmed'), ('Users', 'IsActive'), ('Roles', 'IsSystem')]:
        yield table, col, 'Bool', 1, [2]
    yield 'Users', 'BirthYear', 'Range', 1900, [1899]
    yield 'Users', 'Version', 'Positive', 1, [0, 1.5]
    yield 'Users', 'UpdatedAt', 'After_CreatedAt', T, [EARLY]
    yield 'EmailVerifications', 'ExpiresAt', 'After_CreatedAt', LATE, [T]
    yield 'EmailVerifications', 'UsedAt', 'Range', T, [EARLY, LATE]
    yield 'EmailVerifications', 'RevokedAt', 'Range', T, [EARLY]
    yield 'EmailVerifications', 'UsedAt', 'RevokedAt_MutuallyExclusive', None, [T]


def check_writes(db, label):
    assert not db.in_transaction
    db.execute('PRAGMA foreign_keys=ON')
    db.execute('SAVEPOINT probes')
    try:
        uid = db.execute("""INSERT INTO Users(Email,NormalizedEmail,DisplayName,SearchText,CreatedAt,
                             UpdatedAt,IsActive,EmailConfirmed,Version,RoleId)
                             VALUES('probe@example.test','PROBE@EXAMPLE.TEST','Probe','PROBE',?,?,1,0,1,1)""",
                         (T, T)).lastrowid
        db.execute("INSERT INTO AuthSessions(Id,UserId,ExpiresAt) VALUES('probe',?,?)", (uid, LATE))
        db.execute("INSERT INTO ExternalLogins(UserId,Provider,Subject,CreatedAt) VALUES(?,'Google','probe',?)",
                   (uid, T))
        db.execute("INSERT INTO EmailVerifications(UserId,TokenHash,CreatedAt,ExpiresAt) VALUES(?,'probe',?,?)",
                   (uid, T, LATE))
        db.execute("INSERT INTO Roles(Id,Code,Description,IsSystem) VALUES(99,'Probe','probe',0)")
        seen = set()
        for table, col, suffix, valid, invalid in cases():
            name = f'CK_{table}_{col}_{suffix}'
            where = {'Users': 'Id', 'Roles': 'Id'}.get(table, 'UserId')
            key = 99 if table == 'Roles' else uid
            db.execute('SAVEPOINT one_case')
            if suffix == 'RevokedAt_MutuallyExclusive':
                db.execute('UPDATE EmailVerifications SET RevokedAt=? WHERE UserId=?', (T, uid))
            query = f'UPDATE {table} SET {col}=? WHERE {where}=?'
            assert db.execute(query, (valid, key)).rowcount == 1, name
            for value in invalid:
                try:
                    db.execute(query, (value, key))
                except sqlite3.IntegrityError as error:
                    assert error.sqlite_errorcode == sqlite3.SQLITE_CONSTRAINT_CHECK, (name, error.sqlite_errorname)
                    assert str(error) == 'CHECK constraint failed: ' + name, (name, str(error))
                else:
                    raise AssertionError(f'{label} accepted invalid value for {name}')
            db.execute('ROLLBACK TO one_case')
            db.execute('RELEASE one_case')
            seen.add(name)
            print(label, name, 'valid OK, invalid SQLITE_CONSTRAINT_CHECK', len(invalid))
        assert len(seen) == 21
    finally:
        db.execute('ROLLBACK TO probes')
        db.execute('RELEASE probes')
