using Microsoft.AspNetCore.Http;

namespace WebBlog.Api.Modules.Services;

/// <summary>
/// Vị trí nối pipeline của Services. Giữ đúng thứ tự hợp đồng:
/// exception handler → status code pages → ConfigurePipeline → HTTPS redirection → CORS →
/// Authentication → Authorization → RateLimiter → MapControllers.
/// Program hiện do TV1 sở hữu; TV1 thay khối middleware cũ bằng lời gọi này ở P0.4.
/// </summary>
public static class ServicesPipeline
{
    /// <summary>
    /// Đặt ConfigurePipeline trước HTTPS redirection, rồi phần middleware còn lại đúng thứ tự hợp đồng.
    /// Gọi đúng một lần sau Build.
    /// </summary>
    public static WebApplication UseContractPipeline(this WebApplication app)
    {
        app.UseExceptionHandler();
        app.UseStatusCodePages();

        // Proxy tin cậy trước HTTPS redirection để khôi phục đúng scheme.
        ServicesModule.ConfigurePipeline(app);

        if (!app.Environment.IsDevelopment()) app.UseHttpsRedirection();
        app.UseCors("Frontend");
        app.UseSession();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.MapControllers();
        return app;
    }
}
