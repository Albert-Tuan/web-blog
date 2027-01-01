using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebBlog.Api.Modules.Blog.Contracts;
using WebBlog.Api.Modules.Blog.Services;

namespace WebBlog.Api.Modules.Blog.Controllers;

[ApiController]
[Route("api/media/images")]
public class MediaController(BlogImageService images) : ControllerBase
{
    [HttpPost, Authorize]
    [RequestSizeLimit(4 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 4 * 1024 * 1024)]
    public async Task<ActionResult<MediaUploadResponse>> Upload(IFormFile? file, CancellationToken ct)
    {
        var (stored, error) = await images.SaveAsync(file, ct);
        if (stored is null)
        {
            return this.ToActionResult(new BlogFailure(
                BlogErrorKind.Validation,
                "invalid_image",
                error ?? "Ảnh không hợp lệ.",
                new Dictionary<string, string[]> { ["file"] = [error ?? "Ảnh không hợp lệ."] }));
        }

        var response = new MediaUploadResponse(stored.Id, stored.Url);
        return Created(stored.Url, response);
    }

    [HttpGet("{id}")]
    [AllowAnonymous]
    public IActionResult Get(string id)
    {
        var resolved = images.ResolveForRead(id);
        if (resolved is null) return NotFound();

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return PhysicalFile(resolved.Value.FullPath, resolved.Value.ContentType);
    }
}
