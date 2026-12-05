using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Santa.Api.Services;

namespace Santa.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/notifications")]
public sealed class NotificationsController(AppNotificationService notificationService) : ControllerBase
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
}
