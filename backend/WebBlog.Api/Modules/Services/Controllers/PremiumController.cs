using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Services;

/// <summary>Thông tin gói Premium và hạn dùng của người đang đăng nhập.</summary>
[ApiController]
[Route("api")]
public class PremiumController(BlogDbContext db, IPremiumReader premium, ICurrentActor actor, TimeProvider clock) : ControllerBase
{
    [HttpGet("premium/plan")]
    [AllowAnonymous]
    public async Task<ActionResult<PremiumPlanResponse>> Plan(CancellationToken ct)
    {
        var plan = await db.Set<PremiumPlan>().AsNoTracking().SingleAsync(p => p.Code == PremiumPlan.DefaultCode, ct);
        return new PremiumPlanResponse(plan.Code, plan.Name, plan.PriceVnd, plan.DurationDays, "VND", plan.IsActive);
    }

    [HttpGet("me/premium")]
    [Authorize]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<MyPremiumResponse>> Mine(CancellationToken ct)
    {
        var activeUntil = await premium.ActiveUntilAsync(actor.Value.Id!.Value, clock.GetUtcNow().UtcDateTime, ct);
        return new MyPremiumResponse(activeUntil is not null, activeUntil);
    }
}
