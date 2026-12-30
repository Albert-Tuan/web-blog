using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebBlog.Api.Contracts;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Controllers;

[ApiController]
[Route("api/admin/roles")]
[Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AdminRolesController(BlogDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PageResult<RoleSummary>>> List(CancellationToken ct)
    {
        var query = AdminQueryService.ParseRole(Request.Query, out var bad);
        if (query is null) return Problem(statusCode: 400,
            title: $"Tham số '{bad!.Field}' không hợp lệ.",
            extensions: new Dictionary<string, object?> { ["code"] = "invalid_query" });
        return Ok(await AdminQueryService.RolesAsync(db, query, ct));
    }
}
