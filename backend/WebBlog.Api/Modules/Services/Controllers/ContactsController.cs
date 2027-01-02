using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace WebBlog.Api.Modules.Services;

/// <summary>Khách gửi liên hệ, không cần đăng nhập.</summary>
[ApiController]
[Route("api/contacts")]
public class ContactsController(ContactService contacts) : ControllerBase
{
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting(ServicesModule.ContactsRateLimit)]
    public async Task<ActionResult<ContactCreated>> Create(CreateContactRequest request, CancellationToken ct)
    {
        var contact = await contacts.CreateAsync(request, ct);
        return StatusCode(StatusCodes.Status201Created,
            new ContactCreated(contact.Id, contact.Status, contact.CreatedAt));
    }
}
