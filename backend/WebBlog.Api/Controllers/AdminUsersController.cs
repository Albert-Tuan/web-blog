using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Contracts;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Controllers;

/// <summary>
/// Quản trị tài khoản (P4). Mọi route dùng policy AdminOnly dựa trên CurrentActor đã xác minh
/// từ phiên DB; không tin callerId hay role từ request. Dữ liệu nhạy cảm không rời khỏi DTO.
/// </summary>
[ApiController]
[Route("api/admin")]
[Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AdminUsersController(AdminAccountService accounts, AdminWrites writes,
    BlogDbContext db) : ControllerBase
{
    [HttpGet("users")]
    public async Task<ActionResult<PageResult<AdminUserListItem>>> ListUsers(CancellationToken ct)
    {
        var query = AdminQueryService.ParseUser(Request.Query, onlyAdmin: false, out var bad);
        if (query is null) return BadQuery(bad!);
        return Ok(await AdminQueryService.UsersAsync(db, query, ct));
    }

    [HttpGet("admins")]
    public async Task<ActionResult<PageResult<AdminUserListItem>>> ListAdmins(CancellationToken ct)
    {
        var query = AdminQueryService.ParseUser(Request.Query, onlyAdmin: true, out var bad);
        if (query is null) return BadQuery(bad!);
        return Ok(await AdminQueryService.UsersAsync(db, query, ct));
    }

    [HttpGet("users/{id:int}")]
    public async Task<ActionResult<AdminUserDetail>> GetUser(int id, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id && u.DeletedAt == null, ct);
        if (user is null) return NotFound();
        var role = await db.Roles.AsNoTracking().Where(r => r.Id == user.RoleId).Select(r => r.Code)
            .SingleOrDefaultAsync(ct);
        return Ok(AdminUserDetail.From(user, role));
    }

    [HttpPost("admins")]
    public async Task<ActionResult<AdminUserDetail>> CreateAdmin(CreateAdminRequest request, CancellationToken ct)
    {
        var outcome = await writes.CreateAdminAsync(CallerId, CurrentSessionId,
            request.Email, request.DisplayName, request.Password, ct);
        if (!outcome.Succeeded) return MapDomainError(outcome.Error);
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == request.Email.Trim().ToUpperInvariant(), ct);
        if (!outcome.MailSent) Response.Headers.Append("X-Notification-Warning", "verification_mail_unavailable");
        return CreatedAtAction(nameof(GetUser), new { id = user.Id },
            AdminUserDetail.From(user, "Admin"));
    }

    [HttpPut("users/{id:int}")]
    public async Task<ActionResult<AdminUserDetail>> UpdateUser(int id, AdminUpdateUserRequest request, CancellationToken ct)
    {
        var failure = await writes.UpdateUserAsync(CallerId, CurrentSessionId, id,
            request.DisplayName, request.BirthYear, request.Address, request.PhoneNumber, request.Version, ct);
        if (failure is not null) return MapDomainError(failure.Error);
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == id, ct);
        var role = await db.Roles.AsNoTracking().Where(r => r.Id == user.RoleId).Select(r => r.Code)
            .SingleOrDefaultAsync(ct);
        return Ok(AdminUserDetail.From(user, role));
    }

    [HttpPut("users/{id:int}/active")]
    public async Task<ActionResult<AdminUserSummary>> SetActive(int id, SetActiveRequest request, CancellationToken ct)
    {
        var result = await accounts.SetActiveAsync(CallerId, CurrentSessionId, id,
            request.IsActive, request.Version, ct);
        if (!result.Succeeded) return MapDomainError(result.Error);
        var summary = await LoadSummaryAsync(id, ct);
        return summary is null ? NotFound() : Ok(summary);
    }

    [HttpPut("users/{id:int}/role")]
    public async Task<ActionResult<AdminUserSummary>> SetRole(int id, SetRoleRequest request, CancellationToken ct)
    {
        var roleCode = request.Role.Trim();
        if (roleCode is not ("User" or "Admin"))
            return CodeProblem(400, "invalid_role", "Vai trò không hợp lệ.");
        var result = await accounts.SetRoleAsync(CallerId, CurrentSessionId, id, roleCode, request.Version, ct);
        if (!result.Succeeded) return MapDomainError(result.Error);
        var summary = await LoadSummaryAsync(id, ct);
        return summary is null ? NotFound() : Ok(summary);
    }

    [HttpPut("admins/{id:int}/password")]
    public async Task<IActionResult> ResetAdminPassword(int id, ResetAdminPasswordRequest request, CancellationToken ct)
    {
        var outcome = await writes.ResetAdminPasswordAsync(CallerId, CurrentSessionId, id,
            request.NewPassword, request.Version, ct);
        if (!outcome.Succeeded) return MapDomainError(outcome.Error);
        if (outcome.NotificationSent) return NoContent();
        // Ngoại lệ contract đã duyệt: mật khẩu và phiên đã commit, chỉ email thông báo lỗi.
        return Ok(new
        {
            passwordChanged = outcome.PasswordChanged,
            notificationSent = outcome.NotificationSent,
            warning = "password_changed_mail_unavailable"
        });
    }

    [HttpDelete("users/{id:int}")]
    public async Task<IActionResult> DeleteUser(int id, [FromQuery] int version, CancellationToken ct)
    {
        if (version < 1) return BadQuery(new AdminQueryService.BadQuery("version"));
        var result = await accounts.SoftDeleteAsync(CallerId, CurrentSessionId, id, version, ct);
        return result.Succeeded ? NoContent() : MapDomainError(result.Error);
    }

    /// <summary>Trả lại callerId thật từ principal đã được SessionValidator xác minh.</summary>
    private int CallerId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string? CurrentSessionId => User.FindFirstValue("session_id");

    private async Task<AdminUserSummary?> LoadSummaryAsync(int id, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return null;
        var role = await db.Roles.AsNoTracking().Where(r => r.Id == user.RoleId).Select(r => r.Code)
            .SingleOrDefaultAsync(ct);
        return new AdminUserSummary(user.Id, user.DisplayName, user.Email, role,
            user.IsActive, user.EmailConfirmed, user.Version, user.UpdatedAt);
    }

    private ActionResult BadQuery(AdminQueryService.BadQuery bad) =>
        Problem(statusCode: 400, title: $"Tham số '{bad.Field}' không hợp lệ.",
            extensions: new Dictionary<string, object?> { ["code"] = "invalid_query" });

    private static ActionResult MapDomainError(AdminOperationError? error) => error switch
    {
        AdminOperationError.SessionInvalid => CodeProblem(401, "session_invalid", "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại."),
        AdminOperationError.Forbidden => CodeProblem(403, "forbidden", "Bạn không có quyền thực hiện thao tác này."),
        AdminOperationError.NotFound => CodeProblem(404, "not_found", "Không tìm thấy tài khoản."),
        AdminOperationError.StaleVersion => CodeProblem(409, "stale_version", "Dữ liệu đã thay đổi ở nơi khác. Vui lòng tải lại."),
        AdminOperationError.LastAdmin => CodeProblem(409, "last_admin", "Không thể vô hiệu hóa Admin cuối cùng."),
        AdminOperationError.SelfAction => CodeProblem(409, "self_action", "Không thể tự thao tác trên chính tài khoản của mình."),
        AdminOperationError.InvalidRole => CodeProblem(400, "invalid_role", "Vai trò không hợp lệ."),
        AdminOperationError.DuplicateEmail => CodeProblem(409, "duplicate_email", "Email đã được đăng ký."),
        AdminOperationError.MailUnavailable => CodeProblem(503, "mail_unavailable", "Không gửi được email. Vui lòng thử lại sau."),
        AdminOperationError.DatabaseBusy => CodeProblem(503, "database_busy", "Cơ sở dữ liệu đang bận. Vui lòng thử lại."),
        AdminOperationError.DatabaseLocked => CodeProblem(503, "database_locked", "Cơ sở dữ liệu đang khóa. Vui lòng thử lại."),
        _ => CodeProblem(500, "operation_failed", "Thao tác không thành công.")
    };

    private static ActionResult CodeProblem(int status, string code, string title) =>
        new ObjectResult(new ProblemDetails
        {
            Status = status, Title = title, Extensions = { ["code"] = code }
        }) { StatusCode = status };
}
