using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebBlog.Api.Modules.Blog.Contracts;
using WebBlog.Api.Modules.Blog.Services;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Blog.Controllers;

[ApiController]
public class CategoriesController(BlogQueryService queries, BlogWriteService writes) : ControllerBase
{
    [HttpGet("api/categories")]
    public async Task<ActionResult<PageResult<CategorySummaryDto>>> ListPublic(CancellationToken ct)
    {
        var query = BlogQueryService.ParseCategories(Request.Query, out var bad);
        if (query is null) return this.BadQueryResult(bad!);
        return Ok(await queries.QueryCategoriesAsync(query, adminMode: false, ct));
    }

    [HttpGet("api/admin/categories"), Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<PageResult<CategorySummaryDto>>> ListAdmin(CancellationToken ct)
    {
        var query = BlogQueryService.ParseCategories(Request.Query, out var bad);
        if (query is null) return this.BadQueryResult(bad!);
        Response.Headers.CacheControl = "private, no-store";
        return Ok(await queries.QueryCategoriesAsync(query, adminMode: true, ct));
    }

    [HttpPost("api/admin/categories"), Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
    public async Task<ActionResult<CategorySummaryDto>> Create(CategoryWriteRequest request, CancellationToken ct)
    {
        var result = await writes.CreateCategoryAsync(request, ct);
        if (!result.Succeeded) return this.ToActionResult(result.Failure!);
        return Created($"/api/categories/{result.Value!.Id}", result.Value);
    }

    [HttpPut("api/admin/categories/{id:int}"), Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
    public async Task<ActionResult<CategorySummaryDto>> Update(int id, CategoryWriteRequest request, CancellationToken ct)
    {
        var result = await writes.UpdateCategoryAsync(id, request, ct);
        return result.Succeeded ? Ok(result.Value) : this.ToActionResult(result.Failure!);
    }

    [HttpDelete("api/admin/categories/{id:int}"), Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
    public async Task<IActionResult> Delete(int id, [FromQuery] int? version, CancellationToken ct)
    {
        var result = await writes.DeleteCategoryAsync(id, version ?? 0, ct);
        return result.Succeeded ? NoContent() : this.ToActionResult(result.Failure!);
    }
}
