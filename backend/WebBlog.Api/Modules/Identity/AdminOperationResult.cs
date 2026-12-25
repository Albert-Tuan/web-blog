namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Lỗi miền của thao tác quản trị tài khoản. P1.5 trả kết quả miền; controller P4 mới map HTTP.
/// Mã dự kiến: SessionInvalid → 401 session_invalid, Forbidden → 403 forbidden,
/// NotFound → 404, StaleVersion → 409 stale_version, LastAdmin → 409 last_admin,
/// SelfAction → 409 self_action, DatabaseBusy → 503 database_busy, DatabaseLocked → 503 database_locked.
/// </summary>
public enum AdminOperationError
{
    SessionInvalid,
    Forbidden,
    NotFound,
    StaleVersion,
    LastAdmin,
    SelfAction,
    InvalidRole,
    DuplicateEmail,
    MailUnavailable,
    DatabaseBusy,
    DatabaseLocked
}

/// <summary>
/// Kết quả một thao tác quản trị. <see cref="Changed"/> là false khi request trùng trạng thái hiện có
/// (no-op): không tăng Version, không đổi UpdatedAt, không thu hồi phiên/token.
/// <see cref="UserVersion"/> là Version sau thao tác (null khi lỗi).
/// </summary>
public sealed record AdminOperationResult(bool Succeeded, AdminOperationError? Error, bool Changed, int? UserVersion)
{
    public static AdminOperationResult Ok(bool changed, int version) => new(true, null, changed, version);

    public static AdminOperationResult Fail(AdminOperationError error) => new(false, error, false, null);
}
