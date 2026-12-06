using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Santa.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/notifications")]
public sealed class NotificationsController(
    AppNotificationService notificationService,
    EmailTestService emailTestService) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<AppNotificationResponse>> List(CancellationToken cancellationToken) =>
        notificationService.List(cancellationToken);

    [HttpGet("unread-count")]
    public Task<int> UnreadCount(CancellationToken cancellationToken) =>
        notificationService.UnreadCount(cancellationToken);

    [HttpPut("{notificationId:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid notificationId, CancellationToken cancellationToken)
    {
        await notificationService.MarkRead(notificationId, cancellationToken);
        return NoContent();
    }

    [HttpPost("test-email")]
    public async Task<IActionResult> TestEmail(CancellationToken cancellationToken)
    {
        var result = await emailTestService.Send(cancellationToken);
        if (!result.IsConfigured)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, result);
        }

        if (result.RateLimited)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, result);
        }

        return result.Accepted
            ? Ok(result)
            : StatusCode(StatusCodes.Status502BadGateway, result);
    }
}
