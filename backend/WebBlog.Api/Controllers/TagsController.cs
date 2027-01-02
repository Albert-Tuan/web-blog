using Microsoft.AspNetCore.Mvc;
using WebBlog.Api.Modules.Blog.Contracts;
using WebBlog.Api.Modules.Blog.Services;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Controllers;

[ApiController]
[Route("api/tags")]
public class TagsController(BlogQueryService queries) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PageResult<TagSummaryDto>>> GetAll(CancellationToken ct)
    {
        var query = BlogQueryService.ParseTags(Request.Query, out var bad);
        if (query is null) return this.BadQueryResult(bad!);
        return Ok(await queries.QueryTagsAsync(query, ct));
    }
}
