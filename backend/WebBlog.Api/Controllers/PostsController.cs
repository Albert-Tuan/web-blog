using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebBlog.Api.Contracts;
using WebBlog.Api.Modules.Blog.Contracts;
using WebBlog.Api.Modules.Blog.Services;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Controllers;

[ApiController]
public class PostsController(
    ICurrentActor currentActor,
    BlogQueryService queries,
    BlogWriteService writes) : ControllerBase
{
    [HttpGet("api/posts")]
    public async Task<ActionResult<PageResult<PostCardResponse>>> GetAll(CancellationToken ct)
    {
        var query = BlogQueryService.ParsePosts(Request.Query, allowStatus: false, out var bad);
        if (query is null) return this.BadQueryResult(bad!);

        var actor = currentActor.Value;
        if (actor.Id is not null)
            Response.Headers.CacheControl = "private, no-store";

        var result = await queries.QueryPublicPostsAsync(query, actor, ct);
        return result.Succeeded ? Ok(result.Value) : this.ToActionResult(result.Failure!);
    }

    [HttpGet("api/posts/{id:int}")]
    public async Task<ActionResult<PostResponse>> GetById(int id, CancellationToken ct)
    {
        var actor = currentActor.Value;
        var result = await queries.GetPublicPostDetailAsync(id, actor, ct);
        if (!result.Succeeded) return this.ToActionResult(result.Failure!);

        if (actor.Id is not null || result.Value!.IsPremium)
            Response.Headers.CacheControl = "private, no-store";

        return Ok(result.Value);
    }

    [HttpGet("api/me/posts"), Authorize]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<PageResult<PostCardResponse>>> GetMine(CancellationToken ct)
    {
        var query = BlogQueryService.ParsePosts(Request.Query, allowStatus: true, out var bad);
        if (query is null) return this.BadQueryResult(bad!);

        Response.Headers.CacheControl = "private, no-store";
        return Ok(await queries.QueryScopedPostsAsync(query, currentActor.Value, adminContext: false, ct));
    }

    [HttpGet("api/me/posts/{id:int}"), Authorize]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<PostResponse>> GetMyById(int id, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        var post = await queries.GetPostDetailAsync(id, currentActor.Value, myScope: true, adminScope: false, ct);
        return post is null ? NotFound() : Ok(post);
    }

    [HttpPost("api/posts"), Authorize]
    public async Task<ActionResult<PostResponse>> Create(PostRequest request, CancellationToken ct)
    {
        var result = await writes.CreatePostAsync(request, currentActor.Value, ct);
        if (!result.Succeeded) return this.ToActionResult(result.Failure!);
        return CreatedAtAction(nameof(GetById), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("api/posts/{id:int}"), Authorize]
    public async Task<ActionResult<PostResponse>> Update(int id, PostRequest request, CancellationToken ct)
    {
        var result = await writes.UpdatePostAsync(id, request, currentActor.Value, adminContext: false, ct);
        return result.Succeeded ? Ok(result.Value) : this.ToActionResult(result.Failure!);
    }

    [HttpDelete("api/posts/{id:int}"), Authorize]
    public async Task<IActionResult> Delete(int id, [FromQuery] int? version, CancellationToken ct)
    {
        var result = await writes.DeletePostAsync(id, version ?? 0, currentActor.Value, adminContext: false, ct);
        return result.Succeeded ? NoContent() : this.ToActionResult(result.Failure!);
    }

    [HttpGet("api/admin/posts"), Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<PageResult<PostCardResponse>>> AdminList(CancellationToken ct)
    {
        var query = BlogQueryService.ParsePosts(Request.Query, allowStatus: true, out var bad);
        if (query is null) return this.BadQueryResult(bad!);

        Response.Headers.CacheControl = "private, no-store";
        return Ok(await queries.QueryScopedPostsAsync(query, currentActor.Value, adminContext: true, ct));
    }

    [HttpGet("api/admin/posts/{id:int}"), Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<PostResponse>> AdminGetById(int id, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        var post = await queries.GetPostDetailAsync(id, currentActor.Value, myScope: false, adminScope: true, ct);
        return post is null ? NotFound() : Ok(post);
    }

    [HttpPut("api/admin/posts/{id:int}"), Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
    public async Task<ActionResult<PostResponse>> AdminUpdate(int id, PostRequest request, CancellationToken ct)
    {
        var result = await writes.UpdatePostAsync(id, request, currentActor.Value, adminContext: true, ct);
        return result.Succeeded ? Ok(result.Value) : this.ToActionResult(result.Failure!);
    }

    [HttpDelete("api/admin/posts/{id:int}"), Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
    public async Task<IActionResult> AdminDelete(int id, [FromQuery] int? version, CancellationToken ct)
    {
        var result = await writes.DeletePostAsync(id, version ?? 0, currentActor.Value, adminContext: true, ct);
        return result.Succeeded ? NoContent() : this.ToActionResult(result.Failure!);
    }

    [HttpPut("api/admin/posts/{id:int}/visibility"), Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
    public async Task<ActionResult<PostResponse>> AdminSetVisibility(int id, SetPostVisibilityRequest request, CancellationToken ct)
    {
        var result = await writes.SetVisibilityAsync(id, request, currentActor.Value, ct);
        return result.Succeeded ? Ok(result.Value) : this.ToActionResult(result.Failure!);
    }

    [HttpPut("api/admin/posts/{id:int}/premium"), Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
    public async Task<ActionResult<PostResponse>> AdminSetPremium(int id, SetPostPremiumRequest request, CancellationToken ct)
    {
        var result = await writes.SetPremiumAsync(id, request, currentActor.Value, ct);
        return result.Succeeded ? Ok(result.Value) : this.ToActionResult(result.Failure!);
    }
}
