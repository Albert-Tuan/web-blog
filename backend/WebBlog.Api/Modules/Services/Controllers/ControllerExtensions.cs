using Microsoft.AspNetCore.Mvc;

namespace WebBlog.Api.Modules.Services;

public static class ControllerExtensions
{
    /// <summary>Lỗi dạng ProblemDetails có thêm code để frontend và test phân biệt.</summary>
    public static ObjectResult CodeProblem(this ControllerBase controller, int status, string code, string title) =>
        controller.Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });
}
