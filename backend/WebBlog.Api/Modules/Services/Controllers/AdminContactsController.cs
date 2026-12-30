using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Services;

/// <summary>Admin xem và xử lý liên hệ. Quyền Admin do policy của TV1 kiểm tra.</summary>
[ApiController]
[Route("api/admin/contacts")]
[Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AdminContactsController(ContactService contacts) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PageResult<ContactSummary>>> List([FromQuery] ContactQuery query, CancellationToken ct) =>
        Ok(await contacts.ListAsync(query, ct));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ContactDetail>> Get(int id, CancellationToken ct)
    {
        var contact = await contacts.FindAsync(id, ct);
        return contact is null ? Error(404, "not_found", "Không tìm thấy liên hệ.") : Ok(ContactDetail.From(contact));
    }

    [HttpPut("{id:int}/status")]
    public async Task<ActionResult<ContactDetail>> UpdateStatus(int id, UpdateContactStatusRequest request, CancellationToken ct)
    {
        var (result, contact) = await contacts.UpdateStatusAsync(id, request, ct);
        return result switch
        {
            ContactUpdateResult.Updated => Ok(ContactDetail.From(contact!)),
            ContactUpdateResult.NotFound => Error(404, "not_found", "Không tìm thấy liên hệ."),
            ContactUpdateResult.StaleVersion => Error(409, "stale_version", "Liên hệ đã được người khác cập nhật. Vui lòng tải lại."),
            _ => Error(409, "invalid_status_change", "Không thể chuyển sang trạng thái này."),
        };
    }

    private ObjectResult Error(int status, string code, string title) =>
        Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });
}
