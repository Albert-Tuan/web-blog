using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Blog.Contracts;
using WebBlog.Api.Modules.Blog.Models;
using WebBlog.Api.Modules.Blog.Services;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Blog.Controllers;

[ApiController]
public class CommentsController(
    BlogDbContext db,
    ICurrentActor currentActor,
    BlogPermissionService permissions,
    BlogQueryService queries,
    BlogWriteService writes) : ControllerBase
{
    [HttpGet("api/posts/{postId:int}/comments")]
    public async Task<ActionResult<PageResult<CommentDto>>> ListForPost(int postId, CancellationToken ct)
    {
        var query = BlogQueryService.ParseComments(Request.Query, adminMode: false, out var bad);
        if (query is null) return this.BadQueryResult(bad!);

        var actor = currentActor.Value;
        if (query.Mine == true && actor.Id is null)
            return Unauthorized();

        if (actor.Id is not null)
            Response.Headers.CacheControl = "private, no-store";

        var result = await queries.QueryPostCommentsAsync(postId, query, actor, ct);
        return result.Succeeded ? Ok(result.Value) : this.ToActionResult(result.Failure!);
    }

    [HttpPost("api/posts/{postId:int}/comments"), Authorize]
    public async Task<ActionResult<CommentDto>> Create(int postId, CommentWriteRequest request, CancellationToken ct)
    {
        var actor = currentActor.Value;
        var post = await db.Posts.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == postId && p.DeletedAt == null && p.Status == PostStatus.Published, ct);
        if (post is null) return NotFound();

        var (allowed, failure) = await permissions.CanReadFullAsync(post, actor, ct);
        if (failure is not null) return this.ToActionResult(failure);
        if (allowed != true)
            return this.ToActionResult(new(BlogErrorKind.Forbidden, "premium_required", "Cần quyền đọc bài chuyên sâu để bình luận."));

        var result = await writes.CreateCommentAsync(postId, request, actor, ct);
        if (!result.Succeeded) return this.ToActionResult(result.Failure!);
        return Created($"/api/posts/{postId}/comments/{result.Value!.Id}", result.Value);
    }

    [HttpPut("api/comments/{id:int}"), Authorize]
    public async Task<ActionResult<CommentDto>> Update(int id, CommentWriteRequest request, CancellationToken ct)
    {
        var actor = currentActor.Value;
        var meta = await db.Set<Comment>().AsNoTracking()
            .Where(c => c.Id == id && c.DeletedAt == null)
            .Select(c => new { c.PostId })
            .SingleOrDefaultAsync(ct);
        if (meta is null) return NotFound();

        var post = await db.Posts.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == meta.PostId && p.DeletedAt == null && p.Status == PostStatus.Published, ct);
        if (post is null) return NotFound();

        var (allowed, failure) = await permissions.CanReadFullAsync(post, actor, ct);
        if (failure is not null) return this.ToActionResult(failure);
        if (allowed != true)
            return this.ToActionResult(new(BlogErrorKind.Forbidden, "premium_required", "Không có quyền thao tác bình luận trên bài viết này."));

        var result = await writes.UpdateCommentAsync(id, request, actor, ct);
        return result.Succeeded ? Ok(result.Value) : this.ToActionResult(result.Failure!);
    }

    [HttpDelete("api/comments/{id:int}"), Authorize]
    public async Task<IActionResult> Delete(int id, [FromQuery] int? version, CancellationToken ct)
    {
        var result = await writes.DeleteCommentAsync(id, version ?? 0, currentActor.Value, ct);
        return result.Succeeded ? NoContent() : this.ToActionResult(result.Failure!);
    }

    [HttpGet("api/admin/comments"), Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<PageResult<CommentDto>>> AdminList(CancellationToken ct)
    {
        var query = BlogQueryService.ParseComments(Request.Query, adminMode: true, out var bad);
        if (query is null) return this.BadQueryResult(bad!);

        Response.Headers.CacheControl = "private, no-store";
        return Ok(await queries.QueryAdminCommentsAsync(query, currentActor.Value, ct));
    }
}
