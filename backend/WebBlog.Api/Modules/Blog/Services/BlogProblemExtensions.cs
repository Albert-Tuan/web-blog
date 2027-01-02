using Microsoft.AspNetCore.Mvc;

namespace WebBlog.Api.Modules.Blog.Services;

public static class BlogProblemExtensions
{
    public static ActionResult ToActionResult(this ControllerBase controller, BlogFailure failure)
    {
        var status = failure.Kind switch
        {
            BlogErrorKind.Validation => StatusCodes.Status400BadRequest,
            BlogErrorKind.Forbidden => StatusCodes.Status403Forbidden,
            BlogErrorKind.NotFound => StatusCodes.Status404NotFound,
            BlogErrorKind.StaleVersion or BlogErrorKind.Conflict or BlogErrorKind.CategoryInUse or BlogErrorKind.CategoryProtected
                => StatusCodes.Status409Conflict,
            BlogErrorKind.ServiceUnavailable or BlogErrorKind.DatabaseBusy => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError,
        };

        var problem = new ProblemDetails
        {
            Status = status,
            Title = failure.Title,
            Extensions = { ["code"] = failure.Code },
        };
        if (failure.FieldErrors is { Count: > 0 })
            problem.Extensions["errors"] = failure.FieldErrors;

        return new ObjectResult(problem) { StatusCode = status };
    }

    public static ActionResult BadQueryResult(this ControllerBase controller, BlogQueryService.BadQuery bad) =>
        controller.ToActionResult(new BlogFailure(
            BlogErrorKind.Validation,
            "invalid_query",
            bad.Message,
            new Dictionary<string, string[]> { [bad.Field] = [bad.Message] }));
}
